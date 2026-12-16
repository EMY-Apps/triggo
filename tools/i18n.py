"""
Triggo çeviri aracı.

Kodda her metin iki dilde yazılır:  S("Kaydet", "Save")  /  F("{0} makro", "{0} macros", n)
XAML'de:  {l:T 'Makrolarım|My macros'}
Diğer diller src/Triggo/Lang/<kod>.json dosyalarındadır: { "English text": "çeviri", ... }

Kullanım (proje klasöründe):
    python tools/i18n.py keys              # Lang/_keys.json'u kaynaktan yeniden üret
    python tools/i18n.py status            # her dilin çeviri oranı
    python tools/i18n.py missing de        # Almancada eksik metinler (JSON olarak, doldurmaya hazır)
    python tools/i18n.py prune             # kaynakta artık olmayan anahtarları dil dosyalarından sil
    python tools/i18n.py check             # yer tutucular ({0}…) çevirilerde doğru mu

Çeviri eklemek: "missing" çıktısını doldurup Lang/<kod>.json içine ekleyin, sonra "check" çalıştırın.
"""
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src", "Triggo")
LANG = os.path.join(SRC, "Lang")


# ---------------- C# dize okuyucu ----------------

def read_literal(src, i):
    """src[i]'de başlayan C# dizesini okur. (tür, kaynak gövdesi, değer, sonraki indeks) döner.
    tür: "plain", "verbatim", "interp", "interp_verbatim". Gövde: tırnaklar arasındaki kaynak metin."""
    kind = "plain"
    j = i
    prefix = ""
    while src[j] in "$@":
        prefix += src[j]
        j += 1
    if src[j] != '"':
        return None
    if "$" in prefix and "@" in prefix:
        kind = "interp_verbatim"
    elif "$" in prefix:
        kind = "interp"
    elif "@" in prefix:
        kind = "verbatim"
    j += 1
    start = j
    verbatim = "@" in prefix
    interp = "$" in prefix
    depth = 0
    while True:
        c = src[j]
        if interp and depth > 0:
            # delik içi: iç içe dizeler, parantezler
            if c == '"':
                lit = read_literal(src, j)
                if lit is None:
                    j += 1
                    continue
                j = lit[3]
                continue
            if c in "$@" and j + 1 < len(src) and src[j + 1] in '"$@':
                lit = read_literal(src, j)
                if lit is not None:
                    j = lit[3]
                    continue
            if c == "'":
                j += 1
                if src[j] == "\\":
                    j += 2
                else:
                    j += 1
                while src[j] != "'":
                    j += 1
                j += 1
                continue
            if c in "([{":
                depth += 1
            elif c in ")]}":
                depth -= 1
            j += 1
            continue
        if not verbatim and c == "\\":
            j += 2
            continue
        if c == '"':
            if verbatim and src[j + 1] == '"':
                j += 2
                continue
            body = src[start:j]
            return kind, body, unescape(body, kind), j + 1
        if interp and c == "{":
            if src[j + 1] == "{":
                j += 2
                continue
            depth = 1
            j += 1
            continue
        if interp and c == "}" and src[j + 1] == "}":
            j += 2
            continue
        j += 1


def unescape(body, kind):
    if kind in ("verbatim", "interp_verbatim"):
        return body.replace('""', '"')
    out = []
    i = 0
    simple = {"n": "\n", "t": "\t", "r": "\r", "0": "\0", "\\": "\\", '"': '"', "'": "'", "a": "\a", "b": "\b", "f": "\f", "v": "\v"}
    while i < len(body):
        c = body[i]
        if c == "\\":
            n = body[i + 1]
            if n in simple:
                out.append(simple[n])
                i += 2
                continue
            if n == "u":
                out.append(chr(int(body[i + 2:i + 6], 16)))
                i += 6
                continue
            if n == "x":
                m = re.match(r"[0-9a-fA-F]{1,4}", body[i + 2:])
                out.append(chr(int(m.group(0), 16)))
                i += 2 + len(m.group(0))
                continue
        out.append(c)
        i += 1
    return "".join(out)


def split_holes(body):
    """Ara değerli dize gövdesini (düz parçalar, delikler) olarak ayırır. Delik: (ifade, biçim)."""
    parts = []
    lit = []
    i = 0
    while i < len(body):
        c = body[i]
        if c == "\\" :
            lit.append(body[i:i + 2])
            i += 2
            continue
        if c == "{" and body[i + 1:i + 2] == "{":
            lit.append("{{")
            i += 2
            continue
        if c == "}" and body[i + 1:i + 2] == "}":
            lit.append("}}")
            i += 2
            continue
        if c == "{":
            parts.append(("lit", "".join(lit)))
            lit = []
            depth = 1
            j = i + 1
            expr_end = None
            while depth > 0:
                d = body[j]
                if d == '"' or (d in "$@" and body[j + 1:j + 2] in ('"', '$', '@')):
                    r = read_literal(body + '"', j)
                    j = r[3]
                    continue
                if d == "'":
                    j += 1
                    j += 2 if body[j] == "\\" else 1
                    while body[j] != "'":
                        j += 1
                    j += 1
                    continue
                if d in "([{":
                    depth += 1
                elif d in ")]}":
                    depth -= 1
                    if depth == 0:
                        break
                elif d in ":," and depth == 1 and expr_end is None:
                    expr_end = j
                j += 1
            expr = body[i + 1:expr_end if expr_end is not None else j]
            fmt = body[expr_end:j] if expr_end is not None else ""
            parts.append(("hole", (expr.strip(), fmt)))
            i = j + 1
            continue
        lit.append(c)
        i += 1
    parts.append(("lit", "".join(lit)))
    return parts


# ---------------- Kaynaktan anahtar toplama ----------------

CALL = re.compile(r"(?<![\w.])(?:Loc\.)?(S|F)\(")


def scan_calls(src):
    """S(...)/F(...) çağrıları: (başlangıç, bitiş, isim, lit1, lit2, kalan argüman metni)."""
    for m in CALL.finditer(src):
        i = m.end()
        while src[i].isspace():
            i += 1
        if src[i] not in '"$@':
            continue
        a = read_literal(src, i)
        if a is None:
            continue
        j = a[3]
        while src[j].isspace():
            j += 1
        if src[j] != ",":
            continue
        j += 1
        while src[j].isspace():
            j += 1
        if src[j] not in '"$@':
            continue
        b = read_literal(src, j)
        if b is None:
            continue
        k = b[3]
        # kalan argümanlar ve kapanış parantezi
        depth = 1
        rest_start = k
        while depth > 0:
            c = src[k]
            if c == '"' or (c in "$@" and src[k + 1] in '"$@'):
                k = read_literal(src, k)[3]
                continue
            if c == "'":
                k += 1
                k += 2 if src[k] == "\\" else 1
                while src[k] != "'":
                    k += 1
                k += 1
                continue
            if c in "([{":
                depth += 1
            elif c in ")]}":
                depth -= 1
            k += 1
        yield m.start(), k, m.group(1), a, b, src[rest_start:k - 1]


XAML_T = re.compile(r"\{l:T '([^']*)'\}")
PICK = re.compile(r'Pick\("([^"|]*)\|([^"]*)"\)')


def source_files():
    for dp, dn, fn in os.walk(SRC):
        if os.sep + "bin" in dp or os.sep + "obj" in dp:
            continue
        for f in fn:
            if f.endswith(".cs") or f.endswith(".xaml"):
                yield os.path.join(dp, f)


def collect_keys():
    keys = set()
    for path in source_files():
        src = open(path, encoding="utf-8-sig").read()
        if path.endswith(".xaml"):
            for m in XAML_T.finditer(src):
                v = m.group(1)
                if "|" in v:
                    keys.add(v.split("|", 1)[1])
            continue
        for _, _, name, a, b, _ in scan_calls(src):
            if b[0].startswith("interp"):
                print(f"UYARI: ara değerli dize S() içinde, F() kullanın: {path}: {b[1][:60]}", file=sys.stderr)
                continue
            keys.add(b[2])
        for m in PICK.finditer(src):
            keys.add(m.group(2))
    return keys


def lang_files():
    for f in sorted(os.listdir(LANG)):
        if f.endswith(".json") and not f.startswith("_"):
            yield f[:-5], os.path.join(LANG, f)


def load(path):
    return json.load(open(path, encoding="utf-8-sig"))


def save(path, data):
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(data, fh, ensure_ascii=False, indent=1, sort_keys=True)
        fh.write("\n")


PH = re.compile(r"(?<!\{)\{(\d+)(?:[,:][^}]*)?\}(?!\})")


def placeholders(s):
    return sorted(set(PH.findall(s)))


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "status"
    os.makedirs(LANG, exist_ok=True)
    keys = collect_keys()
    if cmd == "keys":
        with open(os.path.join(LANG, "_keys.json"), "w", encoding="utf-8", newline="\n") as fh:
            json.dump(sorted(keys), fh, ensure_ascii=False, indent=0)
            fh.write("\n")
        print(f"{len(keys)} metin")
    elif cmd == "status":
        print(f"{len(keys)} metin")
        for code, path in lang_files():
            d = load(path)
            done = sum(1 for k in keys if d.get(k))
            print(f"{code:6} {done * 100 // max(1, len(keys)):3}%  ({done}/{len(keys)})")
    elif cmd == "missing":
        code = sys.argv[2]
        path = os.path.join(LANG, code + ".json")
        d = load(path) if os.path.exists(path) else {}
        miss = {k: "" for k in sorted(keys) if not d.get(k)}
        json.dump(miss, sys.stdout, ensure_ascii=False, indent=1)
        print()
    elif cmd == "export":
        # Numaralı düz liste: "12<TAB>English text" (satır sonları \n olarak). Çevirmene/modele verilir.
        code = sys.argv[2] if len(sys.argv) > 2 else None
        d = {}
        if code and os.path.exists(os.path.join(LANG, code + ".json")):
            d = load(os.path.join(LANG, code + ".json"))
        for i, k in enumerate(sorted(keys)):
            if not d.get(k):
                print(f"{i}\t" + k.replace("\\", "\\\\").replace("\n", "\\n"))
    elif cmd == "import":
        # "12<TAB>çeviri" satırlarını <code>.json'a ekler; numara export'taki sıradır.
        code, src = sys.argv[2], sys.argv[3]
        order = sorted(keys)
        path = os.path.join(LANG, code + ".json")
        d = load(path) if os.path.exists(path) else {}
        added, bad = 0, 0
        for line in open(src, encoding="utf-8-sig"):
            line = line.rstrip("\r\n")
            if not line.strip() or "\t" not in line:
                continue
            num, text = line.split("\t", 1)
            if not num.strip().isdigit() or int(num) >= len(order):
                bad += 1; print("geçersiz satır:", line[:60]); continue
            text = re.sub(r"\\(\\|n)", lambda m: "\n" if m.group(1) == "n" else "\\", text).strip()
            k = order[int(num)]
            if text:  # baştaki/sondaki boşluklar kaynaktaki gibi kalsın (" · fare konumunda", "Hata: ")
                text = k[:len(k) - len(k.lstrip())] + text + k[len(k.rstrip()):]
            if placeholders(k) != placeholders(text):
                bad += 1; print(f"yer tutucu farklı #{num}: {k!r} -> {text!r}"); continue
            if text:
                d[k] = text; added += 1
        save(path, {k: v for k, v in d.items() if k in keys})
        print(f"{code}: {added} çeviri eklendi, {bad} sorun, toplam {sum(1 for k in keys if d.get(k))}/{len(keys)}")
    elif cmd == "prune":
        for code, path in lang_files():
            d = load(path)
            kept = {k: v for k, v in d.items() if k in keys}
            if len(kept) != len(d):
                save(path, kept)
                print(f"{code}: {len(d) - len(kept)} eski metin silindi")
    elif cmd == "check":
        bad = 0
        for code, path in lang_files():
            d = load(path)
            for k, v in d.items():
                if v and placeholders(k) != placeholders(v):
                    bad += 1
                    print(f"{code}: yer tutucu farklı: {k!r} -> {v!r}")
        print("tamam" if bad == 0 else f"{bad} sorun")
        sys.exit(1 if bad else 0)
    else:
        print(__doc__)


if __name__ == "__main__":
    main()
