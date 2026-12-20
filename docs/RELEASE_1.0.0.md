# WhisperFlow 1.0.0 – Release-Notizen

> Arbeitstitel „WhisperFlow“, Markenprüfung offen. Nicht veröffentlicht; die Setup-Datei liegt nur lokal und ist nicht im Repository.

## Datei

| | |
|---|---|
| Datei | `WhisperFlow-Setup-1.0.0.exe` (lokal unter `.local\installer\`, nicht im Repository) |
| Größe | 62.019.475 Bytes (≈ 59 MB) |
| SHA-256 | `4668BD8A2D15AE903927832785DF928A8BC64C57C1F2CC4978C38152BE8E9A94` |
| Quellstand | Commit `ad85cde` (Programmversion `1.0.0+ad85cde…`), nach der Abnahme vom 20.12.2026 – ersetzt alle früheren Setup-Dateien (76FE12A0…, 350C3CB0…, 382FBDC0…) |
| Abnahme | `docs/ABNAHME_1.0.0.md` – bestanden |

Prüfen: `Get-FileHash WhisperFlow-Setup-1.0.0.exe -Algorithm SHA256`

## Was Version 1.0.0 kann

- Lokale Diktierung mit Whisper (Large V3, Large V3 Turbo, kleinere Modelle) in Deutsch, Türkisch, Englisch oder automatisch; GPU über Vulkan, CPU-Fallback; Hardware wird erkannt, Modell empfohlen, Download mit SHA-256-Prüfung und Fortsetzen, `.bin`-Import.
- Globale Tasten (änderbar): F9 Start/Stopp oder Push-to-Talk, Umschalt+F9 echte Pause (Audio bleibt erhalten), Esc Abbruch (nur während eines Diktats), Strg+F9 Diktat mit Korrektur, Strg+Umschalt+N Schnellnotiz.
- Modi Schnell und Korrektur (Regeln für Groß-/Kleinschreibung und Zeichensetzung, optional lokales Sprachmodell mit Prüfregel gegen Inhaltsänderungen). Rohtext bleibt immer gespeichert. Wörterbuch in beiden Modi.
- Mikrofon-Auswahl in *Einstellungen → Diktat* (alle Eingabegeräte, Standard = Windows-Standardmikrofon) mit Pegeltest.
- Töne einstellbar (Einstellungen → Allgemein): pro Ereignis Start, Pause/Fortsetzen, Ende, Fehler, Abbruch an/aus, Auswahl Sanft/Doppelton/Glocke/Klick oder eigene WAV-Datei, Probehören, Lautstärke (Standard 30 %, Abbruch-Ton aus).
- Keine ungefragten Hinweise: Hinweis beim Schließen, Windows-Benachrichtigung bei Fehlern und Overlay-Fehler bei ausgeschaltetem Overlay sind Einstellungen, standardmäßig aus.
- Modellverwaltung: entladen nie / nach Leerlauf / nach jedem Diktat, manuell laden/entladen, Grafikspeicher-Anzeige.
- Einfügen über die Zwischenablage mit Wiederherstellung des vorherigen Inhalts (nie stilles Leeren) oder direktes Tippen.
- Overlay: 5 Designs, Hell/Dunkel, Skins WhisperFlow-Grün und Klassik Blau-Orange, Wellenform oder sprechender Kopf, 3 Größen, Deckkraft, Logo ausblendbar, Strg+Ziehen, Position pro Monitor.
- Oberfläche: Übersicht, Aufnahmen, Notizen, Wörterbuch, Textbausteine (Kategorien, optional Sprachkürzel), Statistik, KI-Modelle, Overlay-Studio, Einstellungen; untere Leiste; Tray-Menü; Autostart; Dark/Light.
- Installer pro Nutzer ohne Adminrechte, .NET enthalten; Deinstallation fragt, ob Daten gelöscht werden sollen.

## Automatisch geprüft (Einzelheiten: `docs/ABNAHME_1.0.0.md`)

- Release-Build ohne Warnungen, 212/212 Tests, Smoke-Test (alle Seiten und 200 Overlay-Varianten gerendert).
- Installierte App: Start, Schließen in den Infobereich ohne Hinweis, Zweitstart, Neustart nach Absturz, Start mit `--minimized`, reguläres Beenden, Einstellungen bleiben erhalten, Protokoll ohne Fehler und Warnungen, stille Deinstallation ohne Rückstände.
- Töne: alle Ereignisse am echten Diktat-Ablauf, alle 20 Klangvarianten analysiert und auf dem Ausgabegerät abgespielt (im Systemmix gemessen), Lautstärke linear, eigene WAV-Dateien in 6 Formaten plus 5 Fehlerfälle, Bedienfeld und Speicherung.
- Mikrofon: Auswahl aller 6 Eingabegeräte, Pegelanzeige gegen unabhängige Rohmessung und mit echtem Signal über ein virtuelles Kabel.
- Erkennung mit synthetischer Windows-Sprache (Messreihen Phase C), Einfügen und Zwischenablage-Wiederherstellung per Selbsttest.

## Nicht getestet

- Diktat mit echter Stimme (die Mikrofone waren während der Abnahme stumm; die Pegelkette ist mit einem Testsignal geprüft).
- Ob die Töne angenehm klingen (gemessen sind Pegel und Wiedergabe, nicht das Empfinden).
- Der Windows-Dateidialog „Datei …“ selbst (die Auswahl dahinter ist geprüft).
- Hotkeys und Einfügen in Teams, Word, Browser und anderen Programmen.
- Overlay am echten Bildschirm: Strg+Ziehen, Knöpfe, mehrere Monitore, DPI-Wechsel.
- Spiele (z. B. Call of Duty).
- Installer mit Oberfläche (Assistent, Rückfrage „Daten löschen“), Installation für alle Nutzer, Update über eine bestehende Installation (geprüft wurde eine frische Installation mit eigener Test-AppId, damit deine echte Installation unberührt blieb).
- Korrektur mit einem echten lokalen Sprachmodell-Server (nur mit Testserver geprüft).
- Tray-Menü-Klicks, Autostart-Eintrag in der Registry (nur der Start mit `--minimized` ist geprüft), Tastenkürzel-Editor, Wiedergabe von Aufnahmen und Export-Dialoge per Hand.

## Bekannte Grenzen

- Die gelegentlich wechselnde Groß-/Kleinschreibung aus der alten App war mit synthetischer Sprache nicht reproduzierbar (Diagnose abgebrochen, siehe `DIAGNOSE_SCHREIBWEISE.md`). Die Rohsegmente werden gespeichert, damit echte Fälle später untersucht werden können.
- Kein CUDA (NVIDIA läuft über Vulkan mit dem normalen Treiber).
- LLM-Korrektur nur mit einem selbst installierten lokalen Server (Ollama/llama.cpp); WhisperFlow lädt dafür nichts herunter.
- „Vorschau vor dem Einfügen“ ist nicht umgesetzt (Einstellung ausgeblendet).
- Programme mit Administratorrechten nehmen keine Eingabe an; der Text landet dann nur in der Zwischenablage.
- Keine Zusage für Spiele.
- Die Volltextsuche faltet „ß“ nicht zu „ss“.
- Die alte App belegt ebenfalls F9 – nicht gleichzeitig betreiben oder die Taste ändern.
- Keine Update-Prüfung (in Version 1 nicht gewünscht).
- Setup-Datei nicht digital signiert; Windows SmartScreen kann warnen.
