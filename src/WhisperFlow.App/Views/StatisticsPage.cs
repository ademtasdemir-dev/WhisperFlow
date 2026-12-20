using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using WhisperFlow.Core.Data;

namespace WhisperFlow.App.Views;

/// <summary>Statistik aus echten Diktaten (lokale Datenbank).</summary>
public sealed class StatisticsPage : UserControl, IRefreshablePage
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private readonly AppServices _services;
    private readonly StackPanel _host = new();

    public StatisticsPage(AppServices services)
    {
        _services = services;
        Ui.Page("Statistik", "Berechnet aus Ihren gespeicherten Diktaten. Alles bleibt auf diesem PC.", out var body);
        body.Children.Add(_host);
        Content = Ui.Scroll(body);
        RefreshPage();
    }

    public void RefreshPage()
    {
        _host.Children.Clear();
        var st = new StatisticsRepository(_services.Database).Load(14);
        var wpm = _services.Settings.Current.Statistics.TypingWordsPerMinute;
        var saved = st.TimeSaved(wpm);
        _host.Children.Add(Ui.Tiles(
            Ui.Tile(st.Recordings.ToString("N0", German), "Diktate"),
            Ui.Tile(st.Words.ToString("N0", German), "Wörter"),
            Ui.Tile(FormatDuration(TimeSpan.FromMilliseconds(st.AudioMs)), "gesprochen"),
            Ui.Tile(FormatDuration(saved), $"gespart (bei {wpm} Wörtern/min Tippen)"),
            Ui.Tile(st.SpeakingWpm.ToString("0", German), "Wörter pro Minute gesprochen"),
            Ui.Tile($"{st.AvgTranscriptionMs:0} ms", "Erkennung im Schnitt")));

        var chart = new Ui.BarChart(st.Days.Select(d => (d.Day.ToString("dd.MM", German), (double)d.Words)).ToList());
        _host.Children.Add(Ui.Card("Wörter pro Tag (letzte 14 Tage)", chart));

        var lang = string.Join("   ", st.Languages.OrderByDescending(k => k.Value).Select(k => $"{Ui.LanguageName(k.Key)}: {k.Value}"));
        var modes = string.Join("   ", st.Modes.OrderByDescending(k => k.Value).Select(k => $"{(k.Key == "correction" ? "Korrektur" : "Schnell")}: {k.Value}"));
        _host.Children.Add(Ui.Card("Verteilung",
            Ui.Field("Sprachen", Ui.Text(lang.Length > 0 ? lang : "–")),
            Ui.Field("Modus", Ui.Text(modes.Length > 0 ? modes : "–")),
            Ui.Field("Notizen", Ui.Text(st.Notes.ToString(German))),
            Ui.Field("Textbausteine", Ui.Text(st.Snippets.ToString(German))),
            Ui.Field("Wörterbuch-Einträge", Ui.Text(st.DictionaryEntries.ToString(German)))));

        _host.Children.Add(Ui.Card("Annahme für die Zeitersparnis",
            Ui.Field("Ihre Tippgeschwindigkeit", Ui.Number(wpm, v =>
            {
                _services.Settings.Update(s => s.Statistics.TypingWordsPerMinute = Math.Clamp(v, 10, 200));
                RefreshPage();
            }), "Wörter pro Minute. Gespart = Tippzeit für die diktierten Wörter minus Sprechzeit.")));
    }

    private static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min" : $"{t.Seconds} s";
}
