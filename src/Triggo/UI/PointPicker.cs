using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Triggo.Core;
using Triggo.Native;

namespace Triggo.UI;

/// <summary>
/// Ekrandan nokta seçici: küçük, her zaman üstte bir hap pencere imlecin gerçek
/// piksel konumunu gösterir; Ctrl'ye basınca o nokta seçilir, Esc iptal eder.
/// (Tam ekran kaplama yerine bu yöntem, farklı DPI'lı çoklu monitörlerde de doğru çalışır.)
/// </summary>
public sealed class PointPicker : Window
{
    readonly TaskCompletionSource<(int x, int y)?> _tcs = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    readonly TextBlock _coords = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    bool _ctrlArmed;
    bool _atBottom;

    public static Task<(int x, int y)?> Pick()
    {
        var p = new PointPicker();
        p.Show();
        return p._tcs.Task;
    }

    PointPicker()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];

        var title = new TextBlock
        {
            Text = Loc.S("İmleci hedefin üstüne getir ve  Ctrl  tuşuna bas   ·   Esc: iptal",
                         "Move the cursor over the target and press  Ctrl   ·   Esc: cancel"),
            Foreground = (Brush)Application.Current.Resources["TextBrush"], FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
        };
        _coords.Foreground = (Brush)Application.Current.Resources["AccentBrush"];

        var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = (Brush)Application.Current.Resources["AccentGradient"], Margin = new Thickness(0, 0, 12, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(title);
        row.Children.Add(_coords);

        Content = new Border
        {
            Margin = new Thickness(20),
            Padding = new Thickness(18, 12, 18, 12),
            CornerRadius = new CornerRadius(14),
            Background = (Brush)Application.Current.Resources["Surface3Brush"],
            BorderBrush = (Brush)Application.Current.Resources["AccentGradient"],
            BorderThickness = new Thickness(1.5),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 },
            Child = row,
        };

        Loaded += (_, _) => { Place(false); Anim.In(this, -16); };
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
        Anim.Float(dot, OpacityProperty, 1, 0.3, 0.6);
    }

    void Place(bool bottom)
    {
        _atBottom = bottom;
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = bottom ? wa.Bottom - ActualHeight - 10 : wa.Top + 10;
    }

    void Poll()
    {
        Win32.GetCursorPos(out var p);
        _coords.Text = $"X {p.X}   Y {p.Y}";

        // İmleç hapın üstüne gelirse hapı karşı kenara taşı
        var src = PresentationSource.FromVisual(this);
        if (src?.CompositionTarget != null)
        {
            var m = src.CompositionTarget.TransformToDevice;
            var top = Top * m.M22;
            var bottom = (Top + ActualHeight) * m.M22;
            if (p.Y >= top - 20 && p.Y <= bottom + 20) Place(!_atBottom);
        }

        var ctrl = Win32.IsDown(InputSim.VK_CONTROL);
        if (!ctrl) _ctrlArmed = true;
        else if (_ctrlArmed) { Finish((p.X, p.Y)); return; }
        if (Win32.IsDown(0x1B)) Finish(null);
    }

    void Finish((int x, int y)? result)
    {
        _timer.Stop();
        Close();
        _tcs.TrySetResult(result);
    }
}
