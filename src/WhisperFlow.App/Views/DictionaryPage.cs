using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WhisperFlow.Core.Correction;
using WhisperFlow.Core.Data;

namespace WhisperFlow.App.Views;

/// <summary>Wörterbuch: Ersetzungen (in Reihenfolge) und Fachbegriffe mit fester Schreibweise. Gilt in beiden Modi.</summary>
public sealed class DictionaryPage : UserControl, IRefreshablePage
{
    private static readonly (string? Value, string Text)[] LanguageOptions = [(null, "Alle Sprachen"), ("de", "Deutsch"), ("tr", "Türkisch"), ("en", "Englisch")];
    private readonly DictionaryRepository _repo;
    private readonly ListBox _list = new() { MinHeight = 260 };
    private readonly StackPanel _editor = new();
    private readonly TextBox _testInput = Ui.TextBox("", double.NaN);
    private readonly TextBlock _testOutput = Ui.Text("");
    private readonly AppServices _services;

    public DictionaryPage(AppServices services)
    {
        _services = services;
        _repo = new DictionaryRepository(services.Database);
        Ui.Page("Wörterbuch", "Ersetzungen und Fachbegriffe werden nach jeder Erkennung angewendet – im Schnell- und im Korrekturmodus. Der Rohtext bleibt erhalten.", out var body);

        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        toolbar.Children.Add(Ui.Button("+ Ersetzung", (_, _) => Edit(new DictionaryEntry(0, 0, DictionaryKind.Replacement, "", "", null, false, true, true)), primary: true));
        toolbar.Children.Add(Ui.Button("+ Fachbegriff", (_, _) => Edit(new DictionaryEntry(0, 0, DictionaryKind.Term, "", null, null, false, true, true))));
        toolbar.Children.Add(Ui.Button("Importieren …", (_, _) => Import()));
        toolbar.Children.Add(Ui.Button("Exportieren …", (_, _) => ExportJson()));
        body.Children.Add(toolbar);
        _list.SelectionChanged += (_, _) =>
        {
            if ((_list.SelectedItem as ListBoxItem)?.Tag is DictionaryEntry e) Edit(e);
        };
        body.Children.Add(Ui.MasterDetail(_list, _editor, 420));

        _testInput.HorizontalAlignment = HorizontalAlignment.Stretch;
        _testInput.TextChanged += (_, _) => RunTest();
        body.Children.Add(Ui.Card("Ausprobieren", Ui.Label("Text eingeben – so sähe er nach dem Wörterbuch aus:", new Thickness(0, 0, 0, 6)), _testInput,
            new Border { Margin = new Thickness(0, 8, 0, 0), Child = _testOutput }));
        Content = Ui.Scroll(body);
        Reload();
    }

    public void RefreshPage() => Reload();

    private void Reload(long? select = null)
    {
        _list.Items.Clear();
        var all = _repo.All();
        foreach (var e in all)
        {
            var text = e.Kind == DictionaryKind.Term ? $"Fachbegriff: {e.Pattern}" : $"{e.Pattern}  →  {e.Replacement}";
            var meta = new List<string>();
            if (e.Language is { } l) meta.Add(Ui.LanguageName(l));
            if (e.MatchCase) meta.Add("Groß/Klein beachten");
            if (!e.WholeWord) meta.Add("auch in Wörtern");
            if (!e.Enabled) meta.Add("aus");
            var p = new StackPanel { Opacity = e.Enabled ? 1 : 0.55 };
            p.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (meta.Count > 0) p.Children.Add(Ui.Label(string.Join(" · ", meta)));
            _list.Items.Add(new ListBoxItem { Content = p, Tag = e });
        }

        if (all.Count == 0)
        {
            _editor.Children.Clear();
            _editor.Children.Add(Ui.Card(Ui.Label("Noch keine Einträge. Beispiele: „mfg“ → „Mit freundlichen Grüßen“, oder der Fachbegriff „WhisperFlow“ mit genau dieser Schreibweise.")));
        }
        else if (select is { } id && _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((DictionaryEntry)i.Tag).Id == id) is { } item)
        {
            _list.SelectedItem = item;
        }

        RunTest();
    }

    private void Edit(DictionaryEntry e)
    {
        _editor.Children.Clear();
        var isNew = e.Id == 0;
        var pattern = Ui.TextBox(e.Pattern, 300);
        var replacement = Ui.TextBox(e.Replacement ?? "", 300);
        var lang = e.Language;
        var matchCase = e.MatchCase;
        var whole = e.WholeWord;
        var enabled = e.Enabled;
        var term = e.Kind == DictionaryKind.Term;
        var error = Ui.Label("").Fg("Brush.Danger");

        var card = Ui.Card(isNew ? (term ? "Neuer Fachbegriff" : "Neue Ersetzung") : (term ? "Fachbegriff bearbeiten" : "Ersetzung bearbeiten"),
            Ui.Field(term ? "Schreibweise" : "Gesprochen / erkannt", pattern, term ? "Jede Schreibweise dieses Begriffs wird genau so vereinheitlicht." : null));
        var panel = (StackPanel)card.Child;
        if (!term) panel.Children.Add(Ui.Field("Ersetzen durch", replacement));
        panel.Children.Add(Ui.Field("Sprache", Ui.Combo(LanguageOptions, lang, v => lang = v, 200)));
        if (!term) panel.Children.Add(Ui.Switch("Groß-/Kleinschreibung beachten", matchCase, v => matchCase = v));
        panel.Children.Add(Ui.Switch("Nur ganze Wörter", whole, v => whole = v));
        panel.Children.Add(Ui.Switch("Aktiv", enabled, v => enabled = v));
        panel.Children.Add(error);
        var buttons = Ui.Row(Ui.Button("Speichern", (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(pattern.Text))
            {
                error.Text = "Bitte einen Begriff eingeben.";
                return;
            }

            var entry = new DictionaryEntry(e.Id, e.Position, e.Kind, pattern.Text.Trim(), term ? null : replacement.Text, lang, matchCase, whole, enabled);
            var id = e.Id;
            if (isNew) id = _repo.Add(entry);
            else _repo.Update(entry);
            Reload(id);
        }, primary: true));
        if (!isNew)
        {
            buttons.Children.Add(Ui.Button("↑", (_, _) =>
            {
                _repo.Move(e.Id, -1);
                Reload(e.Id);
            }));
            buttons.Children.Add(Ui.Button("↓", (_, _) =>
            {
                _repo.Move(e.Id, +1);
                Reload(e.Id);
            }));
            buttons.Children.Add(Ui.Button("Löschen", (_, _) =>
            {
                _repo.Delete(e.Id);
                Reload();
            }, danger: true));
        }

        panel.Children.Add(buttons);
        if (!term) panel.Children.Add(Ui.Label("Ersetzungen werden von oben nach unten angewendet (Reihenfolge mit ↑ ↓).", new Thickness(0, 10, 0, 0)));
        _editor.Children.Add(card);
        pattern.Focus();
    }

    private void RunTest()
    {
        var lang = _services.Settings.Current.Dictation.Language;
        _testOutput.Text = string.IsNullOrEmpty(_testInput.Text) ? "" : DictionaryApplier.Apply(_testInput.Text, _repo.All(), lang == "auto" ? "de" : lang);
    }

    private void Import()
    {
        var dialog = new OpenFileDialog { Filter = "WhisperFlow-Wörterbuch (*.json)|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var n = _repo.ImportJson(File.ReadAllText(dialog.FileName));
            MessageBox.Show(Window.GetWindow(this), $"{n} Einträge importiert.", "WhisperFlow");
            Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            MessageBox.Show(Window.GetWindow(this), $"Import nicht möglich: {ex.Message}", "WhisperFlow");
        }
    }

    private void ExportJson()
    {
        var dialog = new SaveFileDialog { Filter = "WhisperFlow-Wörterbuch (*.json)|*.json", FileName = "WhisperFlow-Woerterbuch" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, _repo.ExportJson());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), $"Export fehlgeschlagen: {ex.Message}", "WhisperFlow");
        }
    }
}
