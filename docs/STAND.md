# WhisperFlow – Aktueller Stand

> Wird laufend fortgeschrieben, damit eine neue Sitzung nahtlos weitermachen kann.
> Letzte Aktualisierung: 2026-12-20, Phase F und G abgeschlossen, Phase H (Release, Installer, README) beginnt.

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
| H | Release-Build, Installer, README | offen |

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

1. Phase H: Release-Build, Inno-Setup-Installer (Basis: installer/Sohbet.iss aus _reference kopieren, angepasst), Test nur in Testordner, Deinstallation, README.
2. Danach E, F, G, H wie oben.

## Nutzer-Zusatz (2026-12-20)

- Bewährten Code aus `_reference/Sohbet` als Kopie übernehmen statt neu schreiben (Original unverändert). NICHT übernehmen: `Clipboard.Clear` aus TextInjectorService, GitHub-Update-Prüfung.
- Entscheidung: Bereits gebaute und getestete Teile (Audio, Hotkeys, Modelle, Hardware, Zwischenablage) bleiben; Neues (Overlay, Tray, Installer, Tests) baut auf Kopien der alten App auf.

## Hinweise

- Immer über `scripts\Build.ps1` bauen (alle Caches in `.local\`). ACHTUNG: `-Task Smoke` baut nicht selbst – vorher `-Task Build`.
- App mit `--data-dir=` starten, wenn `%LocalAppData%\WhisperFlow` nicht angelegt werden soll.
- Die alte App belegt F9 – WhisperFlow warnt, wenn sie läuft.
- FTS-Suche faltet „ß“ nicht zu „ss“ (bekannte Grenze).
