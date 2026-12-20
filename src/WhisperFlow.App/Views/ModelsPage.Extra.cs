using WhisperFlow.Core.Logging;
using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using WhisperFlow.Core.Correction;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App.Views;

public partial class ModelsPage
{
    private void SyncUnloadSettings()
    {
        _syncing = true;
        var s = _services.Settings.Current;
        UnloadNever.IsChecked = s.Models.UnloadPolicy == ModelUnloadPolicy.Never;
        UnloadIdle.IsChecked = s.Models.UnloadPolicy == ModelUnloadPolicy.AfterIdle;
        UnloadEach.IsChecked = s.Models.UnloadPolicy == ModelUnloadPolicy.AfterEachTranscription;
        UnloadMinutesBox.Text = s.Models.UnloadAfterMinutes.ToString(German);
        var idle = s.Models.UnloadPolicy == ModelUnloadPolicy.AfterIdle;
        UnloadMinutesBox.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        UnloadMinutesLabel.Visibility = UnloadMinutesBox.Visibility;
        _syncing = false;
    }

    private void BuildExtraSections()
    {
        _installedPanel = new StackPanel();
        Body.Children.Add(Ui.Card("Installierte Modelle", _installedPanel,
            Ui.Row(Ui.Button("Modellordner öffnen", (_, _) => OpenFolder(Runtime?.Store.Directory ?? _services.Paths.ModelsDirectory)))));
        RefreshInstalled();

        var s = _services.Settings.Current.Correction;
        var endpoint = Ui.TextBox(s.LlmEndpoint, 420);
        endpoint.LostFocus += (_, _) => _services.Settings.Update(x => x.Correction.LlmEndpoint = endpoint.Text.Trim());
        var model = Ui.TextBox(s.LlmModelId, 260);
        model.LostFocus += (_, _) => _services.Settings.Update(x => x.Correction.LlmModelId = model.Text.Trim());
        var result = Ui.Label("");
        Body.Children.Add(Ui.Card("Korrektur mit lokalem Sprachmodell (optional)",
            Ui.Label("Im Korrekturmodus korrigieren zuerst feste Regeln Groß-/Kleinschreibung und Zeichensetzung. Optional kann zusätzlich ein lokales Sprachmodell Grammatik korrigieren. " +
                     "Dafür muss ein OpenAI-kompatibler Server auf diesem PC laufen (z. B. Ollama oder llama.cpp). WhisperFlow lädt dafür nichts herunter und akzeptiert nur Adressen auf diesem PC. " +
                     "Jedes Ergebnis wird geprüft: Ändert das Modell Wörter, Reihenfolge oder Sprache, wird es verworfen und der Regel-Text verwendet.", new Thickness(0, 0, 0, 10)),
            Ui.Switch("Lokales Sprachmodell für die Korrektur verwenden", s.LlmEnabled, v => _services.Settings.Update(x => x.Correction.LlmEnabled = v)),
            Ui.Field("Server-Adresse", endpoint, "Standard für Ollama: http://127.0.0.1:11434/v1/chat/completions"),
            Ui.Field("Modellname", model, "z. B. llama3.1:8b oder qwen2.5:7b (wie im Server angegeben)"),
            Ui.Field("Zeitlimit (Sekunden)", Ui.Number(s.LlmTimeoutSeconds, v => _services.Settings.Update(x => x.Correction.LlmTimeoutSeconds = Math.Clamp(v, 2, 60)))),
            Ui.Row(Ui.Button("Verbindung testen", async (_, _) =>
            {
                _services.Settings.Update(x =>
                {
                    x.Correction.LlmEndpoint = endpoint.Text.Trim();
                    x.Correction.LlmModelId = model.Text.Trim();
                });
                result.Text = "Teste …";
                using var http = new HttpClient();
                var llm = new LlmCorrector(http);
                const string sample = "das ist ein kurzer test ob die korrektur funktioniert";
                var answer = await llm.CorrectAsync(sample, "de", endpoint.Text.Trim(), model.Text.Trim(), TimeSpan.FromSeconds(20), CancellationToken.None);
                if (answer is null)
                {
                    result.Text = LlmCorrector.IsLocalEndpoint(endpoint.Text.Trim()) ? "Keine Antwort. Läuft der Server, und stimmt der Modellname?" : "Die Adresse ist nicht lokal und wird nicht verwendet.";
                    return;
                }

                var verdict = ContentGuard.Check(sample, answer);
                result.Text = $"Antwort: „{answer}“ – Prüfregel: {(verdict.Accepted ? "übernommen" : "verworfen")} ({verdict.Reason}).";
            })),
            result));
    }

    private void RefreshInstalled()
    {
        if (_installedPanel is null) return;
        _installedPanel.Children.Clear();
        if (Runtime is not { } rt)
        {
            _installedPanel.Children.Add(Ui.Label("Im Prüfmodus nicht verfügbar."));
            return;
        }

        var installed = rt.Store.GetAll().Where(m => m.State != ModelInstallState.NotInstalled).ToList();
        if (installed.Count == 0)
        {
            _installedPanel.Children.Add(Ui.Label("Noch kein Modell installiert."));
            return;
        }

        foreach (var m in installed)
        {
            var selected = m.Entry.Id == _services.Settings.Current.Models.SelectedModelId;
            var text = $"{m.Entry.DisplayName} · {(m.State == ModelInstallState.Installed ? SystemStatus.FormatBytes(m.Entry.SizeBytes) : $"unvollständig ({SystemStatus.FormatBytes(m.PartialBytes)})")}{(selected ? " · in Verwendung" : "")}";
            var entry = m.Entry;
            var delete = Ui.Button("Löschen", (_, _) =>
            {
                if (!Ui.Confirm(this, $"{entry.DisplayName} von diesem PC löschen? Sie können es später erneut herunterladen.")) return;
                if (entry.Id == _services.Settings.Current.Models.SelectedModelId) _ = rt.Models.UnloadAsync("Modell gelöscht");
                try
                {
                    rt.Store.Delete(entry);
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(Window.GetWindow(this), $"Löschen nicht möglich: {ex.Message}", "WhisperFlow");
                }

                RefreshInstalled();
                RefreshSetup();
                RefreshModel();
            }, danger: true);
            delete.IsEnabled = !(selected && rt.Models.Status.State is Core.Transcription.ModelState.Loading);
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            DockPanel.SetDock(delete, Dock.Right);
            row.Children.Add(delete);
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            _installedPanel.Children.Add(row);
        }
    }

    private void OpenFolder(string path)
    {
        try
        {
            System.IO.Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _services.Log.Warn("UI", "Ordner konnte nicht geöffnet werden.", ex);
        }
    }
}
