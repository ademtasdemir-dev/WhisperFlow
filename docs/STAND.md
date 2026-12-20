# WhisperFlow – Aktueller Stand

> Wird laufend fortgeschrieben, damit eine neue Sitzung nahtlos weitermachen kann.
> Letzte Aktualisierung: 2026-12-20, Phase B abgeschlossen, wartet auf Go für Phase C.

## Phasen

| Phase | Inhalt | Status |
|---|---|---|
| A | Anforderungen, Referenzanalyse, Technik, Bauplan (`docs/`) | fertig, vom Nutzer freigegeben |
| B | Grundgerüst: Solution, Core, App-Shell, Themes, Einstellungen, Datenbank, Protokoll, AssetGen, Tests | **fertig**, 2 Prüfdurchgänge bestanden (89/89 Tests, Smoke-Test, Isolation), siehe `PRUEFPROTOKOLL.md` |
| C–H | siehe `BAUPLAN.md` | offen |

## Was in Phase B entstanden ist

- Build-Umgebung isoliert: `NuGet.Config` (Cache in `.local\nuget\packages`), `scripts\Build.ps1` setzt alle dotnet/NuGet/Temp-Pfade auf `.local\`. `.local/` steht in `.gitignore`.
- `WhisperFlow.slnx`, `Directory.Build.props` (Nullable, Warnungen = Fehler, x64, Version 0.1.0), `Directory.Packages.props` (zentrale Versionen).
- `src/WhisperFlow.Core`: `AppPaths` (`--data-dir=`), `AtomicFile`, `FileLogger` (Rotation, threadsicher, keine Diktatinhalte), Einstellungen (`AppSettings`, `SettingsStore`, `SettingsNormalizer`, `SettingsMigrator`, tolerante Enum-Konvertierung), Datenbank (`AppDatabase`, `Migrations` v1 mit FTS5, `DatabaseInfo`).
- `src/WhisperFlow.App` (exe `WhisperFlow.exe`): Start mit Einzelinstanz je Datenordner, globale Fehlerprotokollierung, Fehlerdialog, PerMonitorV2-Manifest, Theme-System Dark/Light/Wie Windows (`ThemeManager`, `Colors.Dark.xaml`, `Colors.Light.xaml`, `Controls.xaml`), **vorläufige** Shell mit Seite „Systemstatus“, `--smoke-test`.
- `src/WhisperFlow.AssetGen`: SVG → PNG → ICO (PNG-Einträge).
- `tests/WhisperFlow.Tests`: Einstellungen, Datenbank, Protokoll, Pfade, Themes (Schlüsselgleichheit, WCAG-Kontrast, Umschaltung), AssetGen.

## Bauen und Testen

```powershell
pwsh scripts\Build.ps1 -Task All -Configuration Release   # Clean, Restore, Build, Tests, Smoke-Test
pwsh scripts\Build.ps1 -Task Smoke -Configuration Debug   # nur Smoke-Test
```

Smoke-Test-Ergebnis: `.local\smoke\<Konfiguration>\smoke-result.txt` und `…\smoke\shell-dark.png`, `shell-light.png`.

## Offen / nächste Schritte

1. **Warten auf Go für Phase C** (Hardware-Erkennung, Modell-Download, Audio mit Pause, Whisper, Hotkeys, Zwischenablage, Diagnose Groß-/Kleinschreibung).
2. Erster lokaler Commit `1cbe3fb` (Phase A + B, 59 Dateien) am 2026-12-20 mit Freigabe erstellt. Kein Remote, kein Push.
3. Bekannte Grenze für Phase F: FTS-Suche faltet „ß“ nicht zu „ss“ (Details im Prüfprotokoll).
4. Klärungspunkt: Im Benutzer-Temp entstanden 8 gesperrte `<GUID>.tmp` von einem fremden Prozess, vermutlich der Werkzeugumgebung. Siehe Prüfprotokoll.
5. Kein Commit, kein Remote, kein Push ohne Freigabe.

## Hinweise für die nächste Sitzung

- Immer über `scripts\Build.ps1` bauen, damit nichts außerhalb des Projektordners geschrieben wird.
- Die App mit `--data-dir=` starten, wenn `%LocalAppData%\WhisperFlow` nicht angelegt werden soll.
- Die alte App (Sohbet.exe) läuft auf diesem PC und belegt F9 – relevant ab Phase C (Hotkeys).
