using System;
using System.Collections.Generic;
using static Triggo.Core.Loc;

namespace Triggo.Core;

public class Template
{
    public string Icon { get; init; } = "";
    public string Title { get; init; } = "";
    public string Desc { get; init; } = "";
    public Func<Macro> Make { get; init; } = () => new Macro();
}

/// <summary>Hazır örnekler: tek tıkla makro oluşturur, kullanıcı sadece ayrıntıyı doldurur.</summary>
public static class Templates
{
    static Step St(string kind, params (string k, string v)[] args)
    {
        var s = Catalog.Get(kind)!.NewStep();
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
    }

    public static List<Template> All => new()
    {
        new() { Icon = "", Title = S("Şifremi yaz", "Type my password"),
            Desc = S("Ctrl + Alt + P'ye basınca şifreni yazıp Enter'a basar", "Ctrl + Alt + P types your password and presses Enter"),
            Make = () => new Macro { Name = S("Şifremi yaz", "Type my password"),
                Trigger = St("hotkey", ("keys", "Ctrl + Alt + P")),
                Actions = { St("typeSecret", ("enter", "1")) } } },

        new() { Icon = "", Title = S("E-posta kısaltması", "Email abbreviation"),
            Desc = S(";mail yazınca e-posta adresini yazar", "Typing ;mail inserts your email address"),
            Make = () => new Macro { Name = S("E-posta kısaltması", "Email abbreviation"),
                Trigger = St("textShortcut", ("text", ";mail")),
                Actions = { St("typeText", ("text", "ornek@mail.com")) } } },

        new() { Icon = "", Title = S("Uygulamayı aç ve yazıya dokun", "Open an app and tap a text"),
            Desc = S("Seçtiğin uygulamayı açar, ekrandaki “Dosya” yazısına tıklar", "Opens the app you pick and clicks “File” on screen"),
            Make = () => new Macro { Name = S("Aç ve dokun", "Open and tap"),
                Trigger = St("hotkey", ("keys", "Ctrl + Alt + N")),
                Actions = { St("openApp", ("path", "")), St("clickText", ("text", S("Dosya", "File"))) } } },

        new() { Icon = "", Title = S("Ekranda bir yere tıkla", "Click a spot on screen"),
            Desc = S("Kısayola basınca seçtiğin noktaya tıklar", "A hotkey clicks a point you choose"),
            Make = () => new Macro { Name = S("Tıkla", "Click"),
                Trigger = St("hotkey", ("keys", "Ctrl + Alt + K")),
                Actions = { St("click", ("point", "500,500")) } } },

        new() { Icon = "", Title = S("Fare yan tuşuyla sekme kapat", "Close tab with mouse side button"),
            Desc = S("Sadece seçtiğin uygulama öndeyken yan tuş Ctrl + W yapar", "Only while the app you pick is in front: side button → Ctrl + W"),
            Make = () => new Macro { Name = S("Sekme kapat", "Close tab"),
                Trigger = St("mouseButton", ("button", "x2")),
                Conditions = { St("activeApp", ("app", "")) },
                Actions = { St("pressKeys", ("keys", "Ctrl + W")) } } },

        new() { Icon = "", Title = S("Her sabah siteyi aç", "Open a site every morning"),
            Desc = S("Hafta içi 09:00'da web sitesi açar", "Opens a website at 09:00 on weekdays"),
            Make = () => new Macro { Name = S("Günaydın", "Good morning"),
                Trigger = St("schedule", ("time", "09:00"), ("days", "12345")),
                Actions = { St("openUrl", ("url", "https://github.com")) } } },

        new() { Icon = "", Title = S("Tarih yaz", "Type today's date"),
            Desc = S(";tarih yazınca bugünün tarihini yazar", "Typing ;date inserts today's date"),
            Make = () => new Macro { Name = S("Tarih", "Date"),
                Trigger = St("textShortcut", ("text", S(";tarih", ";date"))),
                Actions = { St("typeText", ("text", S("{tarih}", "{date}"))) } } },

        new() { Icon = "", Title = S("Boşta kalınca kilitle", "Lock when idle"),
            Desc = S("10 dakika dokunulmazsa bilgisayarı kilitler", "Locks the PC after 10 idle minutes"),
            Make = () => new Macro { Name = S("Otomatik kilit", "Auto lock"),
                Trigger = St("idle", ("minutes", "10")),
                Actions = { St("system", ("cmd", "lock")) } } },

        new() { Icon = "", Title = S("Oyun açılınca sesi durdur", "Pause audio when a game starts"),
            Desc = S("Seçtiğin oyun açılınca medyayı duraklatır", "Pauses media when your game opens"),
            Make = () => new Macro { Name = S("Oyun modu", "Game mode"),
                Trigger = St("appStart", ("app", "")),
                Actions = { St("media", ("cmd", "playpause")), St("notify", ("text", S("Oyun modu açık 🎮", "Game mode on 🎮"))) } } },

        new() { Icon = "\uE8EE", Title = S("Otomatik tıklayıcı", "Auto clicker"),
            Desc = S("F6 ile başlar, durmadan tıklar; F6'ya tekrar basınca durur", "F6 starts clicking non-stop; F6 again stops it"),
            Make = () => new Macro { Name = S("Otomatik tıklayıcı", "Auto clicker"),
                Trigger = St("hotkey", ("keys", "F6")),
                Actions = { St("click", ("where", "here")), St("wait", ("seconds", "0.1")), St("repeat", ("times", "0")) } } },

        new() { Icon = "\uE765", Title = S("İki tuşa aynı anda bas", "Press two keys together"),
            Desc = S("A + S'ye birlikte basınca imzanı yazar", "Pressing A + S together types your signature"),
            Make = () => new Macro { Name = S("A + S imza", "A + S signature"),
                Trigger = St("hotkey", ("keys", "A + S")),
                Actions = { St("typeText", ("text", S("Saygılarımla,\nAdın Soyadın", "Best regards,\nYour Name"))) } } },

        new() { Icon = "\uE8D2", Title = S("Seçili yazıyı BÜYÜK harf yap", "Make selected text UPPERCASE"),
            Desc = S("Ctrl + Shift + U seçili metni büyük harfe çevirir", "Ctrl + Shift + U uppercases the selected text"),
            Make = () => new Macro { Name = S("BÜYÜK harf", "UPPERCASE"),
                Trigger = St("hotkey", ("keys", "Ctrl + Shift + U")),
                Actions = { St("transformText", ("cmd", "upper")) } } },

        new() { Icon = "\uE88E", Title = S("USB takılınca klasörünü aç", "Open a USB drive when plugged"),
            Desc = S("Flaş bellek takılınca içini açar", "Opens the drive when you plug it in"),
            Make = () => new Macro { Name = S("USB aç", "Open USB"),
                Trigger = St("usbDrive", ("event", "in")),
                Actions = { St("openApp", ("path", S("{surucu}", "{drive}")), ("wait", "0")) } } },

        new() { Icon = "\uE722", Title = S("Ekran görüntüsü kısayolu", "Screenshot hotkey"),
            Desc = S("F8 öndeki pencerenin görüntüsünü Resimler'e kaydeder", "F8 saves the front window to Pictures"),
            Make = () => new Macro { Name = S("Ekran görüntüsü", "Screenshot"),
                Trigger = St("hotkey", ("keys", "F8")),
                Actions = { St("screenshot", ("area", "window"), ("to", "both")), St("playSound", ("sound", "ding")) } } },
    };
}
