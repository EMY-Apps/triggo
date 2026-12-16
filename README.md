<p align="center">
  <img src="src/Triggo/Assets/logo.png" width="96" alt="Triggo logosu">
</p>

<h1 align="center">Triggo</h1>

<p align="center">
  <b>Sen tetikle, gerisini Triggo halletsin.</b><br>
  Örneğin: <b>F6</b>'ya basınca durmadan tıklasın, bir daha basınca dursun.<br>
  Windows için basit ve modern otomasyon uygulaması. Kaynak kodu herkese açık.
</p>

<p align="center">
  <a href="#kurulum">Kurulum</a> ·
  <a href="#neler-yapabilir">Neler yapabilir?</a> ·
  <a href="#güvenlik-ve-gizlilik">Güvenlik</a> ·
  <a href="#geliştirme">Geliştirme</a> ·
  <a href="#lisans">Lisans</a> ·
  <a href="#english">English</a>
</p>

<p align="center">
  <img src="docs/screenshots/tr/02-liste.png" width="820" alt="Triggo ana ekranı">
</p>

---

## English

**Triggo** is a simple, modern, source-available automation app for Windows, built around one sentence:
**WHEN THIS HAPPENS → *(optional)* ONLY IF → DO THIS.**

Press a hotkey to type your password, type `;mail` to insert your email, use a mouse side button to close a tab only while the app you pick is in front, open an app and *tap a text on screen*, open sites every weekday at 09:00, lock the PC when idle — no code, no scripts.

<p align="center">
  <img src="docs/demo/en/olustur.gif" width="820" alt="Creating a macro: pick a trigger, add an action, save">
</p>

- **21 triggers:** any key combination — classic hotkeys, a single key or letter, or several keys pressed together like `A + E` or `A + S + D`; typed abbreviation; mouse button; app opened/closed/focused; time of day; interval; idle; clipboard changed; USB drive plugged/removed; file changed in a folder; power plugged/unplugged/battery low; PC locked/unlocked; network up/down; **voice command**; **a setting changes** (Wi-Fi, Bluetooth, sound, mic, dark theme, internet); joined a Wi-Fi network; **desktop / Start menu shortcut**; startup; manual.
- **12 conditions** (each invertible): app in front, window title, app running, time range, weekdays, clipboard contains, file exists, plugged in, **text visible on screen**, **a setting is on** (Wi-Fi, Bluetooth…), on a Wi-Fi network, battery / volume / brightness level.
- **Actions:** type text (with variables) or a password (DPAPI-encrypted), press / hold keys, transform selected text, **translate** text into 100 languages (online), click / move / drag / scroll, **tap on a text** and **wait for a text** (UI Automation with OCR fallback), screenshot, open app/file/website, focus / arrange / close windows, **repeat** (N times or until stopped), ask to continue, run or toggle another macro, clipboard, write to file, notification, sound, media & volume, system (lock, screen off, sleep, restart, shut down), **Windows settings** (Wi-Fi, Bluetooth, volume, mic mute, brightness, dark / light theme, power mode, wallpaper, connect to Wi-Fi), PowerShell command.
- **Steps run in order:** numbered, drag to reorder, insert between steps; the running step lights up.
- **Simple by default, detailed on demand:** a ⌄ arrow everywhere opens far more options — advanced steps in the picker, per-step delay / skip on error / disable, per-macro behaviour when re-triggered, cooldown and run notification.
- **Voice commands (optional, off by default):** recognized fully offline on this PC (Vosk, small models, 20 languages); optionally teach it your voice so only you can trigger commands. You don't have to say a command word for word (other wordings and synonyms work), while opposites and ordinary sentences never trigger it. The microphone is never touched while it is off.
- **Private by design:** no network access except the one-time voice pack download when you turn voice commands on, and a **Translate** step, which sends only the text to translate to Google Translate when it runs; no telemetry; the keyboard hook only exists when you use abbreviations or letter-based key triggers, and keeps the last 64 typed chars in memory only.
- **Install:** one-click `Triggo-Setup.exe` (no admin, no questions), the PowerShell one-liner below, or the portable `Triggo.exe` (data lives next to it in `data\`). Every release also has the `Source code (zip)`.
- **Light and dark theme**, following Windows by default (Settings → Theme), switches instantly.
- **100 languages** (Settings → Language), with right-to-left layout for Arabic, Persian, Hebrew, Urdu…; fully translated so far: Turkish, English, German, Spanish, French, Arabic. Missing strings fall back to English.

<p align="center">
  <img src="docs/screenshots/en/02-liste.png" width="720" alt="Triggo in English">
</p>

<p align="center">
  <img src="docs/demo/en/adimlar.gif" width="720" alt="Inserting a step and watching the steps run in order">
  <br><br>
  <img src="docs/demo/en/cevir.gif" width="720" alt="Searching the picker and adding a Translate step">
</p>

Build: `dotnet run --project src/Triggo`, tests: `dotnet test`, release build: `./build.ps1`. To add an action, add a `StepDef` in `Core/Catalog.cs` and a `case` in `Engine.RunAction`.

**License:** source-available, all rights reserved by emy-apps. You may read and audit the code, use official releases for free and build it for yourself; modifying it and publishing, re-uploading, distributing, selling or reusing it elsewhere is not allowed without written permission. See [LICENSE](LICENSE).

---

## Türkçe

Triggo'da her şey tek bir cümleye dayanır:

> **BU OLUNCA** → *(opsiyonel)* **EĞER** → **BUNLARI YAP**

- **Ctrl + Alt + P**'ye basınca → **şifremi yaz** ve Enter'a bas
- **A + S**'ye aynı anda basınca → imzamı yaz (tek harf, iki harf, istediğin kadar tuş olabilir)
- **F6**'ya basınca → durmadan tıkla, **F6**'ya tekrar basınca dur
- **;mail** yazınca → e-posta adresimi yaz
- **Fare yan tuşuna** basınca → *eğer seçtiğim uygulama öndeyse* → **Ctrl + W**
- **Kısayola** basınca → **bir uygulamayı aç** → ekrandaki **“Dosya” yazısına dokun**
- **Hafta içi 09:00'da** → iş sitelerimi aç
- **10 dakika boşta** kalınca → bilgisayarı kilitle
- **USB takılınca** → içini aç · **İndirilenler'e PDF gelince** → bildirim göster

Kod yok, betik yok. Tıkla, seç, kaydet. **Açık ve koyu tema** var; varsayılan olarak Windows'un temasını takip eder.

**Yarım dakikada bir makro:** *Ctrl + Alt + P’ye basınca → bir selam yazsın*

<p align="center">
  <img src="docs/demo/tr/olustur.gif" width="820" alt="Yeni makro oluşturma: tetikleyici seç, eylem ekle, kaydet">
</p>

<p align="center">
  <img src="docs/screenshots/light/05-duzenleyici.png" width="720" alt="Triggo açık tema">
</p>

**Çevir:** seçici aramasına “çevir” yaz, dili seç, ekle. Kısayola basınca seçili metin o dile çevrilip yerine yazılır.

<p align="center">
  <img src="docs/demo/tr/cevir.gif" width="720" alt="Seçicide arayıp Çevir adımı ekleme">
</p>

## Kurulum

**Tek tık:** [Releases](https://github.com/emy-apps/triggo/releases/latest) sayfasından `Triggo-Setup.exe`'yi indir ve çift tıkla. Yönetici izni istemez, soru sormaz; kurulur ve açılır.

**Tek satır (PowerShell):**

```powershell
irm https://raw.githubusercontent.com/emy-apps/triggo/main/install.ps1 | iex
```

**Kaynak kodu:** her sürümün [Releases](https://github.com/emy-apps/triggo/releases/latest) sayfasında `Source code (zip)` olarak da durur.

**Taşınabilir:** `Triggo.exe`'yi istediğin klasöre koy ve çalıştır. Makroların exe'nin yanındaki `data` klasöründe durur; klasörü kopyalamak her şeyi taşır, silmek her şeyi kaldırır.

> Windows 10 (1809+) veya Windows 11, 64 bit. .NET kurmana gerek yok, her şey tek dosyanın içinde.

## Neler yapabilir?

<p align="center">
  <img src="docs/screenshots/tr/05-duzenleyici.png" width="720" alt="Triggo düzenleyici">
</p>

### Tetikleyiciler — *BU OLUNCA*

| | |
|---|---|
| ⌨️ Tuşlara basınca | `Ctrl + Alt + P`, tek başına `F9` ya da `Q`, aynı anda `A + E`, `A + S + D`… istediğin kadar tuş |
| 🔤 Bir kısaltma yazınca | `;mail`, `;adres`, `;tarih` — istersen yazdığın kısaltmayı siler |
| 🖱️ Fare tuşuna basınca | Orta tuş, yan tuşlar; Ctrl/Shift/Alt ile birlikte |
| 🚀 Bir uygulama açılınca / kapanınca | Örn. oyun açılınca sesi durdur |
| 🪟 Bir uygulamaya geçince | Penceresi öne geldiği an |
| 📅 Belirli bir saatte · 🔁 Belirli aralıklarla | Seçtiğin günlerde · her N dakikada bir |
| 🌙 Bilgisayar boşta kalınca | N dakika klavye/fare kullanılmazsa |
| 📋 Bir şey kopyalanınca | İstersen sadece belirli bir yazı içeriyorsa |
| 💾 USB / disk takılınca, çıkarılınca | `{surucu}` ile sürücü harfini kullan |
| 📁 Klasörde dosya değişince | Yeni dosya, değişiklik, silme; `{dosya}` ile yolunu kullan |
| 🔋 Şarj durumu değişince | Şarja takılınca, çıkarılınca, pil %N'nin altına düşünce |
| 🔒 Bilgisayar kilitlenince / açılınca | |
| 🌐 İnternet bağlanınca / kesilince | |
| 🎤 **Sesli komut söyleyince** | “sesi kapat” de; internetsiz, bu bilgisayarda tanınır (Ayarlar’dan açılır) |
| ⚙️ **Bir ayar değişince** | Wi-Fi, Bluetooth, ses, mikrofon, koyu tema, internet açılınca / kapanınca |
| 📶 Bir Wi-Fi ağına bağlanınca / ayrılınca | Örn. eve gelince; `{ag}` ile ağ adını kullan |
| 🖥️ **Masaüstü kısayoluna tıklayınca** | Triggo masaüstüne / Başlat menüsüne kendi simgesini koyar; çift tıkla, çalışsın |
| ⚡ Açılışta · ▶️ Sadece elle | |

**Aynı anda basılan tuşlar nasıl çalışır?** `A + E` tanımlıysa A'ya bastığında harf bir an (0,2 sn) bekletilir. Bu sürede E'ye de basarsan makro çalışır ve iki harf de yazılmaz; basmazsan A normal yazılır. Ctrl, Alt, Shift ve Win hiç bekletilmez. Harf kullanan bir kısayolu “şu uygulama öndeyse” koşuluyla sınırlarsan, diğer uygulamalarda o harfler hep normal yazılır. “Tuşlar normal işini de yapsın” seçeneğiyle tuşlar hem yazılır hem makroyu çalıştırır.

<p align="center">
  <img src="docs/screenshots/tr/09-tuslar.png" width="640" alt="Aynı anda basılan tuşlar">
</p>

### Koşullar — *EĞER (opsiyonel)*

Şu uygulama öndeyse · pencere başlığında şu yazı geçiyorsa · şu uygulama çalışıyorsa · saat aralığındaysa · belirli günlerdeyse · panoda şu yazı varsa · dosya/klasör varsa · şarja takılıysa · **ekranda şu yazı görünüyorsa** · **Wi-Fi / Bluetooth / ses / mikrofon / koyu tema / internet açıksa** · şu Wi-Fi ağındaysa · pil, ses ya da parlaklık %N’nin altında / üstündeyse.
Her koşul **tersine çevrilebilir** (“…değilse”).

### Eylemler — *BUNLARI YAP*

| | |
|---|---|
| ✍️ Yazı yaz · 🔑 Şifre yaz | `{tarih}` `{saat}` `{pano}` `{kullanici}` değişkenleriyle · şifre Windows tarafından şifrelenir |
| ⌨️ Tuşa bas · Tuşu basılı tut | Kısayollar, tuş dizileri, N kez tekrar · N saniye basılı tut, bas/bırak (oyunlar için) |
| 🔠 Seçili metni dönüştür | BÜYÜK, küçük, Baş Harfler, cümle düzeni, boşlukları temizle, satırları sırala |
| 🌍 **Çevir** | Seçili metni ya da yazdığın metni 100 dilden birine çevirir; seçimin yerine yazar, panoya kopyalar ya da bildirimde gösterir (internet gerekir) |
| 🖱️ Tıkla · Fareyi taşı · Sürükle bırak · Kaydır | Konumu ekranda göstererek seç ya da farenin olduğu yere tıkla |
| 👆 **Yazıya dokun** · ⏳ Yazı görünene kadar bekle | Bir uygulamada ya da ekranda yazıyı bulup tıklar / belirmesini (kaybolmasını) bekler |
| 📸 Ekran görüntüsü al | Tüm ekran ya da öndeki pencere; dosyaya ve/veya panoya |
| 📂 Uygulama / dosya / site aç · Öne getir · Kapat | Açılmasını bekleyerek |
| 🪟 Pencereyi düzenle | Büyüt, küçült, ortala, hep üstte tut, kapat |
| 🔁 **Tekrarla** | Üstteki adımları N kez ya da sen durdurana kadar (tetikleyiciye tekrar basınca durur) |
| ❓ Onay iste · ⏱️ Bekle | “Evet” denirse devam eder |
| 🧩 Başka makroyu çalıştır · Makroyu aç / kapat | Makroları birleştir; örn. oyun açılınca kısayollarını devreye al |
| 📋 Panoya kopyala · 📝 Dosyaya yaz | Günlük tutma, not ekleme |
| 🔔 Bildirim · 🔊 Ses çal · 🎵 Medya ve ses | mp3/wav ya da Windows sesleri; oynat/duraklat, ses aç/kıs |
| ⚙️ **Windows ayarları** | Wi-Fi aç / kapat, Bluetooth aç / kapat, ses seviyesi, mikrofonu sessize al, ekran parlaklığı, koyu / açık tema, güç modu, duvar kâğıdı, Wi-Fi ağına bağlan |
| 🔒 Sistem | Kilitle, ekranı kapat, masaüstünü göster, uyku, yeniden başlat, kapat |
| 💻 Komut çalıştır | PowerShell (ileri seviye) |

**“Yazıya dokun” nasıl çalışır?** Önce uygulamanın erişilebilirlik ağacında (UI Automation) yazıyı arar — pencere başka pencerelerin arkasında olsa bile bulur, öne getirip tıklar. Bulamazsa ekranın görüntüsünü Windows'un yerleşik OCR'ı ile okur ve yazının üstüne tıklar; böylece oyunlarda ve resim içindeki yazılarda da çalışır. Yazı belirene kadar beklemeyi de bilir (örn. uygulama açılırken).

<p align="center">
  <img src="docs/screenshots/tr/07-form.png" width="640" alt="Yazıya dokun ayarları">
</p>

### Adımlar sırayla

Eylemler numaralanır ve yukarıdan aşağı sırayla yapılır; istediğin kadar adım ekleyebilirsin. Tutamaktan sürükleyerek sırayı değiştir, iki adımın arasına gelip **+**’ya basarak araya adım ekle. Triggo çalışırken o an yapılan adım yeşil yanar.

<p align="center">
  <img src="docs/demo/tr/adimlar.gif" width="720" alt="İki adımın arasına yeni adım ekleme ve adımların sırayla çalışması">
</p>

### Sade görünür, istersen ayrıntılanır

Her yerde bir **⌄ ok** var: basarsan çok daha fazla seçenek açılır, basmazsan her şey sade kalır.

- **Adım seçicide** her grubun altında “N gelişmiş seçenek daha” (Windows ayarları, güç modu, duvar kâğıdı…). Arama gelişmişleri de bulur.
- **Her adımda** “Daha fazla seçenek”: adımdan önce bekle, hata olursa atla ve devam et, adımı geçici olarak kapat; yazma yöntemi (tuş tuş / yapıştır), tıklama sayısı, uygulamayı yönetici olarak ya da küçültülmüş aç, komut çıktısını sonraki adımlarda kullan…
- **Her makroda** “Daha fazla ayar”: zaten çalışırken tetiklenirse ne olsun (yok say / durdur / baştan başlat), iki çalışma arasında en az süre, çalışınca bildirim.

<p align="center">
  <img src="docs/screenshots/tr/13-secici-daha.png" width="640" alt="Gelişmiş seçenekler">
</p>

### Sesli komutlar — isteğe bağlı, varsayılan kapalı

Ayarlar → **Sesli komutlar**’ı açınca Triggo söylediğin komutları dinler. Bir makroda tetikleyici olarak “Sesli komut söyleyince”yi seçip cümleyi yazman yeterli.

- **İnternetsiz ve hafif:** tanıma tamamen bu bilgisayarda yapılır ([Vosk](https://alphacephei.com/vosk/), küçük modeller). Sessizken tanıyıcı hiç çalışmaz, işlemciyi yormaz; ses hiçbir yere gönderilmez, kaydedilmez.
- **Kapalıyken mikrofona hiç dokunulmaz.** İlk açılışta ses paketi bir kez indirilir (dile göre yaklaşık 55–105 MB; önce sorar).
- **Sesini tanıt (isteğe bağlı):** 3 kısa cümle okursun; sonra komutlar sadece senin sesinle çalışır. Tanıtmazsan herkesin sesiyle çalışır.
- **Birebir aynı söylemen gerekmez:** “siteye gir” komutu “siteyi aç”, “web sitesine gir” ya da “lütfen siteye girer misin” deyince de çalışır (eş anlamlı fiiller, farklı ekler, “lütfen” gibi fazladan kelimeler). İstersen Ayarlar → Sesli komutlar → Daha fazla’dan kapatıp sadece yazdığın cümleyi kabul ettirebilirsin.
- **Yanlış alarm yok:** iki tanıyıcı birlikte dinler; biri komutu bulsa da diğeri bambaşka bir şey duyduysa çalışmaz. “Aç” ile “kapat” gibi zıt sözler asla karışmaz, komut kelimeleri geçen sıradan cümleler (“site çok yavaş açıldı”) komut sayılmaz. Mikrofon kopar ya da hata olursa dinleme kendiliğinden yeniden başlar.
- 20 dilde konuşabilirsin: Türkçe, İngilizce, Almanca, Fransızca, İspanyolca, İtalyanca, Rusça, Çince, Japonca, Korece…
- **Mikrofon testi:** Ayarlar açıkken çubuk sesine göre dolar ve “Duydum: …” satırı ne anladığını gösterir. Birden fazla mikrofon varsa (ör. sanal mikrofonlar) “Daha fazla”dan hangisinin dinleneceğini seçebilirsin. Ses modelinin tanımadığı bir kelime kullanırsan uyarır.

### Masaüstü kısayolu

Tetikleyici olarak “Masaüstü kısayoluna tıklayınca”yı seç: kaydedince masaüstüne (ya da Başlat menüsüne) makronun kendi simgesiyle bir kısayol konur. Çift tıklayınca Triggo penceresi açılmadan makro çalışır. Makroyu silince kısayol da kalkar; senin oluşturduğun dosyalara asla dokunmaz.

### 100 dil

Ayarlar → **Dil**’de 100 dil var; Arapça, Farsça, İbranice, Urduca gibi sağdan sola yazılan dillerde arayüz de ters döner. Şu an Türkçe, İngilizce, Almanca, İspanyolca, Fransızca ve Arapça tam çevrili; çevirisi eksik dillerde eksik metinler İngilizce görünür.

<p align="center">
  <img src="docs/screenshots/ar/11-adimlar.png" width="640" alt="Arapça, sağdan sola">
</p>

## Güvenlik ve gizlilik

- **Kendiliğinden internete bağlanmaz.** Telemetri, reklam, hesap yok. İki istisna: sesli komutları açarsan ses paketini bir kez indirir (önce sorar, ses motorunu imzasıyla doğrular); bir makroda **Çevir** adımı kullanırsan, o adım çalıştığında sadece çevrilecek metin Google Çeviri’ye gönderilir.
- **Mikrofon** sadece sesli komutlar açıkken kullanılır. Ses kaydedilmez; “sesimi tanıt” yalnızca sayılardan oluşan bir ses izi saklar (`data\voice\voiceprint.json`), istediğin an silebilirsin.
- **Dışa aktarma** `.macro` dosyası üretir (eski `.json` yedekler de içe aktarılabilir).
- **Şifreler** Windows DPAPI ile sadece *senin Windows hesabının* çözebileceği şekilde şifrelenir. Dosyada düz metin olarak durmaz, başka bir bilgisayara kopyalansa çözülemez. Dışa aktarırken şifreler dahil edilmez.
- **Klavye dinleme** sadece bir “kısaltma yazınca” ya da harf kullanan bir “tuşlara basınca” makron varsa açılır. Kısaltmalar için yalnızca son 64 karakteri bellekte tutar, diske asla yazmaz. Kendi gönderdiği tuşları yok sayar.
- **Kayıt defteri:** yalnızca “Windows ile başlat”ı açarsan tek bir değer yazar.
- Klavye/fare taklidi yapan tüm araçlar gibi bazı antivirüsler yanlış alarm verebilir. Kaynak kodu tamamen açıktır; kendin derleyebilirsin.

**Sık sorulanlar**

- *Yönetici olarak açılmış bir uygulamaya yazamıyor.* Windows, normal bir uygulamanın yönetici penceresine tuş göndermesini engeller. Triggo'yu da yönetici olarak çalıştır.
- *Kısayolum çalışmıyor, kartta “kullanılıyor” yazıyor.* O tuş kombinasyonu başka bir uygulamaya ait; farklı bir kombinasyon seç.
- *Bir uygulama hızlı yazılan metni kaçırıyor.* Ayarlar → Yazma hızı → “Normal” ya da “Yavaş”.

## Geliştirme

Gerekenler: Windows 10/11 ve [.NET 9 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/emy-apps/triggo
cd makro
dotnet run --project src/Triggo        # çalıştır
dotnet test                           # testler
./build.ps1                           # Triggo.exe (+ Inno Setup varsa Triggo-Setup.exe), ana klasöre
```

`v1.2.3` gibi bir etiket gönderildiğinde GitHub Actions testleri çalıştırır, kurulum dosyasını üretir ve sürümü yayınlar.

**Yeni bir eylem eklemek iki adımdır:**

1. [`Core/Catalog.cs`](src/Triggo/Core/Catalog.cs) içine bir `StepDef` ekle (başlık, simge, alanlar). Arayüz formu alanlardan otomatik oluşur.
2. [`Core/Engine.cs`](src/Triggo/Core/Engine.cs) içindeki `RunAction`'a bir `case` yaz.

Tetikleyiciler [`Core/Triggers.cs`](src/Triggo/Core/Triggers.cs), koşullar `Engine.Check` içinde. Arayüz metinleri kodda Türkçe ve İngilizce yazılır; diğer diller [`src/Triggo/Lang`](src/Triggo/Lang) içindeki `<kod>.json` dosyalarındadır (`python tools/i18n.py export de` → çevir → `python tools/i18n.py import de dosya.txt`).

```
src/Triggo/
  Core/        motor: modeller, katalog, tetikleyiciler, giriş taklidi, OCR/UIA, depolama
  UI/          animasyonlar, kısayol kutusu, ekrandan nokta seçici
  Themes/      koyu tema, kontrol stilleri
  MainWindow*  sayfalar, düzenleyici, açılır pencere
tests/         çekirdek mantığın testleri
installer/     Inno Setup betiği
```

Arayüz görüntüleri uygulamanın kendisi tarafından üretilir (ekrana dokunmadan, ekran dışı çizim):

```powershell
Triggo.exe --snap docs\screenshots\tr --dark
Triggo.exe --snap docs\screenshots\en --en --dark
Triggo.exe --snap docs\screenshots\light --light
Triggo.exe --snap klasor --lang ar          # herhangi bir dil
```

Hata bildirimleri ve öneriler memnuniyetle karşılanır.

## Lisans

**Kaynak kodu görülebilir, tüm hakları emy-apps’e aittir.** Kodu okuyabilir ve denetleyebilir, resmi sürümleri ücretsiz kullanabilir, kendi bilgisayarında kendin için derleyebilirsin. Kodu değiştirip yayınlamak, yeniden yüklemek, dağıtmak, satmak ya da başka bir projede kullanmak yazılı izin olmadan yasaktır. Ayrıntılar: [LICENSE](LICENSE).
