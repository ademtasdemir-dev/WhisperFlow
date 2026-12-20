# WhisperFlow (Arbeitstitel)

Lokales Diktat für Windows 11: Sprache → Text mit Whisper (Large V3 / Large V3 Turbo), direkt in jedes Programm.
Alles läuft auf dem eigenen PC – keine Cloud, keine Telemetrie. Netzwerk nur für Modell-Downloads, die Sie selbst starten.

> „WhisperFlow“ ist ein Arbeitstitel, die Markenprüfung steht aus.

## Installation

1. `WhisperFlow-Setup-1.0.0.exe` ausführen (keine Adminrechte nötig, .NET ist enthalten).
2. Beim ersten Start erkennt WhisperFlow Grafikkarte, Speicher und Prozessor und empfiehlt ein Modell
   (RTX 4080: **Large V3 Turbo**, 1,5 GB). Download per Klick, Prüfung per SHA-256. Eine vorhandene `.bin` kann importiert werden.
3. Fertig: In einem beliebigen Programm **F9** drücken, sprechen, **F9** – der Text wird eingefügt.

Deinstallieren über *Windows-Einstellungen → Apps*. Ihre Daten (`%LocalAppData%\WhisperFlow`) werden nur auf Nachfrage gelöscht.

## Bedienung

| Taste (Standard) | Aktion |
|---|---|
| F9 | Diktat starten / beenden (oder gedrückt halten, je nach Einstellung) |
| Umschalt+F9 | Pause / Fortsetzen – das bisher Gesprochene bleibt erhalten |
| Esc | Abbrechen (nur während eines Diktats; sonst geht Esc normal an das Programm) |
| Strg+F9 | Diktat mit Korrektur |
| Strg+Umschalt+N | Schnellnotiz (landet unter „Notizen“ statt im aktiven Fenster) |

Alle Tasten sind unter *Einstellungen → Tastenkürzel* änderbar. Sie wirken auch bei minimiertem Fenster.

- **Modus** (untere Leiste, Tray): *Schnell* ohne Nachbearbeitung; *Korrektur* ordnet Groß-/Kleinschreibung und Zeichensetzung, optional Grammatik über ein lokales Sprachmodell (Ollama/llama.cpp). Inhalt und Sprache werden nie geändert – eine Prüfregel verwirft jede inhaltliche Änderung. Der Rohtext bleibt immer gespeichert.
- **Modell entladen**: nie / nach Leerlauf (Minuten) / nach jedem Diktat; manuell laden und entladen, Grafikspeicher-Anzeige unter *KI-Modelle*.
- **Zwischenablage**: wird nie still geleert. Der vorherige Inhalt wird nach dem Einfügen wiederhergestellt (einstellbar), alternativ direkt tippen.
- **Overlay**: 5 Designs, Hell/Dunkel, Skins *WhisperFlow Grün* und *Klassik Blau-Orange*, Wellenform oder sprechender Kopf, 3 Größen, Deckkraft. Verschieben mit **Strg + Ziehen**, Position pro Monitor gespeichert.
- **Bereiche**: Übersicht, Aufnahmen (Suche, Favoriten, Bearbeiten, Anhören, Export), Notizen, Wörterbuch (Ersetzungen, Fachbegriffe), Textbausteine (Kategorien, optional per Sprachkürzel), Statistik, KI-Modelle, Overlay-Studio, Einstellungen.

**Spiele:** WhisperFlow ist ein normales Fenster mit globalem Tastatur-Hook – keine Injection, keine Eingriffe in Spielprozesse. Ob ein Spiel die Eingabe annimmt, hängt vom Spiel ab; es gibt keine Kompatibilitätszusage.

## Entwicklung

Voraussetzung: .NET SDK 10. Alle Caches bleiben im Projektordner (`.local\`).

```powershell
pwsh scripts\Build.ps1 -Task All -Configuration Release   # Clean, Build, Tests, Smoke-Test
pwsh scripts\Build.ps1 -Task Installer                      # Eigenständiges Paket + Inno-Setup-Installer → .local\installer
```

Projektstruktur: `src\WhisperFlow.Core` (Logik, ohne UI), `src\WhisperFlow.App` (WPF), `src\WhisperFlow.Bench` (Mess-Werkzeuge),
`tests\WhisperFlow.Tests`, `installer\`, `docs\` (Anforderungen, Technik, Bauplan, Prüfprotokoll, Stand, Branding).
