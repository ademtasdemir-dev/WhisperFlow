# Prüfprotokoll

Alle Angaben stammen aus echten Läufen auf dem Entwicklungs-PC (Windows 11 Pro 10.0.26300, .NET SDK 10.0.405, Runtime WindowsDesktop 10.0.16). Nichts ist geschätzt oder vorweggenommen.

---

## Phase B – Grundgerüst (2026-12-20)

### Umfang

Geprüft wurden:
- Solution, Projekte und Build
- Einstellungen, Datenbank und Protokoll
- Theme-System Dark/Light/Wie Windows
- die vorläufige Shell „Systemstatus“
- der Smoke-Test-Modus
- AssetGen
- die Isolation der Build-Umgebung

Diktat, Hotkeys, Overlay und Modelle gehören nicht zu Phase B.

### Durchgang 1

| Schritt | Befehl | Ergebnis |
|---|---|---|
| Restore | `scripts\Build.ps1 -Task Restore` | 4 Projekte wiederhergestellt, Pakete in `.local\nuget\packages` |
| Build Debug | `-Task Build -Configuration Debug` | erst **1 Fehler** (siehe F1), nach Korrektur 0 Warnungen, 0 Fehler |
| Smoke Debug | `-Task Smoke -Configuration Debug` | BESTANDEN; beide PNGs angesehen, siehe „Sichtprüfung“ |
| Tests Debug | `-Task Test -Configuration Debug` | erst **Kompilierfehler** (F2), dann **86/88**, 2 Fehlschläge (F3, F4); nach Korrektur **89/89 bestanden** |
| AssetGen | Kit-Logo `whisperflow-mark.svg` → `.local\assetgen-check` | Exit 0; PNG 16/32/256 und ICO erzeugt; Windows (`System.Drawing.Icon`) lädt das ICO mit 32×32; 256er-PNG angesehen, korrekt gerendert |
| Build Release | `-Task Build -Configuration Release` | 0 Warnungen, 0 Fehler |
| Tests Release | `-Task Test -Configuration Release` | **89/89 bestanden** (0,66 s) |
| Smoke Release | `-Task Smoke -Configuration Release` | BESTANDEN (5/5 Prüfungen) |

**Zusatzprüfungen mit der echten Release-App** (eigener Datenordner unter `.local\`):

| Prüfung | Ergebnis |
|---|---|
| Normaler Start | Prozess läuft, Fenster „WhisperFlow“ offen; im Protokoll Start, Standard-Einstellungen angelegt, Migration auf Version 1 |
| Zweite Instanz, gleicher Datenordner | beendet sich nach 123 ms mit Exit 0; erste Instanz läuft weiter |
| Fenster schließen | Prozess endet mit Exit 0; im Protokoll „WhisperFlow beendet (Code 0)“ |
| Beschädigte `settings.json` (`{ kaputt`) | Smoke-Test Exit 0; Sicherung `settings.bad-20261220-164150-533.json` angelegt, Standardwerte verwendet |
| Datenbank mit Schema 99 | Start verweigert, Exit 2; Protokoll: „Die Datenbank hat Schema-Version 99, diese WhisperFlow-Version unterstützt höchstens 1 …“; Datenbank unverändert |

### Gefundene Fehler und Korrekturen

| Nr. | Fehler | Ursache | Korrektur | Nachprüfung |
|---|---|---|---|---|
| F1 | XAML-Fehler MC3000 in `ShellView.xaml` | eigenes Verschiebe-Skript hat das schließende `</UserControl>` beschädigt | Tag korrigiert | Build 0 Fehler |
| F2 | Testprojekt kompiliert nicht (`File`, `Path`, `Directory` unbekannt) | `UseWPF` entfernt die implizite `System.IO`-Einbindung | `<Using Include="System.IO" />` ergänzt | Build 0 Fehler |
| F3 | **Echter Programmfehler:** gespeicherte Overlay-Position wird nach dem Laden nicht gefunden, wenn der Monitorname anders geschrieben ist | Die JSON-Kopie (`SettingsStore.Current`) legte das Wörterbuch ohne Vergleich ohne Groß-/Kleinschreibung an | Der Setter von `OverlaySettings.Placements` erzwingt den Vergleich ohne Groß-/Kleinschreibung. Doppelte Schreibweisen führen nicht mehr zum Absturz, es gilt der letzte Eintrag | Test `SaveAndLoad_RoundTripsAllChanges` bestanden, neuer Regressionstest `PlacementKeysDifferingOnlyInCase_DoNotBreakLoading` bestanden |
| F4 | Theme-Test scheitert („Ressource themes/colors.dark.xaml nicht gefunden“) | Testaufbau: relativer `Source` ohne App-Kontext | Der Test lädt die Palette jetzt wie die App über die eingebettete Pack-URI. Das prüft zusätzlich die kompilierten Ressourcen | bestanden |

### Durchgang 2 (sauber neu)

Befehl: `scripts\Build.ps1 -Task All -Configuration Release`. Er löscht alle `bin`/`obj` und führt dann Restore, Build, Tests und Smoke-Test aus.

| Schritt | Ergebnis |
|---|---|
| Clean | fertig |
| Restore | 4 Projekte (aus lokalem Cache) |
| Build Release | 0 Warnungen, 0 Fehler (Warnungen gelten als Fehler) |
| Tests | **89/89 bestanden** |
| Smoke-Test | BESTANDEN: Einstellungsdatei, Datenbank-Schema v1 + Integrität, FTS5-Suche, Rendern Dark, Rendern Light |
| Gesamt-Exit | 0 |

### Isolation (Durchgang 2)

| Ort | Ergebnis |
|---|---|
| `%USERPROFILE%\.nuget\packages` | unverändert (zuletzt 2026-12-19 18:26:31, wie vor Phase B) |
| `%LocalAppData%\NuGet` | keine Änderung seit Beginn Phase B |
| `%AppData%\NuGet` | keine Änderung |
| `%USERPROFILE%\.dotnet` | keine Änderung |
| `%LocalAppData%\WhisperFlow` | **nicht angelegt** (alle App-Läufe mit `--data-dir` unter `.local\`) |
| `git remote -v` | leer, kein Remote |
| `git log` | noch kein Commit |
| `.local/` | von Git ignoriert (`.gitignore`, Zeile 17) |

**Offener Punkt, ehrlich benannt:** Im Benutzer-Temp-Ordner (`%LocalAppData%\Temp`) sind während der Sitzung 8 Dateien `<GUID>.tmp` neu entstanden. Sie sind von einem anderen, noch laufenden Prozess gesperrt. Die Build- und App-Prozesse waren zu dem Zeitpunkt alle beendet. Die Zeitpunkte passen nicht zu den Build-Läufen. Wahrscheinlich stammen sie von der Werkzeugumgebung dieser Sitzung und nicht von WhisperFlow. Belegen kann ich das ohne zusätzliche Software (z. B. `handle.exe`) nicht.

### Test-Inventar (89 Testfälle)

| Bereich | Inhalt |
|---|---|
| Einstellungen (17) | vereinbarte Standardwerte inklusive Hotkeys, Sprachkürzel AUS, kein vorgewähltes Modell; Anlegen; Round-Trip; Enums als Text; beschädigte Datei → Sicherung; Grenzwerte; unbekannte Enum-Werte; `null`-Abschnitte; doppelte Hotkeys; fehlende Aktionen; ungültige Overlay-Positionen; neueres Schema → Sicherung; Schema 0; unabhängige Kopien; Changed-Ereignis ohne Temp-Reste; Groß-/Kleinschreibung der Monitornamen |
| Datenbank (13) | alle Tabellen; WAL; Fremdschlüssel; idempotente Migration; neuere Datenbank abgelehnt; fehlerhafte Migration vollständig zurückgerollt mit Sicherung; erfolgreiches Upgrade; lückenlose Migrationsliste; FTS bei Einfügen/Ändern/Löschen; Notizen- und Bausteinsuche; Kaskaden; CHECK-Regeln; eindeutige Sprachkürzel |
| Protokoll und Pfade (13) | Level-Filter; Ausnahmen; Zeilenumbrüche; Rotation; 8 parallele Threads ohne Verlust; nach Dispose; Standardpfad; `--data-dir`-Varianten; Ordneranlage; atomares Schreiben ohne BOM |
| Themes (39) | identische Schlüssel Dark/Light; nur DynamicResource in Stilen; WCAG-AA-Kontrast ≥ 4,5:1 für 17 Farbpaare je Theme; Kontrastformel; Umschaltung inklusive „Wie Windows“; Ersetzen der Startpalette aus App.xaml |
| AssetGen (7) | PNG-Größen 16/48/256; ICO-Kopf und -Verzeichnis; ungültige Eingaben; fehlende Datei; nicht leeres Bild |

### Sichtprüfung

`shell-dark.png` und `shell-light.png` (1200×780) wurden angesehen. Beide zeigen dieselbe Struktur:
- Navigation mit WhisperFlow-Zeichen, die noch nicht fertigen Bereiche deaktiviert unter „Folgt in den nächsten Phasen“
- Kopfzeile „Systemstatus“ mit Umschalter Dunkel/Hell/Wie Windows
- die Karten „Anwendung“ und „Datenbank“ mit echten Werten
- die Schaltflächen „Datenordner öffnen“ und „Aktualisieren“

Light verwendet eine dunkle Waldgrün-Navigation mit hellen Inhaltsflächen. Die Akzentfarbe Giftgrün erscheint nur als Fläche mit dunkler Schrift.

### Bekannte Grenzen nach Phase B

- **Volltextsuche und ß:** Der SQLite-Tokenizer `unicode61` entfernt Akzente (ü → u, ö → o), wandelt aber „ß“ nicht in „ss“ um. Die Suche nach „grüße“ findet „Grüße“, die Suche nach „grüsse“ nicht. Das wird in Phase F bei der Suchfunktion behandelt, zum Beispiel durch Normalisierung der Suchbegriffe.
- **Die Shell ist vorläufig.** Die Bereiche Aufnahmen bis Einstellungen sind bewusst deaktiviert und entstehen in Phase F.
- **Nicht von mir prüfbar:** Darstellung auf echten Monitoren mit unterschiedlicher Skalierung (das Manifest ist PerMonitorV2, ein Nachweis folgt mit dem Overlay in Phase E) und das Verhalten von „Wie Windows“ beim Umschalten in den Windows-Einstellungen.

### Prüfschritte für dich (optional, etwa 2 Minuten)

1. In PowerShell im Ordner WhisperFlow: `pwsh scripts\Build.ps1 -Task Build -Configuration Release`
2. Starten: `src\WhisperFlow.App\bin\Release\net10.0-windows\win-x64\WhisperFlow.exe --data-dir=".local\manuell"`
3. Prüfen:
   - Das Fenster öffnet sich.
   - Der Umschalter „Hell“/„Dunkel“ wechselt die Farben sofort.
   - Nach Neustart bleibt die Wahl erhalten.
   - Mit „Wie Windows“ folgt die App dem Windows-Farbmodus (Einstellungen → Personalisierung → Farben).
   - „Datenordner öffnen“ öffnet den Explorer im Ordner `.local\manuell`.

## Phase C – Diktier-Kern (2026-12-20, Kurzprüfung)

- Build Debug und Release: 0 Warnungen, 0 Fehler. Tests: 172/172 bestanden. Smoke-Test bestanden (inkl. Hardware-Erkennung, Backend-Probe im Kindprozess: Vulkan ja, CPU ja).
- Eingabe-Selbsttest (`--selftest-input`, eigenes Fenster): Einfügen per Strg+V, Unicode-Tippen, Zwischenablage byte-gleich wiederhergestellt – bestanden.
- Downloads echt: tiny (Abbruch + Fortsetzen), large-v3-turbo; SHA-256 geprüft.
- End-to-End mit synthetischer Sprache (Pause mitten im Diktat, Verlauf, VRAM): bestanden, Details in `DIAGNOSE_SCHREIBWEISE.md`.
- Gefundener Fehler: `.gitignore`-Regel `models/` schloss unter Windows `src/WhisperFlow.Core/Models/` aus – behoben (`/models/`).
- Zwei volle Prüfdurchgänge auf Wunsch des Nutzers entfallen (Plan „Tempo vor Gründlichkeit“).
- Nicht getestet (nur durch dich): echtes Mikrofon, globale Hotkeys in anderen Programmen, Einfügen in Teams/Word/Browser, Spiele.

## Phase D – Korrektur (Kurzprüfung)

- Build grün, 196/196 Tests, Smoke bestanden.
- Regeln (Satzanfänge, Leerzeichen, Schlusspunkt, englisches „I“, türkisches „İ“), Wörterbuch (Ersetzungen in Reihenfolge, Fachbegriffe, Sprache, Import/Export), optionales LLM über lokalen OpenAI-kompatiblen Server (nur localhost) mit Prüfregel `ContentGuard` (verwirft Umstellen, Ersetzen, Übersetzen, Ergänzen).
- Nicht echt getestet: LLM mit einem echten lokalen Server (kein Server/Modell installiert; getestet mit lokalem Testserver).

## Phase E – Overlay (Kurzprüfung)

- Build grün, 201/201 Tests, Smoke bestanden: 200 Varianten (5 Designs × Dark/Light × 2 Skins × 2 Visualisierungen × 5 Zustände) offscreen gerendert und auf Inhalt geprüft; Größen Kapsel 184/230/299 px (Klein/Mittel/Groß).
- Basis: Overlay-Fenster und Wellenform der alten App (nie Fokus stehlen, klickdurchlässig, gespiegelte Wellenform), erweitert.
- Nicht getestet (nur am echten Bildschirm prüfbar): STRG+Ziehen, Knöpfe mit STRG, Position pro Monitor, DPI-Wechsel, Sichtbarkeit über Spielen.

## Phase F – Hauptoberfläche, Phase G – Branding (Kurzprüfung)

- Build grün (0 Warnungen), 207/207 Tests, Smoke bestanden: alle 9 Seiten (Übersicht, Aufnahmen, Notizen, Wörterbuch, Textbausteine, Statistik, KI-Modelle, Overlay-Studio, Einstellungen) mit Beispieldaten in Dark und Light gerendert; Markendateien erzeugt (SVG, PNG 16–1024, ICO mit 8 Größen).
- Echter App-Start mit eigenem Datenordner: Fenster, Tray, Hook, Hardware- und Backend-Erkennung ohne Fehler im Protokoll.
- Übernommen aus der alten App: Tray-Symbol (NotifyIcon, Statuspunkt, Menüfarben), CheckBox-Schalter, Slider, ScrollBar. Nicht übernommen: Update-Prüfung über GitHub.
- Nicht getestet (nur von Hand prüfbar): Klicks durch alle Seiten, Hotkey-Editor, Tray-Menü, Autostart, Audio-Wiedergabe, Export-Dialoge.

## Phase H – Release und Installer (Kurzprüfung)

- `Build.ps1 -Task All -Configuration Release`: Clean, Build 0 Warnungen/0 Fehler, 207/207 Tests, Smoke bestanden.
- Publish eigenständig (win-x64, inkl. .NET): 237 MB; Installer `WhisperFlow-Setup-1.0.0.exe`: 59 MB (Inno Setup 6, Grundlage: Installer-Skript der alten App).
- Installationstest nur im Testordner `.local\installtest` (still, pro Nutzer, ohne Verknüpfungen): Exit 0, 294 Dateien; Smoke-Test der installierten App bestanden (Vulkan im Kindprozess ok).
- Deinstallation still: Exit 0; danach kein Programmordner, kein Uninstall-Eintrag, kein Autostart-Wert, kein `%LocalAppData%\WhisperFlow`; Testordner gelöscht.
- Nicht getestet: Installer mit Oberfläche (Assistent, Rückfrage „Daten löschen“), Installation für alle Nutzer, Update über eine ältere Version.

## Nachtrag 1.0.0 – Mikrofon-Auswahl in den Einstellungen

- Fehler (gemeldet vom Nutzer): Die Mikrofon-Auswahl gab es nur auf der Seite „Übersicht“, nicht in den Einstellungen; einen Pegeltest gab es nicht. Vorher zeigte das Auswahlfeld zudem den Datensatz statt des Gerätenamens (in Phase F behoben).
- Behoben: `Views/MicrophonePicker.cs` in *Einstellungen → Diktat*: alle aktiven Eingabegeräte mit Namen, erster Eintrag „Windows-Standardmikrofon“ (Standard), „Pegel testen“ mit Pegelbalken (max. 20 s, nicht während eines Diktats), „Liste aktualisieren“; Hinweis, wenn das gespeicherte Gerät fehlt. Die Übersicht lädt die Liste beim Öffnen neu.
- Geprüft: Release-Build 0 Warnungen, 207/207 Tests, Smoke bestanden inkl. neuer Prüfung „Mikrofon-Auswahl“ (6 Einträge, Namen, Standard zuerst). Installer neu gebaut.
- Nicht getestet: Pegeltest mit echtem Mikrofon (würde Live-Audio öffnen – bitte selbst prüfen).

## Nachtrag 1.0.0 – Töne einstellbar, ungefragte Hinweise aus

- Umgesetzt: `SoundSettings` pro Ereignis (an/aus, Sanft/Doppelton/Glocke/Klick/eigene WAV), Lautstärke (Standard 30 %), Probehören; `SoundSettingsPanel` in Einstellungen → Allgemein. Töne leiser als vorher (Spitzenpegel ≤ 0,25 vor Lautstärkeregler, vorher 0,12 × 100 % ohne Regler).
- Ungefragt gefunden und standardmäßig AUS: Hinweisblase beim Schließen mit X, Windows-Benachrichtigung bei Diktatfehlern, Overlay-Fehler bei ausgeschaltetem Overlay, Abbruch-Ton. Meldungsfenster „Als Notiz gespeichert“ ersetzt durch Text im Knopf.
- Fehler beim Bau (behoben): fehlende `System.IO`-Einbindung; `AudioFileReader` nicht verfügbar → `WaveFileReader`; offene WAV-Datei wird jetzt geschlossen.
- Geprüft: Release-Build 0 Warnungen, 207/207 Tests, Smoke bestanden inkl. neuer Prüfung „Töne“ (20 Klänge, Standardwerte). Nicht getestet: hörbare Wiedergabe.

## Abnahme 1.0.0 (20.12.2026)

- Vollständig in `docs/ABNAHME_1.0.0.md`. Release-Build 0 Warnungen, 212/212 Tests, Smoke bestanden; `scripts\Test-Release.ps1` (Installation im Testordner mit eigener Test-AppId, 14 Schritte) bestanden; Audio-Selbsttest der installierten App 12/12 Bereiche bestanden.
- Behoben: Neustart direkt nach Absturz beendete sich still; eigene WAV-Datei nicht wechselbar; fehlende WAV-Datei ergab Stille; laufender Ton beim Beenden nicht gestoppt; Doppelton bei Pause/Fortsetzen gleich; alter Pegelwert beim neuen Pegeltest.
- Installer: SHA-256 `4668BD8A2D15AE903927832785DF928A8BC64C57C1F2CC4978C38152BE8E9A94`.
