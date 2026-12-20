# Bauplan

Die Phasen B bis H beginnen erst nach deinem Go. Jede Phase endet mit Build und Tests. Committet wird nur lokal und erst nach deiner Freigabe. Kein Remote, kein Push.

## Phasen

| Phase | Inhalt | Selbst geprüft (PC) | Prüfung durch dich |
|---|---|---|---|
| **B Grundgerüst** | Solution, Projektstruktur (Core, App, Tests, AssetGen), Logging, Einstellungen, SQLite-Schema mit Migrationen, Theme-System Dark/Light | Build, Unit-Tests | – |
| **C Diktier-Kern + Diagnose** | Hardware-Erkennung mit Backend-Probe, Modell-Empfehlung, Download-Dienst (Zustimmung, Fortschritt, SHA-256, Abbruch/Fortsetzen), Erststart-Assistent, Audio mit echter Pause, Whisper-Dienst (Laden/Entladen, „Nie entladen“, Backend-Wahl, VRAM-Messung), Hotkeys, Textausgabe, Zwischenablage-Policy, Rohsegment-Diagnose | Tests zu Zustandsautomat, Pause-Puffer, Entlade-Timer, Zwischenablage-Formaten und Nicht-Leeren, Hotkey-Konflikten. Transkriptionstest mit deinen installierten Modellen auf synthetischer Sprache (TTS) | **Groß-/Klein-Diagnose:** 5–10 normale Diktate aufnehmen. Danach werte ich Prompt- und Fallback-Varianten aus und berichte dir. |
| **D Korrektur** | Regel-Stufe, Wörterbuch-Anwendung, optional LLM mit Prüfregel, Roh- und Korrekturtext getrennt | Testkatalog DE/TR/EN mit erwarteten Ausgaben, Nachweis, dass die Prüfregel Umformulierungen verwirft | Stichproben mit echten Diktaten |
| **E Overlay** | 5 Designs × Dark/Light × 2 Skins, 2 Visualisierungen, Zustände, STRG-Ziehen, Positionsspeicher, DPI/Mehrmonitor | Gerenderte Bilder aller 20 Kombinationen und Messung der tatsächlichen Pixelmaße, Positions- und Klemmlogik-Tests | Optik, Verschieben, zweiter Monitor, Browser-Tabs frei, CoD |
| **F Hauptoberfläche** | Übersicht, Aufnahmen, Notizen, Wörterbuch, (Textbausteine), Statistik, KI-Modelle, Overlay-Studio, Einstellungen, untere Leiste, Tray | Datenlogik-Tests (Suche, Favoriten, Statistik-Berechnung, Import/Export), Start-Test der App, gerenderte Seitenbilder | Bedienung, Texte |
| **G Branding** | Logo, App-Icon, Tray- und Status-Icons als SVG, PNG und ICO (16–256 px), Splash/Über | Generator-Lauf, ICO-Prüfung (alle Größen enthalten) | Gefallen |
| **H Release** | Installer, README (mit Modell-Erkenntnis), Release-Build, zwei Prüfdurchgänge, Fehlerliste abarbeiten, erneut prüfen | `dotnet test` Release, Publish, Inno-Kompilierung, Installation in einen Testordner und Start, Deinstallation | Installation auf deinem System, Abnahme |

**Zwei Prüfdurchgänge:** Im ersten Durchgang laufen alle automatischen Tests und eine Checkliste über alle Seiten und Einstellungen. Gefundene Fehler werden behoben. Im zweiten Durchgang läuft alles noch einmal komplett, inklusive Installer. Freigegeben wird erst, wenn beide Durchgänge ohne offene Fehler sind. Das Protokoll mit echten Ausgaben liegt dann unter `docs/PRUEFPROTOKOLL.md`.

## Was ich auf deinem PC echt teste und was nur simuliert

**Echt auf deinem PC (RTX 4080, 32 GB, 24 Threads, Vulkan ja, CUDA nein):**
- Die Hardware-Erkennung liefert deine echten Werte. Ich gleiche sie mit `nvidia-smi` ab.
- Die Backend-Probe ergibt „Vulkan nutzbar, CUDA nicht nutzbar“. Das ist dein echter Fall.
- Die Empfehlung für deine Hardware (erwartet: large-v3-turbo).
- Erzwungener CPU-Betrieb: Ich schalte die GPU per Einstellung ab und transkribiere echt auf der CPU.
- VRAM-Messung vor und nach Laden und Entladen, „Nie entladen“ über eine Wartezeit, manuelles Laden und Entladen.
- Transkription mit echten Modellen, **sobald du sie in der App heruntergeladen hast**. Testsprache ist synthetisch (Windows-Sprachausgabe), nicht deine Stimme.
- Build, Tests, Release-Build, Installer, Installation in einen Testordner, Start, Deinstallation.

**Echt, aber nur mit deiner Zustimmung, weil es ins Internet geht:**
- Ein echter Download von HuggingFace mit Prüfsumme. Mein Vorschlag ist das kleinste Modell (tiny, 75 MB), inklusive Abbrechen und Fortsetzen mitten im Download. Ohne deine Zustimmung lade ich nichts.
- Das einmalige Ermitteln der SHA-256-Werte aus den HuggingFace-Metadaten (nur kleine Anfragen, keine Modelldateien). Auch dafür frage ich vorher.

**Nur mit simulierten Werten (Unit-Tests, kein echtes Gerät):**
- Empfehlungen für andere Hardware: AMD- und Intel-GPUs, 2/4/6/8 GB VRAM, Laptop ohne GPU, wenig RAM, mehrere GPUs.
- **CUDA nutzbar.** Auf deinem PC fehlen die CUDA-Bibliotheken. Das CUDA-Laden selbst kann ich nicht echt testen, nur den Fall „nicht verfügbar → Vulkan“.
- Vulkan nicht verfügbar (z. B. alter Treiber) → CPU-Rückfall: Den Rückfall-Ablauf teste ich simuliert. Echt geprüft wird nur der erzwungene CPU-Betrieb.
- Download-Fehler: Netzabbruch, Server ohne `Range`-Unterstützung, falsche Prüfsumme, voller Datenträger. Dafür läuft ein lokaler Testserver in den Tests, keine echte Internetverbindung.
- Zu wenig VRAM für das gewählte Modell (Warnung und Rückfall).

## Kosten

- **Geld: 0 €.** Alle Bausteine sind MIT/BSD/Apache-lizenziert, Inno Setup ist kostenlos. Optional, nicht geplant: Ein Code-Signing-Zertifikat (etwa 200–500 €/Jahr) würde die SmartScreen-Warnung beim Installieren vermeiden.
- **Zeit:** großer Umfang. Rechne mit mehreren langen Arbeitssitzungen. Phasen C und E brauchen jeweils eine Rückmeldung von dir.
- **Speicher:** Build und Pakete etwa 1–1,5 GB. Die Whisper-Modelle werden neu geladen (entschieden): large-v3-turbo etwa 1,6 GB, large-v3 etwa 3,1 GB. Ein optionales LLM braucht etwa 2–3 GB.
- **Netzwerk:** nuget.org für Pakete. Downloads von HuggingFace nur, wenn du sie in der App auslöst. Zum Testen in Phase C muss mindestens large-v3-turbo geladen sein, den Download startest du selbst.

## Risiken

| Risiko | Auswirkung | Gegenmaßnahme |
|---|---|---|
| Wechselnde Schreibweise lässt sich mit Prompt und Dekodierparametern nicht vollständig beheben | Im Schnellmodus bleiben Ausreißer | Messung in C. Danach bleibt der Korrekturmodus als sichere Option. Ehrliche Angabe der Trefferquote. |
| LLM-Korrektur ändert Inhalt | Falscher Text | Wortgenaue Prüfregel, im Zweifel bleibt der Rohtext. Die Korrektur ist abschaltbar. |
| Call of Duty / RICOCHET | Overlay unsichtbar im exklusiven Vollbild, theoretisch Anti-Cheat-Reaktion | Gleiche Technik wie Sohbet, keine Prozesseingriffe. Keine Zusage. |
| Ziel-App läuft mit Adminrechten | Windows blockiert `SendInput` und möglicherweise den Hook (UIPI) | Hinweis in der App. Gleiche Grenze wie bei Sohbet. |
| Sohbet läuft parallel (F9 doppelt belegt) | Doppelte Aufnahmen | Erkennung beim Start mit Hinweis. Du beendest Sohbet zum Testen. |
| CUDA nicht verfügbar | Nur Vulkan | Für large-v3-turbo auf der 4080 ausreichend schnell. CUDA wird nicht vorgetäuscht. |
| Großer Funktionsumfang | Zeit | Feste Reihenfolge, nach jeder Phase lauffähig |

## Grenzen (was ich nicht selbst prüfen kann)

Mikrofonaufnahme mit deiner Stimme, Hotkeys in fremden Programmen, Einfügen in Teams/Discord/WhatsApp/Word, Optik auf deinen Monitoren und bei deiner Skalierung, zweiter Monitor, Call of Duty. Für jeden dieser Punkte bekommst du eine Prüfliste mit klaren Schritten.

## Danach

STOPP. Die Entscheidungen stehen in `ANFORDERUNGEN.md` §3. Ich warte auf dein Go.
