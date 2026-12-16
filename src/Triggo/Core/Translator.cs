using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Triggo.Core;

/// <summary>
/// "Çevir" eylemi: metni Google Çeviri ile istenen dile çevirir (anahtar ya da hesap gerekmez).
/// İnternete sadece bu eylem çalışınca çıkılır; metin isteğin gövdesinde gider (adreste değil),
/// başka hiçbir bilgi gönderilmez.
/// </summary>
public static class Translator
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    const string Endpoint = "https://translate.googleapis.com/translate_a/single?client=gtx&dt=t";
    /// <summary>Tek istekte gönderilecek en fazla harf; uzun metinler satır satır bölünür.</summary>
    public const int ChunkChars = 4500;

    /// <summary>Uygulamanın dil kodunu çeviri servisinin koduna çevirir.</summary>
    public static string ServiceCode(string code) => code switch
    {
        "" or "auto" => "auto",
        "he" => "iw",
        "fil" => "tl",
        "nb" => "no",
        "jv" => "jw",
        "pt-BR" => "pt",
        _ => code,
    };

    /// <summary>Hedef dil seçenekleri: uygulamanın 100 dili, kendi dillerindeki adlarıyla.</summary>
    public static Opt[] TargetOptions() =>
        Languages.All.Where(l => l.Code != "pt-BR")
            .Select(l => new Opt(l.Code, l.Native == l.English ? l.Native : $"{l.Native} · {l.English}")).ToArray();

    public static Opt[] SourceOptions() =>
        new[] { new Opt("auto", Loc.S("Otomatik algıla", "Detect automatically")) }.Concat(TargetOptions()).ToArray();

    public static async Task<string> TranslateAsync(string text, string to, string from = "auto", CancellationToken ct = default)
    {
        if (text.Trim().Length == 0) return text;
        var sb = new StringBuilder();
        foreach (var part in Split(text, ChunkChars))
        {
            if (part.Trim().Length == 0) { sb.Append(part); continue; }
            var url = $"{Endpoint}&sl={Uri.EscapeDataString(ServiceCode(from))}&tl={Uri.EscapeDataString(ServiceCode(to))}";
            using var body = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("q", part) });
            HttpResponseMessage res;
            try { res = await Http.PostAsync(url, body, ct); }
            catch (HttpRequestException) { throw new InvalidOperationException(Loc.S("Çeviri için internet gerekli: bağlantı kurulamadı", "Translating needs the internet: couldn't connect")); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException(Loc.S("Çeviri servisi yanıt vermedi", "The translation service didn't respond")); }
            using (res)
            {
                if (!res.IsSuccessStatusCode)
                    throw new InvalidOperationException(Loc.F("Çeviri servisi hata verdi ({0})", "The translation service returned an error ({0})", (int)res.StatusCode));
                sb.Append(Parse(await res.Content.ReadAsStringAsync(ct)));
            }
            // Bölünen metinde satır sonu kaybolmasın
            if (part.EndsWith('\n') && (sb.Length == 0 || sb[^1] != '\n')) sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Servisin yanıtı: [[["çeviri", "kaynak", …], …], null, "algılanan dil", …]</summary>
    public static string Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var sb = new StringBuilder();
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0 && root[0].ValueKind == JsonValueKind.Array)
                foreach (var seg in root[0].EnumerateArray())
                    if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 && seg[0].ValueKind == JsonValueKind.String)
                        sb.Append(seg[0].GetString());
            if (sb.Length > 0) return sb.ToString();
        }
        catch (JsonException) { }
        throw new InvalidOperationException(Loc.S("Çeviri servisinin yanıtı anlaşılamadı", "Couldn't read the translation service's answer"));
    }

    /// <summary>Uzun metni satır sonlarından böler; tek satır çok uzunsa onu da parçalar.</summary>
    public static IEnumerable<string> Split(string text, int max)
    {
        if (text.Length <= max) { yield return text; yield break; }
        var current = new StringBuilder();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = i < lines.Length - 1 ? lines[i] + "\n" : lines[i];
            while (line.Length > max)
            {
                if (current.Length > 0) { yield return current.ToString(); current.Clear(); }
                yield return line[..max];
                line = line[max..];
            }
            if (current.Length + line.Length > max && current.Length > 0) { yield return current.ToString(); current.Clear(); }
            current.Append(line);
        }
        if (current.Length > 0) yield return current.ToString();
    }
}
