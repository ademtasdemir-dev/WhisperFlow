using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using WhisperFlow.Core.Data;

namespace WhisperFlow.App.Views;

/// <summary>Notizen: per Schnellnotiz-Taste diktiert oder von Hand angelegt; Suche, Favoriten, Bearbeiten, Export.</summary>
public sealed class NotesPage : UserControl, IRefreshablePage
{
    private readonly NoteRepository _notes;
    private readonly TextBox _search = Ui.TextBox("", 220);
    private readonly ListBox _list = new() { MinHeight = 300 };
    private readonly StackPanel _detail = new();
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private long? _selectId;

    public NotesPage(AppServices services)
    {
        _notes = new NoteRepository(services.Database);
        Ui.Page("Notizen", "Mit der Schnellnotiz-Taste (Standard: Strg+Umschalt+N) diktierte Gedanken landen hier statt im aktiven Fenster.", out var body);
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
        toolbar.Children.Add(Ui.Button("+ Neue Notiz", (_, _) =>
        {
            _selectId = _notes.Add("Neue Notiz", "");
            _search.Text = "";
            Reload();
        }, primary: true));
        toolbar.Children.Add(Ui.Label("Suche "));
        toolbar.Children.Add(_search);
        var exportAll = Ui.Button("Alle exportieren …", (_, _) => ExportNotes(_notes.Search(null)));
        exportAll.Margin = new Thickness(18, 0, 0, 0);
        toolbar.Children.Add(exportAll);
        body.Children.Add(toolbar);
        body.Children.Add(Ui.MasterDetail(_list, _detail));
        Content = Ui.Scroll(body);
        Reload();
    }

    public void RefreshPage() => Reload();

    private void Reload()
    {
        var selected = _selectId ?? (_list.SelectedItem as ListBoxItem)?.Tag as long?;
        _selectId = null;
        _list.Items.Clear();
        foreach (var n in _notes.Search(_search.Text))
        {
            var p = new StackPanel();
            p.Children.Add(new TextBlock { Text = (n.Favorite ? "★ " : "") + (string.IsNullOrWhiteSpace(n.Title) ? "Ohne Titel" : n.Title), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            p.Children.Add(Ui.Label($"{Ui.Ago(n.UpdatedUtc)} · {Ui.Preview(n.Body, 80)}"));
            _list.Items.Add(new ListBoxItem { Content = p, Tag = n.Id });
        }

        var again = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (long)i.Tag == selected) ?? _list.Items.OfType<ListBoxItem>().FirstOrDefault();
        if (again is not null) _list.SelectedItem = again;
        else ShowDetail();
    }

    private void ShowDetail()
    {
        _detail.Children.Clear();
        if ((_list.SelectedItem as ListBoxItem)?.Tag is not long id || _notes.Get(id) is not { } n)
        {
            _detail.Children.Add(Ui.Card(Ui.Label("Noch keine Notizen. Legen Sie eine an oder diktieren Sie mit der Schnellnotiz-Taste.")));
            return;
        }

        var title = Ui.TextBox(n.Title, double.NaN);
        title.HorizontalAlignment = HorizontalAlignment.Stretch;
        var text = Ui.TextBox(n.Body, double.NaN, multiline: true, height: 300);
        text.HorizontalAlignment = HorizontalAlignment.Stretch;
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(Ui.Button("Speichern", (_, _) =>
        {
            _notes.Update(n.Id, title.Text, text.Text);
            Reload();
        }, primary: true));
        buttons.Children.Add(Ui.Button("Kopieren", (_, _) => Ui.CopyToClipboard(text.Text)));
        buttons.Children.Add(Ui.Button(n.Favorite ? "★ Favorit entfernen" : "☆ Als Favorit", (_, _) =>
        {
            _notes.SetFavorite(n.Id, !n.Favorite);
            Reload();
        }));
        buttons.Children.Add(Ui.Button("Exportieren …", (_, _) => ExportNotes([n with { Title = title.Text, Body = text.Text }])));
        buttons.Children.Add(Ui.Button("Löschen", (_, _) =>
        {
            if (!Ui.Confirm(this, "Diese Notiz endgültig löschen?")) return;
            _notes.Delete(n.Id);
            Reload();
        }, danger: true));
        _detail.Children.Add(Ui.Card(Ui.Label($"Erstellt {Ui.Ago(n.CreatedUtc)} · geändert {Ui.Ago(n.UpdatedUtc)}", new Thickness(0, 0, 0, 10)),
            Ui.Field("Titel", title), Ui.Label("Text", new Thickness(0, 6, 0, 4)), text, buttons));
    }

    private void ExportNotes(IReadOnlyList<Note> items)
    {
        if (items.Count == 0) return;
        var dialog = new SaveFileDialog { Filter = "Textdatei (*.txt)|*.txt|Markdown (*.md)|*.md|JSON (*.json)|*.json", FileName = items.Count == 1 ? items[0].Title : $"WhisperFlow-Notizen-{DateTime.Now:yyyy-MM-dd}" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, Export.Notes(items, Export.FromExtension(dialog.FileName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), $"Export fehlgeschlagen: {ex.Message}", "WhisperFlow");
        }
    }
}
