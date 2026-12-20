using WhisperFlow.Core.Logging;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using WhisperFlow.Core.Data;

namespace WhisperFlow.App.Views;

/// <summary>Verlauf aller Diktate: Suche (Volltext), Favoriten, Bearbeiten, Rohtext ansehen, Audio abspielen, Export, Löschen.</summary>
public sealed class RecordingsPage : UserControl, IRefreshablePage
{
    private readonly AppServices _services;
    private readonly RecordingLibrary _library;
    private readonly TextBox _search = Ui.TextBox("", 220);
    private readonly CheckBox _favoritesOnly;
    private readonly ListBox _list = new() { MinHeight = 300 };
    private readonly StackPanel _detail = new();
    private readonly TextBlock _count = Ui.Label("");
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private SoundPlayer? _player;

    public RecordingsPage(AppServices services)
    {
        _services = services;
        _library = new RecordingLibrary(services.Database);
        Ui.Page("Aufnahmen", "Alle Diktate mit Rohtext. Der Rohtext bleibt immer erhalten, auch wenn Sie den Text bearbeiten.", out var body);
        _favoritesOnly = Ui.Switch("Nur Favoriten", false, _ => Reload());
        _search.ToolTip = "Suchen";
        _search.TextChanged += (_, _) =>
        {
            _searchDelay.Stop();
            _searchDelay.Start();
        };
        _searchDelay.Tick += (_, _) =>
        {
            _searchDelay.Stop();
            Reload();
        };
        _list.SelectionChanged += (_, _) => ShowDetail();

        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        toolbar.Children.Add(Ui.Label("Suche "));
        toolbar.Children.Add(_search);
        _favoritesOnly.Margin = new Thickness(18, 0, 18, 0);
        toolbar.Children.Add(_favoritesOnly);
        toolbar.Children.Add(Ui.Button("Alle exportieren …", (_, _) => ExportList(_library.Search(_search.Text, _favoritesOnly.IsChecked == true, int.MaxValue))));
        toolbar.Children.Add(Ui.Button("Alle löschen …", (_, _) => DeleteAll(), danger: true));
        body.Children.Add(toolbar);

        var left = new DockPanel();
        DockPanel.SetDock(_count, Dock.Top);
        left.Children.Add(_count);
        left.Children.Add(_list);
        body.Children.Add(Ui.MasterDetail(left, _detail, 380));
        Content = Ui.Scroll(body);
        Unloaded += (_, _) => _player?.Stop();
        Reload();
    }

    public void RefreshPage() => Reload();

    private void Reload()
    {
        var selected = (_list.SelectedItem as ListBoxItem)?.Tag as long?;
        _list.Items.Clear();
        var items = _library.Search(_search.Text, _favoritesOnly.IsChecked == true);
        foreach (var r in items)
        {
            var p = new StackPanel();
            var head = new DockPanel();
            var star = new TextBlock { Text = r.Favorite ? "★" : "", Margin = new Thickness(6, 0, 0, 0) }.Fg("Brush.AccentText");
            DockPanel.SetDock(star, Dock.Right);
            head.Children.Add(star);
            head.Children.Add(Ui.Label($"{Ui.Ago(r.CreatedUtc)} · {Ui.LanguageName(r.Language)} · {r.AudioDurationMs / 1000.0:0.0} s{(r.ProcessingMode == "correction" ? " · Korrektur" : "")}"));
            p.Children.Add(head);
            if (!string.IsNullOrWhiteSpace(r.Title)) p.Children.Add(new TextBlock { Text = r.Title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 0) });
            p.Children.Add(new TextBlock { Text = Ui.Preview(r.FinalText, 160), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), MaxHeight = 60 });
            _list.Items.Add(new ListBoxItem { Content = p, Tag = r.Id });
        }

        _count.Text = items.Count == 0
            ? string.IsNullOrWhiteSpace(_search.Text) ? "Noch keine Aufnahmen. Drücken Sie F9 in einem beliebigen Programm, um zu diktieren." : "Keine Treffer."
            : $"{items.Count} Aufnahme(n)";
        _count.Margin = new Thickness(0, 0, 0, 8);
        var again = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (long)i.Tag == selected) ?? _list.Items.OfType<ListBoxItem>().FirstOrDefault();
        if (again is not null) _list.SelectedItem = again;
        else ShowDetail();
    }

    private void ShowDetail()
    {
        _player?.Stop();
        _detail.Children.Clear();
        if ((_list.SelectedItem as ListBoxItem)?.Tag is not long id || _library.Get(id) is not { } r)
        {
            _detail.Children.Add(Ui.Card(Ui.Label("Wählen Sie links eine Aufnahme aus.")));
            return;
        }

        var title = Ui.TextBox(r.Title, double.NaN);
        title.HorizontalAlignment = HorizontalAlignment.Stretch;
        var text = Ui.TextBox(r.FinalText, double.NaN, multiline: true, height: 200);
        text.HorizontalAlignment = HorizontalAlignment.Stretch;
        var info = $"{r.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm} · {Ui.LanguageName(r.Language)} · {r.ModelId} ({r.Backend}) · {r.AudioDurationMs / 1000.0:0.0} s Audio · erkannt in {r.TranscriptionMs} ms" +
                   (r.CorrectionMs is { } cm ? $" · Korrektur {cm} ms" : "") + $" · {r.WordCount} Wörter" + (r.Inserted ? " · eingefügt" : "");
        var card = Ui.Card(Ui.Label(info, new Thickness(0, 0, 0, 10)), Ui.Field("Titel", title), Ui.Label("Text", new Thickness(0, 6, 0, 4)), text);

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(Ui.Button("Speichern", (_, _) =>
        {
            _library.UpdateText(r.Id, title.Text, text.Text);
            Reload();
        }, primary: true));
        buttons.Children.Add(Ui.Button("Kopieren", (_, _) => Ui.CopyToClipboard(text.Text)));
        buttons.Children.Add(Ui.Button(r.Favorite ? "★ Favorit entfernen" : "☆ Als Favorit", (_, _) =>
        {
            _library.SetFavorite(r.Id, !r.Favorite);
            Reload();
        }));
        buttons.Children.Add(Ui.Button("Als Notiz speichern", (s, _) =>
        {
            new NoteRepository(_services.Database).Add(string.IsNullOrWhiteSpace(title.Text) ? $"Diktat vom {r.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm}" : title.Text, text.Text, r.Id);
            if (s is Button b) { b.Content = "✓ Als Notiz gespeichert"; b.IsEnabled = false; }
        }));
        var audioPath = r.AudioFile is { Length: > 0 } f ? Path.Combine(_services.Paths.AudioDirectory, f) : null;
        if (audioPath is not null && File.Exists(audioPath))
        {
            buttons.Children.Add(Ui.Button("▶ Anhören", (_, _) => Play(audioPath)));
            buttons.Children.Add(Ui.Button("■ Stopp", (_, _) => _player?.Stop()));
        }

        buttons.Children.Add(Ui.Button("Exportieren …", (_, _) => ExportList([r])));
        buttons.Children.Add(Ui.Button("Löschen", (_, _) =>
        {
            if (!Ui.Confirm(this, "Diese Aufnahme endgültig löschen (Text und Audio)?")) return;
            DeleteAudio(_library.Delete(r.Id));
            Reload();
        }, danger: true));
        ((StackPanel)card.Child).Children.Add(buttons);
        _detail.Children.Add(card);

        if (r.RawText != r.FinalText || r.CorrectedText is not null)
        {
            var raw = Ui.Card("Rohtext (unverändert von der Spracherkennung)", new TextBox { Text = r.RawText, IsReadOnly = true, TextWrapping = TextWrapping.Wrap });
            if (r.CorrectedText is { } corrected && corrected != r.FinalText)
            {
                ((StackPanel)raw.Child).Children.Add(Ui.Label("Automatisch korrigiert:", new Thickness(0, 10, 0, 4)));
                ((StackPanel)raw.Child).Children.Add(new TextBox { Text = corrected, IsReadOnly = true, TextWrapping = TextWrapping.Wrap });
            }

            ((StackPanel)raw.Child).Children.Add(Ui.Row(Ui.Button("Rohtext übernehmen", (_, _) => text.Text = r.RawText)));
            _detail.Children.Add(raw);
        }
    }

    private void Play(string path)
    {
        try
        {
            _player?.Stop();
            _player = new SoundPlayer(path);
            _player.Play();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            _services.Log.Warn("UI", "Audio konnte nicht abgespielt werden.", ex);
        }
    }

    private void ExportList(IReadOnlyList<RecordingDetail> items)
    {
        if (items.Count == 0) return;
        var dialog = new SaveFileDialog
        {
            Filter = "Textdatei (*.txt)|*.txt|Markdown (*.md)|*.md|JSON (*.json)|*.json",
            FileName = items.Count == 1 ? $"Diktat-{items[0].CreatedUtc.ToLocalTime():yyyy-MM-dd-HHmm}" : $"WhisperFlow-Aufnahmen-{DateTime.Now:yyyy-MM-dd}"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, Export.Recordings(items, Export.FromExtension(dialog.FileName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), $"Export fehlgeschlagen: {ex.Message}", "WhisperFlow");
        }
    }

    private void DeleteAll()
    {
        if (_library.Count() == 0 || !Ui.Confirm(this, "Wirklich ALLE Aufnahmen endgültig löschen (Texte und Audio)? Notizen bleiben erhalten.")) return;
        foreach (var f in _library.DeleteAll()) DeleteAudio(f);
        Reload();
    }

    private void DeleteAudio(string? file)
    {
        if (string.IsNullOrEmpty(file)) return;
        try
        {
            var path = Path.Combine(_services.Paths.AudioDirectory, Path.GetFileName(file));
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Log.Warn("UI", "Audiodatei konnte nicht gelöscht werden.", ex);
        }
    }
}
