# WhisperFlow – Aktueller Stand

> Wird laufend fortgeschrieben, damit eine neue Sitzung nahtlos weitermachen kann.
> Letzte Aktualisierung: 2026-12-20, Alle Phasen A–H abgeschlossen (Version 1.0.0), Nachtrag Mikrofon-Auswahl in den Einstellungen. Offen sind nur die Handtests des Nutzers.

## Arbeitsmodus (Nutzerentscheid 2026-12-20): „Tempo vor Gründlichkeit“

- Pro Phase nur: Build grün + Smoke-Test grün, Prüfprotokoll kurz.
- Nach jeder Phase mit grünem Build: Commit + Push auf `main`. Vorher `git remote -v` prüfen: ausschließlich `https://github.com/ademtasdemir-dev/WhisperFlow.git` (privat). Niemals Sohbet, kein GitHub-Release.
- Zum Schluss: Release-Build, Installer (Inno Setup 6 liegt unter `%LocalAppData%\Programs\Inno Setup 6\ISCC.exe`), Test nur in einem Testordner, danach deinstallieren und aufräumen, kurze README.
- Nichts außerhalb des Projektordners, nichts aus `%LocalAppData%\Sohbet`, keine Aufnahmen des Nutzers.
- Fragen nur bei echten Entscheidungen.

## Phasen

| Phase | Inhalt | Status |
|---|---|---|
| A | Anforderungen, Referenzanalyse, Technik, Bauplan | fertig |
| B | Grundgerüst (Core, App-Shell, Themes, Einstellungen, DB, Tests) | fertig |
| C | Diktier-Kern: Hardware, Modelle/Download, Whisper, Audio mit Pause, Hotkeys, Zwischenablage, Diktat-Ablauf, Diagnose | **fertig** (172 Tests, Smoke, Selbsttest Eingabe, e2e). Diagnose: `DIAGNOSE_SCHREIBWEISE.md` |
| D | Korrektur: `Core/Correction` (RuleCorrector, ContentGuard, DictionaryApplier, LlmCorrector, TextCorrector), `Data/DictionaryRepository` | **fertig** |
| E | Overlay: `Core/Overlay/OverlayLayout.cs` (Maße, Position, Pegelpuffer), `App/Overlay/` (OverlayWindow, OverlayVisual, OverlayPalette); in `App.xaml.cs` erzeugt | **fertig** |
| F | Hauptoberfläche: `App/Views/*Page*` (9 Seiten), `ShellView` (Navigation, untere Leiste), `TrayIcon.cs`, `Autostart.cs`; Daten: `Core/Data/Repositories.cs`, `Export.cs` | **fertig** |
| G | Branding: `App/Branding.cs` (eine Vektorquelle), `docs/branding/` (SVG, PNG, ICO), `App/Assets/app.ico`; neu erzeugen: `WhisperFlow.exe --export-brand=<Ordner>` | **fertig** |
| H | Release-Build, Installer (`installer/WhisperFlow.iss`, `Build.ps1 -Task Installer` → `.local\installer`), README | **fertig** |

## Wichtige Bausteine (Phase C)

- Core: `Hardware/*` (DXGI, NVML), `Models/*` (Katalog, Downloader, Store, Empfehlung), `Transcription/*` (WhisperEngine, ModelManager, BackendProbe), `Audio/*` (WASAPI, RecordingSession mit Pause), `Input/*` (HotkeyMatcher, KeyboardHook), `Output/*` (Win32Clipboard, KeyboardSender, TextInserter), `Dictation/*` (DictationController, DictationStore, DecodingPolicy), `Text/TranscriptCleaner`.
- App: `Runtime/DictationRuntime` verbindet alles; vorläufige Seite „Systemstatus“ (Einrichtung/Download, Modellstatus, Diktat). Modi: `--smoke-test`, `--selftest-input`, `--probe-backend=<lib>`, `--data-dir=`.
- Bench (`src/WhisperFlow.Bench`): Mess- und Diagnosewerkzeug, nicht Teil des Produkts.

## Bauen und Testen

```powershell
pwsh scripts\Build.ps1 -Task Build -Configuration Debug
pwsh scripts\Build.ps1 -Task Test  -Configuration Debug
pwsh scripts\Build.ps1 -Task Smoke -Configuration Debug   # Ergebnis: .local\smoke\Debug\smoke-result.txt
```

Lokale Modelle für Tests: `.local\models\ggml-tiny.bin`, `.local\models\ggml-large-v3-turbo.bin` (nicht im Repo).

## Offen / nächste Schritte

**Laufender Auftrag (Töne/Hinweise, 2026-12-20) – teilweise erledigt:**
- Erledigt: Einstellungen `General.Sounds` (`SoundSettings`, pro Ereignis Start/Pause/Stop/Error/Cancel, `SoundChoice` Soft/DoubleTone/Chime/Click/Custom, Lautstärke 0,3; Cancel standardmäßig aus) samt Normalizer. Ungefragte Meldungen jetzt per Einstellung, Standard AUS: Hinweisblase beim Schließen (`ShowTrayHintOnClose`), Windows-Benachrichtigung bei Fehlern (`ShowErrorNotifications`), Overlay-Fehler bei ausgeschaltetem Overlay (`Overlay.ShowErrorsWhenDisabled`); Schalter in Einstellungen → Allgemein.
- OFFEN: `Runtime/FeedbackSounds.cs` auf `SoundSettings` umbauen (Presets erzeugen, Lautstärke, eigene WAV über NAudio, Ereignis-Zuordnung: Recording aus Idle = Start, Pause/Fortsetzen = Pause, Processing = Stop, Failed/NotInserted = Error, Cancelled = Cancel), `DictationRuntime` Zeilen mit `Sounds.OnStatus/OnOutcome` anpassen; UI in Einstellungen → Allgemein (je Ereignis Schalter, Auswahl, WAV-Datei wählen, ▶ Probehören, Lautstärkeregler). Messagebox „Als Notiz gespeichert“ (RecordingsPage) durch Text in der Seite ersetzen. Danach Build+Smoke, Commit-Phase.ps1, Installer neu, SHA-256 in docs/RELEASE_1.0.0.md aktualisieren, dem Nutzer die gefundenen ungefragten Meldungen auflisten.


1. Handtests durch den Nutzer (siehe Abschlussbericht): Mikrofon, Hotkeys in Teams/Word/Browser, Overlay (STRG+Ziehen, Monitore), Spiele, Installer mit Oberfläche.
2. Danach Fehler aus den Handtests beheben.

## Nutzer-Zusatz (2026-12-20)

- Bewährten Code aus `_reference/Sohbet` als Kopie übernehmen statt neu schreiben (Original unverändert). NICHT übernehmen: `Clipboard.Clear` aus TextInjectorService, GitHub-Update-Prüfung.
- Entscheidung: Bereits gebaute und getestete Teile (Audio, Hotkeys, Modelle, Hardware, Zwischenablage) bleiben; Neues (Overlay, Tray, Installer, Tests) baut auf Kopien der alten App auf.

## Hinweise

- Immer über `scripts\Build.ps1` bauen (alle Caches in `.local\`). ACHTUNG: `-Task Smoke` baut nicht selbst – vorher `-Task Build`.
- App mit `--data-dir=` starten, wenn `%LocalAppData%\WhisperFlow` nicht angelegt werden soll.
- Die alte App belegt F9 – WhisperFlow warnt, wenn sie läuft.
- FTS-Suche faltet „ß“ nicht zu „ss“ (bekannte Grenze).
