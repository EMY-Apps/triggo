using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Triggo.UI;

/// <summary>Tüm geçiş animasyonları tek yerde: yumuşak, kısa, tutarlı.</summary>
public static class Anim
{
    static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
    static readonly IEasingFunction Spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };

    static Duration D(int ms) => new(TimeSpan.FromMilliseconds(ms));

    /// <summary>
    /// Öğenin kaydırma dönüşümü. Basınca küçülen düğmelerin (ScaleTransform) dönüşümü asla değiştirilmez:
    /// değiştirilirse basma animasyonu "RenderTransform.ScaleX"i bulamaz, hata verir ve tıklama hiç gerçekleşmez.
    /// </summary>
    static TranslateTransform? Translate(UIElement el)
    {
        switch (el.RenderTransform)
        {
            case TranslateTransform t: return t;
            case TransformGroup g:
                foreach (var c in g.Children) if (c is TranslateTransform tt) return tt;
                return null;
            case MatrixTransform m when m.Matrix.IsIdentity: break; // varsayılan (dönüşüm yok)
            case null: break;
            default: return null;
        }
        var n = new TranslateTransform();
        el.RenderTransform = n;
        return n;
    }

    /// <summary>Düğme gibi ölçekli öğeler için: kaydırmak yerine hafifçe büyüyerek gelir.</summary>
    static void ScaleIn(UIElement el, int ms, TimeSpan begin)
    {
        if (el.RenderTransform is not ScaleTransform s0) return;
        var s = s0.IsFrozen ? s0.Clone() : s0; // stilden gelen ortak dönüşüm dondurulmuştur
        if (!ReferenceEquals(s, s0)) el.RenderTransform = s;
        if (el is FrameworkElement fe && fe.RenderTransformOrigin == default) fe.RenderTransformOrigin = new Point(0.5, 0.5);
        var a = new DoubleAnimation(0.97, 1, D(ms + 60)) { BeginTime = begin, EasingFunction = Out, FillBehavior = FillBehavior.Stop };
        s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>Saydamdan görünüre, hafifçe kayarak gelir.</summary>
    public static void In(UIElement el, double fromY = 12, double fromX = 0, int ms = 320, int delay = 0)
    {
        var begin = TimeSpan.FromMilliseconds(delay);
        el.Opacity = 0;
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, D(ms)) { BeginTime = begin, EasingFunction = Out });
        var t = Translate(el);
        if (t == null) { ScaleIn(el, ms, begin); return; }
        t.BeginAnimation(TranslateTransform.YProperty, fromY == 0 ? null : new DoubleAnimation(fromY, 0, D(ms + 60)) { BeginTime = begin, EasingFunction = Out });
        t.BeginAnimation(TranslateTransform.XProperty, fromX == 0 ? null : new DoubleAnimation(fromX, 0, D(ms + 60)) { BeginTime = begin, EasingFunction = Out });
    }

    public static void Fade(UIElement el, double to, int ms, Action? done = null)
    {
        var a = new DoubleAnimation(to, D(ms)) { EasingFunction = Out };
        if (done != null) a.Completed += (_, _) => done();
        el.BeginAnimation(UIElement.OpacityProperty, a);
    }

    /// <summary>Açılır pencere: hafif büyüyerek ve yaylanarak gelir.</summary>
    public static void Pop(FrameworkElement el, bool show, Action? done = null)
    {
        var g = (TransformGroup)el.RenderTransform;
        var s = (ScaleTransform)g.Children[0];
        var t = (TranslateTransform)g.Children[1];
        if (show)
        {
            s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1, D(340)) { EasingFunction = Spring });
            s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, D(340)) { EasingFunction = Spring });
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, D(340)) { EasingFunction = Out });
            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, D(200)));
        }
        else
        {
            s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, D(150)));
            s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, D(150)));
            var a = new DoubleAnimation(0, D(150));
            if (done != null) a.Completed += (_, _) => done();
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }
    }

    /// <summary>Sonsuz yumuşak salınım (süzülen logo, nefes alan durum noktası vb.).</summary>
    public static void Float(DependencyObject target, DependencyProperty prop, double from, double to, double seconds)
    {
        var a = new DoubleAnimation(from, to, new Duration(TimeSpan.FromSeconds(seconds)))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        ((IAnimatable)target).BeginAnimation(prop, a);
    }

    /// <summary>Hata vurgusu: hafifçe sağa sola sallanır.</summary>
    public static void Shake(UIElement el)
    {
        var t = Translate(el);
        if (t == null) return;
        var a = new DoubleAnimationUsingKeyFrames { Duration = D(360) };
        foreach (var (v, ms) in new[] { (0.0, 0), (-8.0, 60), (7.0, 120), (-5.0, 180), (3.0, 240), (0.0, 360) })
            a.KeyFrames.Add(new EasingDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        t.BeginAnimation(TranslateTransform.XProperty, a);
    }
}
