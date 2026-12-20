# Technikvorschlag

## 1. Geprüfte Umgebung (auf diesem PC, 20.12.2026)

| Prüfung | Ergebnis |
|---|---|
| .NET SDK | 10.0.405 (`dotnet --list-sdks`), Laufzeit WindowsDesktop 10.0.16 |
| GPU | NVIDIA GeForce RTX 4080, 16 376 MiB, Treiber 621.47 (`nvidia-smi`) |
| CPU-Threads | 24 |
| Vulkan | `C:\Windows\System32\vulkan-1.dll` vorhanden |
| NVML (VRAM-Messung) | `C:\Windows\System32\nvml.dll` vorhanden, kommt mit dem Treiber |
| CUDA-Toolkit | nicht installiert, deshalb hat Sohbet kein CUDA genutzt |
| Inno Setup 6 | vorhanden: `%LocalAppData%\Programs\Inno Setup 6\ISCC.exe` (Aufruf getestet) |
| Java | nicht installiert |
| Whisper.net | Version 1.9.6 auf nuget.org (aktuellste), 1.9.0 liegt im lokalen Cache |
| Git | 2.56.1, Repo ohne Remote |

**Folge:** Für Build, Tests und Installer muss nichts installiert werden. NuGet-Pakete werden beim Build in den Paket-Cache geladen. Das ist keine Systeminstallation, aber ein Netzwerkzugriff auf nuget.org.

## 2. Entscheidung: C# / .NET 10 / WPF

| Kriterium | WPF (.NET 10) | WinUI 3 | Electron/Tauri |
|---|---|---|---|
| Fokusloses, klickdurchlässiges Overlay | sicher, in Sohbet bewährt (auch in CoD) | eingeschränkt, Fenster-Styles umständlich | möglich, schwer |
| Lokales Whisper | Whisper.net nativ eingebunden | gleich | Brücke zu nativ nötig |
| Arbeitsspeicher im Leerlauf | gering | gering | hoch (Browser-Engine) |
| Installer ohne Adminrechte | erprobt (Inno) | MSIX/Packaging nötig | erprobt |
| Bewährt auf deinem PC | ja (Sohbet) | nein | nein |

WPF erlaubt die WhisPaste-Optik mit eigenen Styles vollständig und hat das geringste Risiko für die Spielekompatibilität. WinUI 3 bringt hier keinen Vorteil, Electron widerspricht dem schlanken Hintergrundbetrieb.

## 3. Bausteine

| Baustein | Wahl | Grund |
|---|---|---|
| Spracherkennung | Whisper.net **1.9.6** mit Runtime Vulkan + CPU (CUDA optional) | Vulkan läuft mit dem normalen Treiber. CUDA wird nur angeboten, wenn die Bibliotheken tatsächlich laden. |
| Dekodierung | Stil-Prompt pro Sprache, Temperatur-Fallback einstellbar, Rohsegmente mit Metadaten | Gegen die wechselnde Schreibweise. Die Wirkung wird gemessen (Bauplan C). |
| Audio | NAudio 2.2.1, 16 kHz Mono, Puffer pro Aufnahme, der bei Pause erhalten bleibt | Format wie bei Whisper, bewährt |
| Hotkeys | `WH_KEYBOARD_LL` wie in Sohbet, mehrere Bindungen mit Konfliktprüfung | Ermöglicht Push-to-Talk (Taste loslassen). In CoD funktioniert es. |
| Texteingabe | `SendInput` (Strg+V bzw. Unicode) | wie in Sohbet |
| Zwischenablage | Win32-Snapshot **aller** Speicherformate (Größenlimit 64 MB), nie `Clear()` | siehe Referenzanalyse §4 |
| Datenhaltung | SQLite (`Microsoft.Data.Sqlite`) mit FTS5-Volltextsuche, Einstellungen als JSON. Alles unter `%LocalAppData%\WhisperFlow` | Aufnahmen, Notizen und Statistik brauchen Suche und Abfragen |
| Audio der Aufnahmen | optional als WAV gespeichert, automatisch nach X Tagen gelöscht | erlaubt erneutes Transkribieren und die Diagnose |
| VRAM-Anzeige | DXGI `QueryVideoMemoryInfo` (eigener Prozess) und NVML (gesamt) | echte Werte, keine Installation |
| DPI | Manifest mit PerMonitorV2, Positionen pro Monitor gespeichert und beim Start in den sichtbaren Bereich geholt | |
| Grafiken | SVG als Quelle, PNG und ICO werden beim Build von einem eigenen Generator erzeugt (Svg.Skia, MIT) | Ein Werkzeug im Repo, keine Installation |
| Tests | xUnit, dazu gerenderte Screenshots der Overlays (`RenderTargetBitmap`) zur Maßprüfung | |
| Installer | Inno Setup 6, ohne Adminrechte, self-contained win-x64 | |

## 3a. Erster Start: Hardware-Erkennung, Empfehlung, Download

- **Erkennung:**
  - GPUs und VRAM über DXGI (`IDXGIFactory1::EnumAdapters1`, dedizierter Speicher). Bei NVIDIA zusätzlich NVML, die Registry dient als Rückfall.
  - RAM über `GlobalMemoryStatusEx`, CPU-Kerne und Threads über `GetLogicalProcessorInformationEx`.
  - **Backend-Prüfung:** Ein kleiner Probe-Prozess versucht nacheinander CUDA, Vulkan und CPU wirklich zu laden. Der eigene Prozess ist dafür ungeeignet, denn eine geladene native Bibliothek lässt sich nicht wieder entladen. Ergebnis ist etwa „Vulkan nutzbar, CUDA nicht (Bibliotheken fehlen)“.
- **Empfehlung:** eine nachvollziehbare Regeltabelle aus Backend, freiem VRAM und RAM/CPU:
  - Vulkan oder CUDA mit mindestens 6 GB → large-v3-turbo
  - mit mindestens 10 GB → large-v3 als Alternative mit dem Hinweis „langsamer, maximale Präzision“
  - 4–6 GB → turbo-Q5
  - nur CPU → je nach Kernen und RAM turbo-Q5, small oder base
  - Die Begründung wird angezeigt. Die Tabelle ist eine eigene, getestete Funktion.
- **Download:**
  - HTTP mit `Range`-Anfragen in eine `.part`-Datei. Fortsetzen nach Abbruch, App-Neustart oder Netzabbruch.
  - SHA-256-Prüfung gegen einen festen Wert im Modellkatalog. Die Werte stammen aus den LFS-Metadaten von HuggingFace und werden beim Bau einmalig ermittelt und eingetragen.
  - Freier Speicherplatz wird vorher geprüft.
  - Ein Zustimmungsdialog zeigt Größe, Quelle und Ziel.
  - Erst nach bestandener Prüfung wird die Datei umbenannt und gilt als installiert.

## 4. Korrekturmodus (entschieden: A + B)

Das Rohtranskript wird immer gespeichert. Die Korrektur erzeugt eine zweite Fassung und wird erst danach eingefügt. Im Schnellmodus wird nie auf die Korrektur gewartet.

| Option | Was sie kann | Kosten / Grenzen |
|---|---|---|
| **A) Regeln + Wörterbuch** | Satzanfänge groß, Leerzeichen und Satzzeichen bereinigen, Wörterbuch-Ersetzungen. Immer gleiches Ergebnis. | Kann deutsche Substantive **nicht** zuverlässig großschreiben, keine Grammatik |
| **B) Lokales LLM** (LLamaSharp 1.1.2 / llama.cpp, z. B. ein 3–4-Mrd.-Modell, 2–3 GB Download) **plus Prüfregel** | Groß-/Kleinschreibung, Zeichensetzung und leichte Grammatik in DE, EN und TR | Etwa 0,3–1,5 s zusätzlich auf deiner GPU, etwa 2,5–3 GB VRAM zusätzlich. Ein LLM kann umformulieren. Deshalb prüft ein deterministischer Prüfer Wort für Wort: Werden mehr als Schreibung, Zeichen und erlaubte Kleinänderungen geändert, wird die Korrektur verworfen und der Rohtext bleibt. |
| C) LanguageTool lokal | Rechtschreibung und Grammatik DE/EN | Braucht Java (nicht installiert), kein Türkisch, etwa 300 MB. Nicht empfohlen. |

**Empfehlung: A + B.** A läuft immer, B ist optional, wird separat heruntergeladen und kann wie die Whisper-Modelle entladen werden.

## 5. Overlay-System

Die Größen sind logische Pixel bei 100 % Skalierung und werden mit dem Monitor-DPI multipliziert. Alle Designs passen in die Höhe der Browser-Adresszeile (Bild 15).

| # | Design | Inhalt | Zielmaß |
|---|---|---|---|
| 1 | **Leiste** | Logo (ausblendbar), Statuspunkt, eine Textzeile („Aufnahme“), Visualisierung, Timer | etwa 300 × 34 |
| 2 | **Kapsel** | Logo (ausblendbar), Statuspunkt, Visualisierung, Timer, Pause, Stopp (Bild 16/18, verkleinert) | etwa 230 × 34 |
| 3 | **Aufnahme-Icon** | Mikrofon-Icon mit Aufnahmepunkt, dessen Rand mit dem Pegel pulsiert, Timer | etwa 96 × 30 |
| 4 | **Stopp-Icon** | Stopp-Symbol in einem Ring, der den Pegel als Bogen zeigt, Timer | etwa 96 × 30 |
| 5 | **Sprecher** | Kopf im Profil, Schallbögen bewegen sich mit dem Pegel (Bild 22), Timer | etwa 104 × 30 |

- **Achsen unabhängig von den Designs:** Theme Dark oder Light, Skin WhisperFlow-Grün oder Klassik Blau-Orange, Visualisierung Wellenform oder Kopf in den Designs 1 und 2, Deckkraft 20–100 %, Logo ein oder aus.
- **Zustände:**
  - Aufnahme: rot, Live-Pegel
  - Pause: gelb, Pegel eingefroren, Timer steht
  - Verarbeitung: animiert
  - Bereit: grün, „✓“ für etwa 1,2 s
  - Fehler: rot mit Kurztext, Klick für Details
- **Bedienung:** Im Normalfall gehen Klicks durch. Hältst du STRG gedrückt, wird das Overlay greifbar: ziehen und Knöpfe. Die Position wird pro Monitor gespeichert.
- **Rendering:** eigene Zeichenroutine mit höchstens 30 Bildern pro Sekunde und nur während einer Aufnahme. Im Leerlauf läuft nichts.

## 6. Datenablage und Datenschutz

- `%LocalAppData%\WhisperFlow\`: `settings.json`, `whisperflow.db`, `audio\`, `models\`, `logs\` (rotierend, ohne Diktatinhalt, solange Diagnose aus ist).
- Keine Telemetrie. Netzwerkzugriffe gibt es nur für Modell-Downloads, die du auslöst.
- Modelle werden neu heruntergeladen (entschieden). Es gibt keinen Zugriff auf den Sohbet-Datenordner. Der Import einer `.bin`-Datei von Hand bleibt möglich.
