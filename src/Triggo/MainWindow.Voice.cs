using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Triggo.Core;
using Triggo.UI;
using static Triggo.Core.Loc;

namespace Triggo;

/// <summary>Ayarlar › Sesli komutlar: açma (varsayılan kapalı), dil, ses tanıtma, indirme.</summary>
public partial class MainWindow
{
    TextBlock? _voiceStatus, _voiceHeard;
    Border? _voiceLevel;
    FrameworkElement? _voiceLevelTrack;
    bool _voiceMoreOpen;

    /// <summary>Ayarlar açıkken mikrofon testi: seviye çubuğu ve son duyulan.</summary>
    void HookVoiceEvents()
    {
        Voice.StateChanged += () => Dispatcher.BeginInvoke(UpdateVoiceStatus);
        Voice.LevelChanged += lv => Dispatcher.BeginInvoke(() =>
        {
            if (_voiceLevel == null || _voiceLevelTrack == null) return;
            _voiceLevel.Width = Math.Max(0, _voiceLevelTrack.ActualWidth * lv);
        });
        Voice.Recognized += (text, match, why) => Dispatcher.BeginInvoke(() =>
        {
            if (_voiceHeard == null) return;
            _voiceHeard.Text = match != null
                ? F("Duydum: “{0}” → komut çalıştı ✓", "Heard: “{0}” → command ran ✓", text)
                : F("Duydum: “{0}” · {1}", "Heard: “{0}” · {1}", text, why);
            _voiceHeard.Foreground = Res(match != null ? "CondBrush" : "SubBrush");
            Anim.In(_voiceHeard, 6, 0, 200);
        });
    }

    /// <summary>Mikrofon testi sadece Ayarlar sayfası ekrandayken ve sesli komutlar açıkken çalışır.</summary>
    void UpdateVoiceMonitor() =>
        Voice.SetMonitor(Store.Settings.VoiceEnabled && IsVisible && WindowState != WindowState.Minimized && _page == SettingsPage);

    static IEnumerable<Macro> VoiceMacros() => Store.Macros.Where(m => m.Trigger?.Kind == "voice" && m.Trigger.Get("phrase").Trim().Length > 0);

    UIElement VoiceCard()
    {
        var st = Store.Settings;
        _voiceStatus = _voiceHeard = null;
        _voiceLevel = null;
        _voiceLevelTrack = null;
        var rows = new List<UIElement>
        {
            Row(S("Sesli komutlar", "Voice commands"),
                S("Söylediğin komutları dinler. Tamamen bu bilgisayarda, internetsiz çalışır; ses hiçbir yere gönderilmez ya da kaydedilmez. Kapalıyken mikrofona hiç dokunulmaz.",
                  "Listens for the commands you say. Runs fully on this PC, offline; audio is never sent or saved. When off, the microphone is never touched."),
                Switch(st.VoiceEnabled, ToggleVoice)),
        };

        if (st.VoiceEnabled)
        {
            _voiceStatus = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 0, 18, 14) };
            UpdateVoiceStatus();
            rows[0] = WithStatus(rows[0], _voiceStatus);

            // Komut yoksa tek tıkla ekle
            var commands = VoiceMacros().ToList();
            rows.Add(Row(commands.Count == 0 ? S("İlk sesli komutunu ekle", "Add your first voice command") : S("Sesli komut ekle", "Add a voice command"),
                commands.Count == 0
                    ? S("Bir cümle söyleyince çalışan yeni bir makro: örn. “sesi kapat”.", "A new macro that runs when you say a phrase, e.g. “mute the sound”.")
                    : F("{0} sesli komut var. Yenisi için bir makroda tetikleyici olarak “Sesli komut söyleyince”yi seç.", "You have {0} voice commands. For a new one pick “Voice command” as a macro's trigger.", commands.Count),
                ActionBtn(S("Ekle", "Add"), NewVoiceMacro)));

            // Mikrofon testi
            var test = new StackPanel();
            var track = new Grid { Height = 8, Margin = new Thickness(0, 2, 0, 8) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Res("Surface3Brush") });
            _voiceLevel = new Border { CornerRadius = new CornerRadius(4), Background = Res("CondBrush"), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Children.Add(_voiceLevel);
            _voiceLevelTrack = track;
            _voiceHeard = new TextBlock
            {
                FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Res("SubBrush"),
                Text = Voice.LastHeard.Length > 0 ? F("Duydum: “{0}”", "Heard: “{0}”", Voice.LastHeard) : S("Bir şey söyle: duyduğum burada görünür.", "Say something: what I hear shows up here."),
            };
            test.Children.Add(track);
            test.Children.Add(_voiceHeard);
            test.Width = 300;
            rows.Add(Row(S("Mikrofon testi", "Microphone test"),
                S("Çubuk konuşunca dolmalı. Dolmuyorsa “Daha fazla”dan başka bir mikrofon seç.", "The bar should fill when you speak. If not, pick another microphone under “More”."), test));

            rows.Add(Row(S("Ses dili", "Voice language"), S("Komutları hangi dilde söyleyeceksin?", "Which language will you speak?"),
                Choice(Voice.Models.Select(m => (m.Lang, m.Name)).ToArray(), Voice.CurrentModel.Lang, ChangeVoiceLanguage)));

            var enroll = new StackPanel { Orientation = Orientation.Horizontal };
            enroll.Children.Add(ActionBtn(Voice.Enrolled ? S("Yeniden tanıt", "Teach again") : S("Sesimi tanıt", "Teach my voice"), StartEnroll));
            if (Voice.Enrolled)
            {
                var forget = ActionBtn(S("Unut", "Forget"), () => Confirm(S("Sesin unutulsun mu?", "Forget your voice?"),
                    S("Komutlar yeniden herkesin sesiyle çalışır.", "Commands will work with anyone's voice again."), S("Unut", "Forget"), () =>
                    {
                        Voice.Forget();
                        BuildSettings();
                        ShowToast(S("Ses izi silindi", "Voice print deleted"));
                    }));
                forget.Margin = new Thickness(8, 0, 0, 0);
                enroll.Children.Add(forget);
            }
            rows.Add(Row(S("Sesimi tanıt", "Teach it my voice"),
                Voice.Enrolled ? S("Sesin tanıtıldı. Komutlar sadece senin sesinle çalışır.", "Your voice is set up. Commands only work with your voice.")
                               : S("İstersen sesini tanıt: komutlar sadece sen söyleyince çalışsın. Tanıtmazsan herkesin sesiyle çalışır.",
                                   "Optional: teach it your voice so commands only work when you say them. Otherwise anyone's voice works."),
                enroll));
            if (Voice.Enrolled)
                rows.Add(Row(S("Sadece benim sesim", "Only my voice"), S("Kapatırsan herkesin sesiyle çalışır.", "Turn off to accept anyone's voice."),
                    Switch(st.VoiceOnlyMe, v => { st.VoiceOnlyMe = v; Store.SaveSettings(); RestartVoice(); })));

            // Ayrıntılar
            var adv = new StackPanel { Margin = new Thickness(18, 0, 18, 6) };
            var mics = new List<(string, string)> { ("", S("Windows'un varsayılanı", "Windows default")) };
            try { mics.AddRange(Triggo.Native.WaveIn.Devices().Distinct().Select(d => (d, d))); } catch { }
            if (st.VoiceMic.Length > 0 && !mics.Any(m => m.Item1 == st.VoiceMic)) mics.Add((st.VoiceMic, st.VoiceMic + S(" (takılı değil)", " (not connected)")));
            var micBox = ChoiceBox(mics.ToArray(), st.VoiceMic, v => { st.VoiceMic = v; Store.SaveSettings(); RestartVoice(); });
            micBox.Width = 260;
            adv.Children.Add(DetailRow(S("Mikrofon", "Microphone"),
                S("Birden fazla mikrofon varsa (ör. sanal mikrofonlar) hangisinin dinleneceğini seç.", "If you have several microphones (e.g. virtual ones), pick which one to listen to."), micBox));
            var flex = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = st.VoiceFlexible };
            flex.Click += (_, _) => { st.VoiceFlexible = flex.IsChecked == true; Store.SaveSettings(); };
            adv.Children.Add(DetailRow(S("Farklı söyleyişleri de anla", "Understand other wordings too"),
                S("Açıkken komutu birebir aynı söylemen gerekmez: “siteye gir” yerine “siteyi aç” ya da “lütfen siteye girer misin” de çalışır. “Aç” ile “kapat” gibi zıt sözler asla karışmaz. Kapalıyken sadece yazdığın cümle çalışır.",
                  "When on, you don't have to say the command word for word: “open the site” also works for “go to the site”. Opposites like “open” and “close” never get mixed up. When off, only the exact phrase works."), flex));
            adv.Children.Add(DetailRow(S("Ses eşleşmesi", "Voice matching"),
                S("Seni bazen tanımıyorsa “Gevşek”, başkası da çalıştırabiliyorsa “Sıkı” seç.", "Pick “Loose” if it sometimes misses you, “Strict” if others can trigger it."),
                ChoiceBox(new[] { ("loose", S("Gevşek", "Loose")), ("normal", S("Normal", "Normal")), ("strict", S("Sıkı", "Strict")) },
                    st.VoiceStrictness, v => { st.VoiceStrictness = v; Store.SaveSettings(); })));
            var heard = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = st.VoiceShowHeard };
            heard.Click += (_, _) => { st.VoiceShowHeard = heard.IsChecked == true; Store.SaveSettings(); };
            adv.Children.Add(DetailRow(S("Duyduğu komutu göster", "Show the heard command"), S("Komut çalışınca köşede “Duydum: …” yazar.", "Shows “Heard: …” in the corner."), heard));
            adv.Children.Add(DetailRow(S("Ses dosyalarını sil", "Delete voice files"),
                F("Ses motoru, dil modelleri ve ses izi: {0} MB. Silersen sesli komutlar kapanır.", "Voice engine, models and voice print: {0} MB. Deleting turns voice commands off.", Voice.DiskBytes() / 1048576),
                ActionBtn(S("Sil", "Delete"), () => Confirm(S("Ses dosyaları silinsin mi?", "Delete voice files?"),
                    S("Sesli komutlar kapanır; tekrar açarsan yeniden indirilir.", "Voice commands turn off; turning them on downloads again."), S("Sil", "Delete"), () =>
                    {
                        st.VoiceEnabled = false;
                        Store.SaveSettings();
                        Voice.SetMonitor(false);
                        Voice.DeleteAll();
                        App.Triggers.Rebuild();
                        BuildSettings();
                    }))));
            var more = MoreToggle(S("Daha fazla", "More"), adv, _voiceMoreOpen, o => _voiceMoreOpen = o);
            more.Margin = new Thickness(6, 4, 0, 10);
            rows.Add(more);
        }
        return Card(rows.ToArray());
    }

    /// <summary>Tetikleyicisi "Sesli komut söyleyince" olan yeni bir makro açar ve sözü sorar.</summary>
    void NewVoiceMacro()
    {
        var def = Catalog.Get("voice")!;
        var m = new Macro();
        OpenEditor(m, true);
        // Söylenecek cümleyi hemen sor; sonra "Bir adım daha ekle" ile istediğin kadar adım eklenir
        OpenForm(def, def.NewStep(), true, s => { m.Trigger = s; RenderFlow(true); });
    }

    static UIElement WithStatus(UIElement row, TextBlock status)
    {
        var sp = new StackPanel();
        sp.Children.Add(row);
        sp.Children.Add(status);
        return sp;
    }

    void UpdateVoiceStatus()
    {
        if (_voiceStatus == null) return;
        var commands = VoiceMacros().Where(m => m.Enabled && m.Actions.Count > 0).ToList();
        var (text, brush) = Voice.Current switch
        {
            Voice.State.Listening => (F("● Dinliyor · {0} komut", "● Listening · {0} commands", commands.Count) + (Voice.Enrolled && Store.Settings.VoiceOnlyMe ? S(" · sadece senin sesin", " · your voice only") : ""), "CondBrush"),
            Voice.State.Loading => (S("Hazırlanıyor…", "Getting ready…"), "SubBrush"),
            Voice.State.NoMic or Voice.State.Error => ("⚠ " + Voice.LastError, "DangerBrush"),
            _ when Store.Settings.PauseAll => (S("Makrolar duraklatıldı", "Macros are paused"), "SubBrush"),
            _ when commands.Count == 0 => (S("Henüz sesli komut yok: aşağıdan ekleyebilirsin.", "No voice commands yet: add one below."), "SubBrush"),
            _ => (S("Hazır", "Ready"), "SubBrush"),
        };
        // Modelin tanımadığı kelimeler: o kelimeler duyulamaz
        var warn = commands.Select(m => (phrase: m.Trigger!.Get("phrase").Trim(), unk: Voice.UnknownWords(m.Trigger.Get("phrase"))))
            .Where(x => x.unk.Count > 0).Take(3)
            .Select(x => F("⚠ “{0}”: ses modeli şu kelimeleri tanımıyor: {1}. Başka bir kelime kullan.", "⚠ “{0}”: the voice model doesn't know: {1}. Use another word.", x.phrase, string.Join(", ", x.unk)))
            .ToList();
        _voiceStatus.Inlines.Clear();
        _voiceStatus.Inlines.Add(new System.Windows.Documents.Run(text) { Foreground = TryFindResource(brush) as Brush ?? Res("SubBrush") });
        foreach (var w in warn)
            _voiceStatus.Inlines.Add(new System.Windows.Documents.Run("\n" + w) { Foreground = Res("DangerBrush") });
    }

    void RestartVoice()
    {
        Voice.Shutdown();
        App.Triggers.Rebuild();
    }

    void ToggleVoice(bool on)
    {
        var st = Store.Settings;
        if (!on)
        {
            st.VoiceEnabled = false;
            Store.SaveSettings();
            App.Triggers.Rebuild();
            BuildSettings();
            return;
        }
        EnsureVoicePack(Voice.CurrentModel, false, () =>
        {
            st.VoiceEnabled = true;
            Store.SaveSettings();
            App.Triggers.Rebuild();
            BuildSettings();
            ShowToast(S("Sesli komutlar açıldı", "Voice commands are on"));
        }, BuildSettings);
    }

    void ChangeVoiceLanguage(string lang)
    {
        if (lang == Voice.CurrentModel.Lang) return;
        var model = Voice.ModelFor(lang);
        Dispatcher.BeginInvoke(() => EnsureVoicePack(model, false, () =>
        {
            Store.Settings.VoiceLanguage = lang;
            Store.SaveSettings();
            RestartVoice();
            BuildSettings();
        }, BuildSettings));
    }

    /// <summary>Eksik ses dosyası varsa ne indirileceğini söyler, onay alır, indirir.</summary>
    void EnsureVoicePack(Voice.ModelInfo model, bool speaker, Action done, Action cancelled)
    {
        var mb = Voice.DownloadMb(model, speaker);
        if (mb == 0) { done(); return; }
        var what = new List<string>();
        if (!Voice.EngineReady) what.Add(S("ses motoru", "the voice engine"));
        if (!Voice.HasModel(model)) what.Add(F("{0} dil modeli", "the {0} language model", model.Name));
        if (speaker && !Voice.HasSpeakerModel) what.Add(S("ses tanıtma modeli", "the speaker model"));
        Confirm(S("Ses paketi indirilsin mi?", "Download the voice pack?"),
            F("Bir kez {0} MB indirilecek ({1}). Sonra her şey bu bilgisayarda, internetsiz çalışır. Kaynak: nuget.org ve alphacephei.com (Vosk, açık kaynak); ses motoru imzasıyla doğrulanır.",
              "A one-time {0} MB download ({1}). After that everything runs on this PC, offline. Source: nuget.org and alphacephei.com (Vosk, open source); the engine is verified by its hash.",
              mb, string.Join(", ", what)),
            S("İndir", "Download"), () => Dispatcher.BeginInvoke(() => Download(model, speaker, done, cancelled)));
        // Onay penceresi kapatılırsa ayarı geri al
        var gen = _dlgGen;
        Delay(400, () => WatchClosed(gen, cancelled));
    }

    void WatchClosed(int gen, Action cancelled)
    {
        if (gen != _dlgGen) return; // başka pencere açıldı (indirme başladı)
        if (Overlay.Visibility != Visibility.Visible) { cancelled(); return; }
        Delay(300, () => WatchClosed(gen, cancelled));
    }

    void Download(Voice.ModelInfo model, bool speaker, Action done, Action cancelled)
    {
        var cts = new CancellationTokenSource();
        var body = new StackPanel();
        var label = new TextBlock { Text = S("Başlıyor…", "Starting…"), Style = (Style)FindResource("Sub"), FontSize = 13.5, Margin = new Thickness(0, 0, 0, 12) };
        var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Res("Surface3Brush") };
        var fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Res("AccentGradient"), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var bar = new Grid();
        bar.Children.Add(track);
        bar.Children.Add(fill);
        body.Children.Add(label);
        body.Children.Add(bar);
        var cancel = ActionBtn(S("İptal", "Cancel"), () => cts.Cancel());
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        cancel.Margin = new Thickness(0, 18, 0, 6);
        body.Children.Add(cancel);
        OpenDialog("", "Action", S("Ses paketi indiriliyor", "Downloading the voice pack"), S("Bu bir kez yapılır.", "This happens only once."), body, false);
        var gen = _dlgGen;

        Task.Run(async () =>
        {
            try
            {
                await Voice.Download(model, speaker, (text, p) => Dispatcher.BeginInvoke(() =>
                {
                    label.Text = $"{text} · %{(int)(p * 100)}";
                    fill.Width = Math.Max(0, bar.ActualWidth * p);
                }), cts.Token);
                await Dispatcher.InvokeAsync(() => { if (gen == _dlgGen) CloseDialog(); done(); });
            }
            catch (OperationCanceledException)
            {
                await Dispatcher.InvokeAsync(() => { if (gen == _dlgGen) CloseDialog(); cancelled(); ShowToast(S("İndirme iptal edildi", "Download cancelled")); });
            }
            catch (Exception ex)
            {
                Store.Log("Ses paketi: " + ex);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (gen == _dlgGen) CloseDialog();
                    cancelled();
                    ShowToast(S("İndirilemedi: ", "Download failed: ") + ex.Message, true);
                });
            }
        });
    }

    // ---------------- Ses tanıtma ----------------

    void StartEnroll() => EnsureVoicePack(Voice.CurrentModel, true, OpenEnroll, () => { });

    void OpenEnroll()
    {
        var sentences = new[]
        {
            S("Merhaba, bu benim sesim. Bilgisayarıma sesli komutları sadece ben vereceğim.", "Hello, this is my voice. I will be the only one giving my computer voice commands."),
            S("Bugün hava çok güzel; işlerimi bitirince dışarı çıkıp biraz yürüyeceğim.", "The weather is lovely today; when I finish my work I will go out for a short walk."),
            S("Bir, iki, üç, dört, beş. Sesi kıs, sonra ekranı kilitle.", "One, two, three, four, five. Turn the sound down, then lock the screen."),
        };
        var samples = new List<float[]>();
        var step = 0;
        var cts = new CancellationTokenSource();

        var body = new StackPanel();
        var info = new TextBlock { Style = (Style)FindResource("Sub"), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
            Text = S("“Başla”ya bas ve aşağıdaki cümleyi normal sesinle oku. 3 cümle, her biri 6 saniye. Kayıt sadece ses izini çıkarmak için kullanılır, saklanmaz.",
                     "Press “Start” and read the sentence below in your normal voice. 3 sentences, 6 seconds each. Audio is only used to make your voice print and is not kept.") };
        var counter = new TextBlock { FontSize = 12, Foreground = Res("FaintBrush"), Margin = new Thickness(0, 0, 0, 6) };
        var sentence = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) };
        var levelTrack = new Grid { Height = 6, Margin = new Thickness(0, 0, 0, 8) };
        var level = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Res("CondBrush"), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        levelTrack.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Res("Surface3Brush") });
        levelTrack.Children.Add(level);
        var progTrack = new Grid { Height = 6 };
        var prog = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Res("AccentGradient"), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        progTrack.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Res("Surface3Brush") });
        progTrack.Children.Add(prog);
        var start = new Button { Style = (Style)FindResource("Primary"), Content = S("Başla", "Start"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 4), Padding = new Thickness(22, 10, 22, 10) };
        body.Children.Add(info);
        body.Children.Add(counter);
        body.Children.Add(sentence);
        body.Children.Add(levelTrack);
        body.Children.Add(progTrack);
        body.Children.Add(start);

        void Show()
        {
            counter.Text = F("Cümle {0} / {1}", "Sentence {0} of {1}", step + 1, sentences.Length);
            sentence.Text = "“" + sentences[step] + "”";
            level.Width = 0;
            prog.Width = 0;
            start.IsEnabled = true;
            start.Content = step == 0 ? S("Başla", "Start") : S("Sonraki cümle", "Next sentence");
        }
        Show();
        OpenDialog("", "Action", S("Sesini tanıt", "Teach it your voice"), S("Sessiz bir yerde yap", "Do this somewhere quiet"), body, false);
        var gen = _dlgGen;

        start.Click += async (_, _) =>
        {
            start.IsEnabled = false;
            start.Content = S("Dinliyorum…", "Listening…");
            float[]? v = null;
            try
            {
                v = await Task.Run(() => Voice.RecordSample(6, (lv, p) => Dispatcher.BeginInvoke(() =>
                {
                    level.Width = levelTrack.ActualWidth * lv;
                    prog.Width = progTrack.ActualWidth * p;
                }), cts.Token));
            }
            catch (Exception ex)
            {
                Store.Log("Ses tanıtma: " + ex);
                ShowToast(S("Mikrofon kullanılamadı: ", "Microphone unavailable: ") + ex.Message, true);
            }
            if (gen != _dlgGen) return;
            if (v == null)
            {
                ShowToast(S("Seni duyamadım; biraz daha yüksek sesle tekrar dene.", "Couldn't hear you; try again a bit louder."), true);
                Show();
                return;
            }
            samples.Add(v);
            step++;
            if (step < sentences.Length) { Show(); return; }

            Voice.SavePrint(Voice.BuildPrint(samples));
            Store.Settings.VoiceOnlyMe = true;
            Store.SaveSettings();
            CloseDialog();
            BuildSettings();
            ShowToast(S("Sesin tanıtıldı · komutlar artık sadece senin sesinle çalışır", "Voice set up · commands now only work with your voice"));
        };
    }
}
