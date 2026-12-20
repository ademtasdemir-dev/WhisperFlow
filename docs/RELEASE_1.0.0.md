# WhisperFlow 1.0.0 – Release-Notizen

> Arbeitstitel „WhisperFlow“, Markenprüfung offen. Nicht veröffentlicht; die Setup-Datei liegt nur lokal und ist nicht im Repository.

## Datei

| | |
|---|---|
| Datei | `WhisperFlow-Setup-1.0.0.exe` (lokal unter `.local\installer\`, nicht im Repository) |
| Größe | 62.000.426 Bytes (≈ 59 MB) |
| SHA-256 | `76FE12A0FF20317A061506919E22DDB9DF30796DD345F60DDBF9C8215028B5DA` |
| Quellstand | Commit `c6ca39b` |

Prüfen: `Get-FileHash WhisperFlow-Setup-1.0.0.exe -Algorithm SHA256`

## Was Version 1.0.0 kann

- Lokale Diktierung mit Whisper (Large V3, Large V3 Turbo, kleinere Modelle) in Deutsch, Türkisch, Englisch oder automatisch; GPU über Vulkan, CPU-Fallback; Hardware wird erkannt, Modell empfohlen, Download mit SHA-256-Prüfung und Fortsetzen, `.bin`-Import.
- Globale Tasten (änderbar): F9 Start/Stopp oder Push-to-Talk, Umschalt+F9 echte Pause (Audio bleibt erhalten), Esc Abbruch (nur während eines Diktats), Strg+F9 Diktat mit Korrektur, Strg+Umschalt+N Schnellnotiz.
- Modi Schnell und Korrektur (Regeln für Groß-/Kleinschreibung und Zeichensetzung, optional lokales Sprachmodell mit Prüfregel gegen Inhaltsänderungen). Rohtext bleibt immer gespeichert. Wörterbuch in beiden Modi.
- Modellverwaltung: entladen nie / nach Leerlauf / nach jedem Diktat, manuell laden/entladen, Grafikspeicher-Anzeige.
- Einfügen über die Zwischenablage mit Wiederherstellung des vorherigen Inhalts (nie stilles Leeren) oder direktes Tippen.
- Overlay: 5 Designs, Hell/Dunkel, Skins WhisperFlow-Grün und Klassik Blau-Orange, Wellenform oder sprechender Kopf, 3 Größen, Deckkraft, Logo ausblendbar, Strg+Ziehen, Position pro Monitor.
- Oberfläche: Übersicht, Aufnahmen, Notizen, Wörterbuch, Textbausteine (Kategorien, optional Sprachkürzel), Statistik, KI-Modelle, Overlay-Studio, Einstellungen; untere Leiste; Tray-Menü; Autostart; Dark/Light.
- Installer pro Nutzer ohne Adminrechte, .NET enthalten; Deinstallation fragt, ob Daten gelöscht werden sollen.

## Automatisch geprüft

- Release-Build ohne Warnungen, 207/207 Tests, Smoke-Test (alle Seiten und 200 Overlay-Varianten gerendert).
- Installation im Testordner, Smoke-Test der installierten App, stille Deinstallation ohne Rückstände.
- Erkennung mit synthetischer Windows-Sprache (Messreihen Phase C), Einfügen und Zwischenablage-Wiederherstellung per Selbsttest.

## Nicht getestet

- Echtes Mikrofon und echte Stimme im Alltag.
- Hotkeys und Einfügen in Teams, Word, Browser und anderen Programmen.
- Overlay am echten Bildschirm: Strg+Ziehen, Knöpfe, mehrere Monitore, DPI-Wechsel.
- Spiele (z. B. Call of Duty).
- Installer mit Oberfläche, Installation für alle Nutzer, Update von einer älteren Version.
- Korrektur mit einem echten lokalen Sprachmodell-Server (nur mit Testserver geprüft).
- Tray-Menü, Autostart, Tastenkürzel-Editor, Audio-Wiedergabe und Export-Dialoge per Hand.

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
