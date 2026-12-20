# Referenzanalyse der alten App (nur gelesen)

Untersucht wurde `_reference/Sohbet/` (58 Dateien, Stand vom 19.12.2026). Nichts wurde verändert, gebaut oder ausgeführt.

Lesend geprüft habe ich außerdem `%LocalAppData%\Sohbet\settings.json` (deine aktuellen Einstellungen) und den Inhalt von `%LocalAppData%\Sohbet\Models`. Sohbet.exe läuft gerade (PID 10088). Pfade unten sind relativ zu `_reference/Sohbet/src/Sohbet/`, falls nicht anders angegeben.

## 1. Technik der alten App

- C# / .NET 10 WPF (`net10.0-windows`, win-x64, self-contained), `Sohbet.csproj`.
- Whisper.net 1.9.0 (whisper.cpp) mit den Laufzeiten CPU, CUDA und Vulkan. Reihenfolge: CUDA → Vulkan → CPU (`Services/WhisperTranscriptionService.cs:199-201`).
- NAudio 2.2.1 `WaveInEvent`, 16 kHz, 16 Bit, Mono, 45-ms-Puffer (`Services/AudioRecorderService.cs`).
- Globaler Low-Level-Tastatur-Hook `WH_KEYBOARD_LL` (`Services/GlobalHotkeyService.cs:125`).
- Daten liegen als JSON-Dateien unter `%LocalAppData%\Sohbet`. Installer: Inno Setup 6 (`installer/Sohbet.iss`). CI: GitHub Actions.
- Tests: xUnit, 26 Testmethoden (`tests/Sohbet.Tests`). Nicht ausgeführt, weil im Referenzordner nicht gebaut werden darf.

## 2. Funktionsinventar

| Bereich | Status | Beleg / Bemerkung |
|---|---|---|
| Lokale Transkription | vorhanden | `WhisperTranscriptionService.cs`. Übersetzung ist nie aktiv. |
| Modelle tiny … large-v3 | vorhanden | `Models/WhisperModelInfo.cs`: 7 Modelle, Download von HuggingFace, `.bin`-Import, Löschen. Bei dir installiert: tiny, base, small, large-v3-turbo(-q5), large-v3 (zusammen etwa 6 GB). |
| Sprache Auto/DE/TR/EN | vorhanden | `WithLanguageDetection()` bzw. `WithLanguage()` (`:77-84`). Bei dir ist fest `"de"` eingestellt. |
| Hardware-Erkennung | vorhanden | `Services/HardwareProbeService.cs` liest GPU und VRAM aus der Registry, RAM über `GlobalMemoryStatusEx`. Nicht fest verdrahtet. |
| GPU-Backend | teilweise | Die CUDA-Laufzeit lädt auf deinem PC nicht, weil keine CUDA-Bibliotheken installiert sind (kein Toolkit gefunden). Deshalb läuft **Vulkan**, wie Bild 23 zeigt („Engine: Vulkan GPU“). |
| VRAM-Anzeige | nicht vorhanden | Es gibt nur den Text „Entladen (0 MB VRAM)“ (`:223`), keine echte Messung. |
| Entladen nach Inaktivität / „Nie entladen“ | vorhanden, funktioniert laut Code | Ein Timer prüft alle 30 s. Bei 0 Minuten wird nichts entladen (`:230`). Bei dir steht aktuell **2 Minuten** (`settings.json: AutoUnloadMinutes 2`). |
| Manuelles Entladen | vorhanden | „Jetzt entladen“ (`UI/MainWindow.xaml.cs:856`). |
| Manuelles Laden | nicht vorhanden | Das Modell wird erst bei der ersten Transkription geladen. |
| Nachbearbeitung / Korrektur | **nicht vorhanden** | `Services/TranscriptPostProcessor.cs` entfernt nur Stille-Marker wie `[BLANK_AUDIO]`, doppelte Leerzeichen und einige „Halluzinationssätze“ und hängt optional ein Leerzeichen an. Keine Groß-/Kleinschreibung, keine Zeichensetzung, keine Grammatik. Die Aussage von ChatGPT stimmt. Nebenbefund: Diktierst du genau „Vielen Dank.“, wird das verworfen (`:24`). |
| Rohtranskript getrennt | nicht vorhanden | Gespeichert wird nur der Endtext. |
| Hotkey Start/Stopp, Push-to-Talk | vorhanden | Bei dir: F9, Start/Stopp. |
| Abbruch | vorhanden | Fest ESC und nicht änderbar. ESC wird während der Aufnahme **systemweit abgefangen** (`GlobalHotkeyService.cs:203`). |
| Pause/Fortsetzen | **nicht vorhanden** | `DictationState` kennt keinen Pause-Zustand (`Services/DictationCoordinator.cs:5-12`). Die „Pause“-Grafik wird für Fertig/Fehler missbraucht. |
| Mehrere Hotkeys | nicht vorhanden | Nur eine Kombination plus ESC. |
| Zwischenablage sichern | teilweise | Text, HTML, RTF, Dateiliste und Bild (`TextInjectorService.cs:119-175`). Andere Formate, etwa Excel-Zellen oder App-eigene Formate, gehen verloren. |
| Zwischenablage nicht leeren | **fehlerhaft** | Siehe §4. |
| Direkte Tastatureingabe | vorhanden | Unicode über `SendInput`. |
| Vorschau vor dem Einfügen | vorhanden | `UI/PreviewConfirmWindow.xaml`. |
| Overlay | teilweise | Zwei Stile (Standard, Kompakt), 5 feste Positionen, Deckkraft 30–100 %. Details in §5. |
| Overlay frei verschieben (STRG) | nicht vorhanden | Feste Positionen, keine gespeicherten Koordinaten. |
| DPI / mehrere Monitore | teilweise / nicht vorhanden | Kein App-Manifest für Per-Monitor-DPI. Die Position wird nur aus `SystemParameters.WorkArea` berechnet, also nur für den **Hauptmonitor**. |
| Live-Visualisierung | vorhanden | `UI/WaveformControl.cs` zeichnet den echten RMS-Pegel. Bei „Verarbeitung“ läuft eine künstliche Welle. |
| Sprechender Kopf | nicht vorhanden | — |
| Light-Overlays | nicht vorhanden | Das Overlay ist immer dunkel. |
| Verlauf | teilweise | `Services/HistoryService.cs`: `history.json`, höchstens 500 Einträge, Suche, Kopieren, Löschen. Keine Favoriten, keine Bearbeitung, kein Audio. Wird „Verlauf speichern“ ausgeschaltet, wird die Datei **sofort gelöscht** (`MainWindow.xaml.cs:491-493`). |
| Notizen | nicht vorhanden | — |
| Wörterbuch | teilweise | Es gibt nur ein freies Feld „Kontext / Fachbegriffe“. Es wird als Whisper-Prompt übergeben (`:91-94`). Bei dir ist es leer. |
| Textbausteine | nicht vorhanden | — |
| Statistik | nicht vorhanden | Gezeigt wird nur die Wortanzahl pro Eintrag. |
| Themes | vorhanden | Dunkel, Hell, System (`Themes/`, `UI/ThemeManager.cs`). |
| Tray, Autostart, Single-Instance | vorhanden | `UI/TrayIconManager.cs`, Registry-Eintrag `HKCU\…\Run`, Mutex. |
| Töne Start/Stopp/Abbruch | vorhanden | `Services/SoundFeedbackService.cs`. |
| Auto-Update | vorhanden | Prüft die GitHub-Releases von **Sohbet** (`Services/UpdateService.cs:25-29`). Wird nicht übernommen. |
| Installer | vorhanden | Inno Setup, ohne Adminrechte, mit Autostart-Option und Übernahme der Vorgängerversion. |

## 3. Ursache der wechselnden Groß-/Kleinschreibung (an echten Daten)

**Datenlage:** Eine `history.json` gibt es nicht mehr. „Verlauf speichern“ steht bei dir auf aus, und beim Ausschalten löscht die alte App die Datei. Echte Diktate liegen aber an zwei Stellen vor:

- **Bild 24** zeigt den Verlauf von 13:05 bis 13:09:
  - 13:05 „zusätzlich zu den jetzigen die schon da …“ – klein
  - 13:05 „Ja, und da wollte ich ja auch …“ – korrekt
  - 13:06 „Also insgesamt sollen es dann im Dark …“ – korrekt
  - 13:07 „Ich habe doch gerade gesagt, dass ich …“ – korrekt
  - 13:07 „Und ich möchte, dass all diese Icons …“ – korrekt
  - 13:08 „genau hotkey zum starten zum beenden sehr …“ – klein
  - 13:09 „Soll ich dir mal die jetzige App …“ – korrekt
- **Chat-Export:** Deine Nachrichten sind mit der alten App diktiert. Zum Beispiel:
  - Zeile 661 ist genau das Diktat von 13:08: „genau hotkey zum starten zum beenden sehr gut genau das sehr gut …“, durchgehend klein und ohne Satzzeichen.
  - Zeilen 186, 347, 436 und 1016: Groß und korrekt, dann ein ganzer Block klein ohne Punkt, dann wieder korrekt. In Zeile 1016 schreibst du es selbst: „Jetzt schreibt er wieder alles klein. Und jetzt schreibt er wieder groß klein mit Punkt“.

**Was die Daten belegen:**

1. **Das Entladen des Modells ist nicht die Ursache.** Zwischen 13:05 und 13:09 liegen jeweils unter 2 Minuten, das Modell war also durchgehend geladen. Trotzdem wechselt der Stil von Diktat zu Diktat. Das passt zu deiner Beobachtung, dass „Nie entladen“ nicht geholfen hat.
2. **Die alte App verändert den Text nicht.** `TranscriptPostProcessor.Clean` fasst Groß-/Kleinschreibung und Satzzeichen nie an. Der Stil kommt also unverändert aus Whisper.
3. **Der Wechsel erfolgt blockweise, nicht wortweise.** Entweder ist ein ganzes Diktat oder ein ganzer Abschnitt komplett klein ohne Punkt, oder er ist komplett korrekt. Das ist das bekannte Verhalten von Whisper: Das Modell legt sich zu Beginn eines Dekodierfensters auf einen „Schreibstil“ fest. Ohne Vorgabe ist das zufällig.

**Begünstigende Einstellungen im Code (belegt):**

- Es wird kein Stil-Prompt übergeben (`InitialPrompt` ist bei dir leer, `:91-94`). Whisper hat damit keinen Anker für „Satzanfang groß, Punkt am Ende“.
- Die Dekodierparameter sind die whisper.cpp-Standards. Dazu gehört der **Temperatur-Fallback**: Unsichere Abschnitte werden mit Zufallsstichprobe neu dekodiert. Das erklärt, warum dasselbe Setup mal so und mal so schreibt.

**Noch nicht bewiesen:** welcher der beiden Faktoren wie stark wirkt. Dazu baue ich als ersten Schritt eine Diagnose. Sie speichert die Rohsegmente mit Dekodier-Metadaten und transkribiert dieselbe Aufnahme mehrfach mit und ohne Stil-Prompt und mit und ohne Temperatur-Fallback. Dafür brauche ich echte Aufnahmen von dir (siehe `BAUPLAN.md`, Phase C). Ich nenne erst eine Ursache als bewiesen, wenn diese Messung gelaufen ist.

## 4. Zwischenablage: warum sie „geleert“ wird (belegt)

`TextInjectorService.cs:209-219`: Wenn die gesicherte Kopie leer ist, ruft die Wiederherstellung `Clipboard.Clear()` auf. Das passiert in drei Fällen:

- Die Zwischenablage war vorher leer. Dann ist danach auch das Diktat weg, und es gibt nichts zum erneuten Einfügen.
- Die Zwischenablage enthielt nur ein nicht unterstütztes Format.
- Das Sichern scheiterte sechsmal an einer Sperre, zum Beispiel durch Discord oder einen Clipboard-Manager (`:123-174`).

Im letzten Fall wird dein **vorheriger Inhalt still gelöscht**. Genau das soll nie passieren.

**Für WhisperFlow:**

- Nie `Clear()` aufrufen.
- Wahlweise „vorherigen Inhalt wiederherstellen“ oder „Diktat liegen lassen“.
- Ist die Sicherung gescheitert oder leer, bleibt das Diktat liegen.
- Alle Formate werden generisch über Win32 gesichert, mit Größenlimit.
- Behalten wird der Ausschluss aus dem Windows-Zwischenablageverlauf (`:189-191`). Das ist sinnvoll.

## 5. Overlay (Maße aus dem XAML)

- **Standard:** `MinWidth="470"` plus 16 px Schattenrand auf jeder Seite, Höhe etwa 54 px plus Rand. Zwei Textzeilen, Welle mit 150 px und Timer (`UI/RecordingOverlayWindow.xaml:19-49`).
- **Kompakt:** Icon 30 px, Welle 86 px und Timer, insgesamt etwa 200×40 px plus Rand (`:52-74`). Wie du sagst, ist das ungefähr so groß wie das ursprüngliche Overlay, nicht wirklich klein.
- **Position:** „Oben Mitte“ liegt 8 px unter dem oberen Bildschirmrand (`ScreenEdgeGap = 8`). Damit liegt es **direkt auf der Browser-Tab-Leiste**, wie Bild 12 zeigt.
- **Fenstertyp:** normales WPF-Fenster mit `Topmost`, `WS_EX_NOACTIVATE`, `WS_EX_TOOLWINDOW` und `WS_EX_TRANSPARENT` (Klicks gehen durch). Es nimmt nie den Fokus (`.xaml.cs:69-78`).

## 6. Verhalten mit Call of Duty (was funktioniert hat)

Die alte App arbeitet vollständig **außerhalb** des Spielprozesses:

- Das Overlay ist ein eigenes, fokusloses Fenster, das immer im Vordergrund liegt.
- Die Hotkeys kommen über einen systemweiten Low-Level-Tastatur-Hook. Er läuft im Sohbet-Prozess, es wird nichts in das Spiel geladen.
- Die Texteingabe läuft über `SendInput` (Strg+V bzw. Unicode).
- Es gibt keine DLL-Injection, keinen Speicherzugriff und kein Grafik-Overlay im Spiel.

WhisperFlow übernimmt genau diese drei Techniken unverändert. Grenze: Im exklusiven Vollbild kann kein externes Fenster sichtbar sein. Das galt schon für Sohbet.

## 7. Was übernommen wird (neu geschrieben, nicht kopiert)

- Die Muster für Whisper-Laden, Backend-Fallback, Audioaufnahme, Low-Level-Hook, `SendInput`, Zwischenablage-Ausschluss vom Verlauf, Hardware-Erkennung über die Registry, Modellkatalog und Inno-Setup-Struktur.
- Die Bedienlogik und Texte der Einstellungen (Bilder 02 und 27 bis 30) als Inhaltsvorlage.
