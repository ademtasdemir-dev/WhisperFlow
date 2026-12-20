using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WhisperFlow.App.Views;

/// <summary>Kleine Bausteine für die in C# aufgebauten Seiten (gleiche Styles wie in XAML).</summary>
internal static class Ui
{
    public static StackPanel Page(string title, string? subtitle, out StackPanel body)
    {
        body = new StackPanel { Margin = new Thickness(36, 28, 36, 32), MaxWidth = 1040 };
        body.Children.Add(new TextBlock { Text = title }.Styled("Text.PageTitle"));
        if (subtitle is not null) body.Children.Add(Label(subtitle, new Thickness(0, 0, 0, 20)));
        return body;
    }

    public static ScrollViewer Scroll(UIElement content) =>
        new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public static T Styled<T>(this T element, string key) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, key);
        return element;
    }

    public static T Fg<T>(this T element, string brushKey) where T : FrameworkElement
    {
        element.SetResourceReference(element is Control ? Control.ForegroundProperty : TextBlock.ForegroundProperty, brushKey);
        return element;
    }

    public static Border Card(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var c in children) panel.Children.Add(c);
        return new Border { Child = panel, Margin = new Thickness(0, 0, 0, 16) }.Styled("Card");
    }

    public static Border Card(string title, params UIElement[] children) => Card([Section(title), .. children]);

    public static TextBlock Section(string text) => new TextBlock { Text = text }.Styled("Text.Section");

    public static TextBlock Label(string text, Thickness? margin = null) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin ?? new Thickness(0) }.Styled("Text.Label");

    public static TextBlock Text(string text, double size = 14, FontWeight? weight = null) =>
        new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap };

    public static Button Button(string text, RoutedEventHandler click, bool primary = false, bool danger = false)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 10, 0) };
        if (primary) b.Styled("Button.Primary");
        else if (danger) b.Styled("Button.Danger");
        b.Click += click;
        return b;
    }

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    /// <summary>Beschriftete Zeile: links Bezeichnung, rechts Inhalt.</summary>
    public static Grid Field(string label, UIElement content, string? hint = null)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = Label(label);
        l.VerticalAlignment = VerticalAlignment.Center;
        l.Margin = new Thickness(0, 0, 12, 0);
        g.Children.Add(l);
        if (hint is not null)
        {
            var stack = new StackPanel();
            stack.Children.Add(content);
            stack.Children.Add(Label(hint, new Thickness(0, 4, 0, 0)));
            content = stack;
        }

        Grid.SetColumn(content, 1);
        g.Children.Add(content);
        return g;
    }

    public static CheckBox Switch(string text, bool value, Action<bool> changed)
    {
        var c = new CheckBox { Content = text, IsChecked = value };
        c.Checked += (_, _) => changed(true);
        c.Unchecked += (_, _) => changed(false);
        return c;
    }

    /// <summary>Segment-Auswahl (wie Theme-Umschalter).</summary>
    public static Border Segment<T>(IEnumerable<(T Value, string Text)> options, T current, Action<T> changed)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var group = Guid.NewGuid().ToString("N");
        foreach (var (value, text) in options)
        {
            var rb = new RadioButton { Content = text, GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(value, current) }.Styled("RadioButton.Segment");
            var v = value;
            rb.Checked += (_, _) => changed(v);
            panel.Children.Add(rb);
        }

        var border = new Border { Child = panel, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left };
        border.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        border.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        return border;
    }

    public static TextBox TextBox(string value, double width = 320, bool multiline = false, double height = double.NaN)
    {
        var t = new TextBox { Text = value, Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        if (multiline)
        {
            t.AcceptsReturn = true;
            t.TextWrapping = TextWrapping.Wrap;
            t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            t.VerticalContentAlignment = VerticalAlignment.Top;
            t.Height = double.IsNaN(height) ? 160 : height;
        }

        return t;
    }

    /// <summary>Zahlenfeld, übernimmt bei Enter oder Fokusverlust.</summary>
    public static TextBox Number(int value, Action<int> changed, double width = 80)
    {
        var t = new TextBox { Text = value.ToString(System.Globalization.CultureInfo.CurrentCulture), Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        void Commit()
        {
            if (int.TryParse(t.Text, out var v)) changed(v);
        }

        t.LostFocus += (_, _) => Commit();
        t.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit();
        };
        return t;
    }

    public static ComboBox Combo<T>(IEnumerable<(T Value, string Text)> options, T current, Action<T> changed, double width = 320)
    {
        var items = options.ToList();
        var c = new ComboBox { Width = width, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = items.Select(o => o.Text).ToList() };
        c.SelectedIndex = Math.Max(0, items.FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, current)));
        c.SelectionChanged += (_, _) =>
        {
            if (c.SelectedIndex >= 0) changed(items[c.SelectedIndex].Value);
        };
        return c;
    }

    public static Border Tile(string value, string caption)
    {
        var p = new StackPanel();
        p.Children.Add(new TextBlock { Text = value, FontSize = 26, FontWeight = FontWeights.SemiBold }.Fg("Brush.AccentText"));
        p.Children.Add(Label(caption));
        return new Border { Child = p, Margin = new Thickness(0, 0, 12, 12), MinWidth = 180 }.Styled("Card");
    }

    public static WrapPanel Tiles(params Border[] tiles)
    {
        var w = new WrapPanel();
        foreach (var t in tiles) w.Children.Add(t);
        return w;
    }

    /// <summary>Zweispaltiges Layout: Liste links, Editor rechts.</summary>
    public static Grid MasterDetail(UIElement master, UIElement detail, double masterWidth = 340)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(masterWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(master);
        Grid.SetColumn(detail, 2);
        g.Children.Add(detail);
        return g;
    }

    public static bool Confirm(DependencyObject owner, string text, string title = "WhisperFlow") =>
        MessageBox.Show(Window.GetWindow(owner), text, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public static void CopyToClipboard(string text)
    {
        for (var i = 0; i < 3; i++)
        {
            try
            {
                Clipboard.SetText(text);
                return;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                Thread.Sleep(40); // Zwischenablage kurz von einem anderen Programm belegt
            }
        }
    }

    public static string Ago(DateTimeOffset utc)
    {
        var local = utc.ToLocalTime();
        var today = DateTime.Today;
        return local.Date == today ? $"heute {local:HH:mm}" : local.Date == today.AddDays(-1) ? $"gestern {local:HH:mm}" : local.ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
    }

    public static string Preview(string text, int max = 140)
    {
        var t = text.ReplaceLineEndings(" ").Trim();
        return t.Length > max ? t[..(max - 1)] + "…" : t;
    }

    public static string LanguageName(string code) => code switch
    {
        "de" => "Deutsch",
        "tr" => "Türkisch",
        "en" => "Englisch",
        "auto" => "Automatisch",
        _ => code
    };

    /// <summary>Einfaches Balkendiagramm (z. B. Wörter pro Tag).</summary>
    public sealed class BarChart : FrameworkElement
    {
        private readonly IReadOnlyList<(string Label, double Value)> _data;

        public BarChart(IReadOnlyList<(string Label, double Value)> data)
        {
            _data = data;
            Height = 180;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_data.Count == 0 || ActualWidth <= 0) return;
            var accent = (Brush)FindResource("Brush.Accent");
            var muted = (Brush)FindResource("Brush.TextSecondary");
            var grid = new Pen((Brush)FindResource("Brush.Border"), 1);
            var max = Math.Max(1, _data.Max(d => d.Value));
            var chartH = ActualHeight - 22;
            var step = ActualWidth / _data.Count;
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            dc.DrawLine(grid, new Point(0, chartH + 0.5), new Point(ActualWidth, chartH + 0.5));
            for (var i = 0; i < _data.Count; i++)
            {
                var (label, value) = _data[i];
                var h = value / max * (chartH - 18);
                var bw = Math.Min(28, step * 0.6);
                var x = i * step + (step - bw) / 2;
                if (value > 0) dc.DrawRoundedRectangle(accent, null, new Rect(x, chartH - h, bw, h), 3, 3);
                var ft = new FormattedText(label, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, muted, dpi);
                dc.DrawText(ft, new Point(i * step + (step - ft.Width) / 2, chartH + 5));
                if (value > 0)
                {
                    var vt = new FormattedText(value.ToString("0", System.Globalization.CultureInfo.CurrentCulture), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, muted, dpi);
                    dc.DrawText(vt, new Point(i * step + (step - vt.Width) / 2, chartH - h - 14));
                }
            }
        }
    }

    public static Popup? None => null;
}
