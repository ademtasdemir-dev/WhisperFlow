using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using WhisperFlow.Core.Data;

namespace WhisperFlow.App.Views;

/// <summary>Textbausteine mit Kategorien. Optional per gesprochenem Kürzel auslösbar (Standard aus).</summary>
public sealed class SnippetsPage : UserControl, IRefreshablePage
{
    private readonly AppServices _services;
    private readonly SnippetRepository _repo;
    private readonly ComboBox _categoryFilter = new() { Width = 220 };
    private readonly TextBox _search = Ui.TextBox("", 200);
    private readonly ListBox _list = new() { MinHeight = 300 };
    private readonly StackPanel _editor = new();
    private List<SnippetCategory> _categories = [];

    public SnippetsPage(AppServices services)
    {
        _services = services;
        _repo = new SnippetRepository(services.Database);
        Ui.Page("Textbausteine", "Wiederkehrende Texte sammeln, nach Kategorien ordnen und mit einem Klick kopieren.", out var body);

        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        toolbar.Children.Add(Ui.Button("+ Neuer Baustein", (_, _) => Edit(null), primary: true));
        toolbar.Children.Add(Ui.Label("Kategorie "));
        toolbar.Children.Add(_categoryFilter);
        var searchLabel = Ui.Label("Suche ");
        searchLabel.Margin = new Thickness(16, 0, 0, 0);
        toolbar.Children.Add(searchLabel);
        toolbar.Children.Add(_search);
        body.Children.Add(toolbar);
        _categoryFilter.SelectionChanged += (_, _) => Reload();
        _search.TextChanged += (_, _) => Reload();
        _list.SelectionChanged += (_, _) =>
        {
            if ((_list.SelectedItem as ListBoxItem)?.Tag is Snippet s) Edit(s);
        };
        body.Children.Add(Ui.MasterDetail(_list, _editor, 380));

        body.Children.Add(Ui.Card("Kategorien", BuildCategoryEditor()));
        body.Children.Add(Ui.Card("Sprachkürzel",
            Ui.Label("Ist diese Option an und sagen Sie genau das Kürzel eines Bausteins (z. B. „Signatur Firma“), fügt WhisperFlow statt des gesprochenen Textes den Baustein ein.", new Thickness(0, 0, 0, 8)),
            Ui.Switch("Textbausteine per Sprachkürzel einfügen", services.Settings.Current.Snippets.VoiceTriggerEnabled, v => services.Settings.Update(s => s.Snippets.VoiceTriggerEnabled = v))));
        Content = Ui.Scroll(body);
        LoadCategories();
        Reload();
    }

    public void RefreshPage()
    {
        LoadCategories();
        Reload();
    }

    private StackPanel _categoryList = new();

    private UIElement BuildCategoryEditor()
    {
        var name = Ui.TextBox("", 220);
        var panel = new StackPanel();
        _categoryList = new StackPanel();
        panel.Children.Add(_categoryList);
        panel.Children.Add(Ui.Row(name, new Border { Width = 10 }, Ui.Button("Kategorie hinzufügen", (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) return;
            try
            {
                _repo.AddCategory(name.Text);
                name.Text = "";
            }
            catch (SqliteException)
            {
                MessageBox.Show(Window.GetWindow(this), "Diese Kategorie gibt es schon.", "WhisperFlow");
            }

            LoadCategories();
        })));
        return panel;
    }

    private void LoadCategories()
    {
        _categories = _repo.Categories().ToList();
        var keep = _categoryFilter.SelectedIndex;
        _categoryFilter.ItemsSource = new[] { "Alle", "Ohne Kategorie" }.Concat(_categories.Select(c => c.Name)).ToList();
        _categoryFilter.SelectedIndex = keep >= 0 && keep < _categories.Count + 2 ? keep : 0;
        _categoryList.Children.Clear();
        foreach (var c in _categories)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var cat = c;
            var del = Ui.Button("Entfernen", (_, _) =>
            {
                if (!Ui.Confirm(this, $"Kategorie „{cat.Name}“ entfernen? Die Bausteine bleiben erhalten (ohne Kategorie).")) return;
                _repo.DeleteCategory(cat.Id);
                LoadCategories();
                Reload();
            }, danger: true);
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);
            row.Children.Add(new TextBlock { Text = c.Name, VerticalAlignment = VerticalAlignment.Center });
            _categoryList.Children.Add(row);
        }

        if (_categories.Count == 0) _categoryList.Children.Add(Ui.Label("Noch keine Kategorien (z. B. „E-Mail“, „Unterricht“, „Teams“).", new Thickness(0, 0, 0, 6)));
    }

    private long? FilterCategory => _categoryFilter.SelectedIndex switch
    {
        <= 0 => null,
        1 => -1,
        var i => _categories[i - 2].Id
    };

    private void Reload(long? select = null)
    {
        _list.Items.Clear();
        foreach (var s in _repo.Search(_search.Text, FilterCategory))
        {
            var p = new StackPanel();
            p.Children.Add(new TextBlock { Text = s.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var cat = _categories.FirstOrDefault(c => c.Id == s.CategoryId)?.Name;
            var meta = new List<string>();
            if (cat is not null) meta.Add(cat);
            if (s.VoiceTrigger is { } t) meta.Add($"Kürzel „{t}“");
            if (s.UseCount > 0) meta.Add($"{s.UseCount}× verwendet");
            meta.Add(Ui.Preview(s.Body, 60));
            p.Children.Add(Ui.Label(string.Join(" · ", meta)));
            var item = new ListBoxItem { Content = p, Tag = s };
            _list.Items.Add(item);
            if (s.Id == select) _list.SelectedItem = item;
        }

        if (_list.Items.Count == 0 && select is null)
        {
            _editor.Children.Clear();
            _editor.Children.Add(Ui.Card(Ui.Label("Noch keine Textbausteine. Legen Sie z. B. Ihre E-Mail-Signatur oder häufige Antworten an.")));
        }
    }

    private void Edit(Snippet? s)
    {
        _editor.Children.Clear();
        var title = Ui.TextBox(s?.Title ?? "", 320);
        var text = Ui.TextBox(s?.Body ?? "", double.NaN, multiline: true, height: 200);
        text.HorizontalAlignment = HorizontalAlignment.Stretch;
        var trigger = Ui.TextBox(s?.VoiceTrigger ?? "", 240);
        var catOptions = new List<(long? Value, string Text)> { (null, "Ohne Kategorie") };
        catOptions.AddRange(_categories.Select(c => ((long?)c.Id, c.Name)));
        var category = s?.CategoryId;
        var error = Ui.Label("").Fg("Brush.Danger");
        var buttons = Ui.Row(Ui.Button("Speichern", (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(title.Text) || string.IsNullOrEmpty(text.Text))
            {
                error.Text = "Titel und Text sind nötig.";
                return;
            }

            try
            {
                var id = s?.Id ?? 0;
                if (s is null) id = _repo.Add(category, title.Text, text.Text, trigger.Text);
                else _repo.Update(s.Id, category, title.Text, text.Text, trigger.Text);
                Reload(id);
            }
            catch (SqliteException)
            {
                error.Text = "Dieses Sprachkürzel wird schon von einem anderen Baustein verwendet.";
            }
        }, primary: true));
        if (s is not null)
        {
            buttons.Children.Add(Ui.Button("Kopieren", (_, _) =>
            {
                Ui.CopyToClipboard(text.Text);
                _repo.MarkUsed(s.Id);
            }));
            buttons.Children.Add(Ui.Button("Löschen", (_, _) =>
            {
                if (!Ui.Confirm(this, "Diesen Textbaustein löschen?")) return;
                _repo.Delete(s.Id);
                Reload();
                _editor.Children.Clear();
            }, danger: true));
        }

        _editor.Children.Add(Ui.Card(s is null ? "Neuer Textbaustein" : "Textbaustein bearbeiten",
            Ui.Field("Titel", title),
            Ui.Field("Kategorie", Ui.Combo(catOptions, category, v => category = v, 240)),
            Ui.Field("Sprachkürzel (optional)", trigger, _services.Settings.Current.Snippets.VoiceTriggerEnabled ? null : "Wirkt erst, wenn „per Sprachkürzel einfügen“ unten eingeschaltet ist."),
            Ui.Label("Text", new Thickness(0, 6, 0, 4)), text, error, buttons));
    }
}
