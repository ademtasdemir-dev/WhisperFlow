# WhisperFlow – Anforderungen (Phase A)

Stand: 20.12.2026. Quellen in dieser Rangfolge: `CLAUDE.md`, dann der Chat-Export (`_input/03_Chat_Export`), dann das Kit (`_input/02_WhisperFlow_Kit`). Dazu kommen die Bilder 01 bis 32 aus `_input/01_Bilder`. Das Archiv (`99_…`) gehört nicht dazu und wurde nicht gelesen.

## 1. Was ich verstanden habe

### Grundsatz
- Wir bauen ein neues, eigenständiges Windows-Diktierprogramm (Arbeitstitel WhisperFlow) und keine reparierte Fassung von Sohbet.
- Die alte App dient nur als Referenz. Sie wird nur gelesen, nie verändert und nie gebaut. Das Repo `ademtasdemir-dev/Sohbet` wird nicht angefasst.
- Alles läuft lokal: keine Cloud, keine Telemetrie. Netzwerk ist nur erlaubt, wenn du selbst einen Modell-Download startest.
- Das Ergebnis soll sich wie ein fertiges Produkt bedienen lassen: Installer, sinnvolle Standardwerte, deutsche Oberfläche.

### Spracherkennung
- Lokales Whisper mit Large V3 und Large V3 Turbo, weitere Modelle sind optional.
- Sprachen: Deutsch, Türkisch, Englisch und automatische Erkennung. Es wird nie übersetzt.
- Die Hardware wird automatisch erkannt (Zielsystem RTX 4080 16 GB, 32 GB RAM, 24 Threads). Nichts davon ist fest eingebaut, und ohne passende GPU läuft alles auf der CPU.

### Erster Start und Modell-Empfehlung
- **Hardware-Erkennung:** Beim ersten Start erkennt WhisperFlow GPU, VRAM, RAM, CPU-Kerne und das tatsächlich nutzbare Backend (Vulkan, CUDA oder CPU). Für das Backend reicht nicht, dass eine DLL existiert. Es zählt, ob die Laufzeit wirklich lädt.
- **Empfehlung:** WhisperFlow wertet die Hardware aus und empfiehlt das beste passende Whisper-Modell, mit kurzer Begründung. Du kannst ein anderes Modell wählen, alle Modelle bleiben wählbar.
- **Download in der App:**
  - startet **nur nach deiner Zustimmung**
  - zeigt Fortschritt, Geschwindigkeit und Restzeit
  - prüft die Datei mit einer **Prüfsumme** (SHA-256)
  - lässt sich **abbrechen** und später **fortsetzen**, ohne von vorn zu beginnen
- Eine fehlerhafte Datei wird nie als installiert markiert.
- Die Erkennung lässt sich unter „KI-Modelle“ jederzeit neu ausführen.

### Aufnahme und Hotkeys
- Getrennte, frei belegbare globale Hotkeys für:
  - Start/Stopp
  - Pause/Fortsetzen: eine echte Pause, bei der der Audiopuffer erhalten bleibt und das Diktat nach dem Fortsetzen weiterläuft
  - Abbruch
- Alles funktioniert auch bei minimiertem Fenster und aus dem Tray heraus.
- Push-to-Talk bleibt als Option erhalten, weil die alte App es hat und das Kit es nennt.

### Verarbeitungsmodi
- **Schnellmodus:** keine Nachbearbeitung, möglichst geringe Latenz. Gedacht für Teams, Unterricht und Chat.
- **Korrekturmodus:** optionale zweite Stufe für Groß-/Kleinschreibung, Zeichensetzung und Grammatik. Inhalt und Sprache bleiben unverändert: kein Umformulieren, kein Zusammenfassen, keine Übersetzung. Eigennamen und Fachbegriffe bleiben erhalten.
- Das Rohtranskript wird immer gespeichert und lässt sich jederzeit wiederherstellen.
- **Fehlerbild:** Die Groß-/Kleinschreibung wechselt unregelmäßig. Die Ursache muss an echten Daten belegt werden, nicht geraten. Erster Befund: siehe `REFERENZANALYSE.md` Abschnitt 3.
- „Smart Mode“ wird **nicht** gebaut.

### Modellverwaltung
- Die Entladezeit ist einstellbar.
- „Nie entladen“ muss das Entladen nachweisbar verhindern.
- Laden und Entladen per Hand.
- Status, Backend (CUDA/Vulkan/CPU), Ladezeit und tatsächlicher VRAM-Verbrauch werden angezeigt.
- Warnung, wenn der Grafikspeicher nicht reicht.

### Zwischenablage
- Der vorherige Inhalt wird gesichert und, wenn eingestellt, mit einstellbarer Verzögerung wiederhergestellt.
- Alternativ bleibt das Diktat in der Zwischenablage liegen.
- Die Zwischenablage wird **niemals still geleert**.
- Direkte Tastatureingabe steht als Alternative bereit.
- Windows-Zwischenablage und Audiopuffer sind zwei getrennte Dinge.

### Overlay
- Sehr kompakt. Die Browser-Tabs bleiben frei, Lesezeichen dürfen verdeckt werden (Bild 15 zeigt die Größe, die für dich passt).
- Die Größen unterscheiden sich wirklich in ihren Abmessungen und sind nicht bloß skaliert.
- Einstellbar:
  - Transparenz
  - Verschieben mit STRG plus Ziehen, die Position wird gespeichert
  - DPI-fest und mehrmonitorfähig
  - Logo ausblendbar
- Fünf Designs in Dark und fünf in Light. Jedes zeigt eine Live-Visualisierung aus dem Mikrofonpegel.
- Zwei Visualisierungsarten zur Auswahl: Wellenform und sprechender Kopf mit Schallbögen.
- Zustände: Aufnahme, Pause, Verarbeitung, Bereit, Fehler.
- Die blau-orange Optik der alten Overlays (Bilder 10 bis 22) bleibt als auswählbarer Skin erhalten.

### Spiele (Call of Duty)
- Das Overlay ist ein normales externes Fenster: keine Injection, keine Hooks in Spielprozesse, kein Speicherzugriff.
- Das Verhalten der alten App wird möglichst beibehalten, weil es laut dir im Spiel funktioniert.
- Keine Kompatibilitätszusage, du testest selbst.

### Hauptoberfläche nach der WhisPaste-Referenz (Bilder 03 bis 09)
- Seitliche Navigation und unten eine Leiste mit Diktieren-Knopf, Modus, Modell, Sprache, „Nach der Transkription“ und Status.
- Die Bereiche, jeweils mit echten Daten:
  - **Übersicht**
  - **Aufnahmen/Verlauf:** Suche, Favoriten, Detailansicht mit Editor, Kopieren, Export, Löschen, Metadaten wie Dauer, Sprache, Modell und Gerät
  - **Notizen:** Editor, Favoriten, Tags, Autosave, Suche, Schnellnotiz per Hotkey
  - **Wörterbuch:** Ersetzungsregeln in Reihenfolge, Fachbegriffe, Sprachzuordnung, Import/Export
  - **Statistik:** Wörter, Zeitersparnis, Dauer, Anzahl, Aktivitäts-Heatmap, Dauerverteilung, Modell- und Sprachnutzung
  - **Einstellungen:** mit Unterbereichen und Suche
  - **KI-Modelle**
  - **Overlay-Studio:** Designs, Skin, Visualisierung, Größe, Transparenz, Live-Vorschau
- Keine Platzhalterseiten.
- **Textbausteine:** werden gebaut, mit Kategorien und Einfügen per Klick. Das Auslösen per gesprochenem Kürzel ist eine Option, die **standardmäßig aus** ist. Du schaltest sie selbst ein (siehe §3).

### Branding
- Farben: Schwarz, Anthrazit, dunkles Waldgrün, Giftgrün, Weiß. Wirkung hochwertig und kraftvoll, keine Neon-Effekte.
- Ein eigenständiger Dark-Mode und ein eigenständiger Light-Mode.
- Logo und Icons werden als SVG, PNG und ICO erzeugt. Die SVGs im Kit sind nur Startmaterial.
- Der Name „Sohbet“ kommt nirgends vor. WhisperFlow ist ein Arbeitstitel, die Markenprüfung steht noch aus.

### Qualität
- Komplett fertig bauen und in zwei Prüfdurchgängen testen.
- Keine erfundenen Ergebnisse.
- Was nur du prüfen kannst, benenne ich ausdrücklich und mit Schritten.

## 2. Widersprüche und wie ich sie auflöse

| # | Widerspruch | Auflösung |
|---|---|---|
| 1 | Im Chat soll das Overlay grundsätzlich blau-orange bleiben, das Hauptprogramm grün. In `CLAUDE.md` ist Blau-Orange ein auswählbarer Skin. | `CLAUDE.md` gilt: Der Standard-Skin ist WhisperFlow-Grün, „Klassik Blau-Orange“ ist wählbar. |
| 2 | Das Kit definiert die fünf Designs als Ultra-Mini, Mini, Kompakt, Statusleiste und Sprecher. Im Chat beschreibst du sie als zwei lange Varianten mit Visualisierung, eine mit Aufnahmepunkt, eine mit Stopp statt Pause und den sprechenden Kopf. | Der Chat hat Vorrang vor dem Kit. Die fünf Designs sind: **Leiste**, **Kapsel**, **Aufnahme-Icon**, **Stopp-Icon** und **Sprecher**. Details stehen in `TECHNIK.md` §5. |
| 3 | Smart Mode steht im Kit, in den Bildern 31 und 32 und im ChatGPT-Vorschlag. | `CLAUDE.md` gilt: Smart Mode wird nicht gebaut. |
| 4 | „Wöchentliche Stand-up-Notizen“ erscheint im Kit als eigener Bereich. | Im Chat meinst du damit die Aufnahmenliste („Aufnahmen die bisher geschehen sind“), und in WhisPaste ist es nur ein Beispieltitel. Deshalb gibt es keinen eigenen Bereich. |
| 5 | Im Chat steht zuerst, „Nie entladen“ habe das Problem gelöst, später, es habe nicht geholfen. | Die spätere Aussage gilt, also wird es untersucht. Der Befund zeigt, dass das Entladen nicht die Ursache ist (`REFERENZANALYSE.md` §3). |
| 6 | Im Chat ist viel 3D-Visualisierung erwünscht, `CLAUDE.md` verlangt keine generischen Neon-Effekte. | Es gibt nur dezente Tiefe, also Schatten, Verläufe und weiche Animation. Kein Glow-Overkill und kein 3D-Engine-Aufwand. |
| 7 | Die Icon-Motive aus den Bildern 20 bis 22 enthalten das „S“-Logo von Sohbet. | Kopf, Mikrofon und Schallbögen werden ohne „S“ neu gezeichnet. Im Blau-Orange-Skin wird nur die Farbwelt übernommen, kein Sohbet-Logo. |
| 8 | Die Statistik „Kosten & Ersparnis“ in WhisPaste rechnet mit Cloud-Kosten. | Die App ist rein lokal, deshalb zeigt sie nur die geschätzte Zeitersparnis. Die Formel ist sichtbar und anpassbar (Tippgeschwindigkeit). |
| 9 | Die alte App prüft Updates über GitHub (Sohbet-Repo). Im Kit kommt später ein neues Repo. | GitHub-Zugriffe sind ohne deine Freigabe verboten. Version 1 hat deshalb **keine** Online-Update-Prüfung. |
| 10 | Die alte App fängt ESC während der Aufnahme global ab. In Spielen ist ESC das Pausemenü. | Der Abbruch-Hotkey ist frei belegbar. Standard bleibt ESC, damit sich das Verhalten der alten App nicht ändert, mit Hinweis auf die Umstellung. |
| 11 | Im Chat soll das Overlay Klicks durchlassen, aber auch per STRG-Ziehen verschiebbar sein und einen Stopp-Knopf haben. | Im Normalfall lässt das Overlay Klicks durch, so wie in der alten App, die so auch in CoD lief. Nur solange STRG gedrückt ist, lässt es sich anfassen: ziehen und die Knöpfe Pause und Stopp. |
| 12 | Das Kit verlangt Dateien wie `docs/PROJECT_ISOLATION.md` und andere Namen. | `CLAUDE.md` gilt: Die Dateien heißen `ANFORDERUNGEN.md`, `REFERENZANALYSE.md`, `TECHNIK.md` und `BAUPLAN.md`. |

## 3. Entscheidungen (von dir am 20.12.2026 beantwortet)

1. **Textbausteine:** werden gebaut, mit Kategorien und Einfügen per Klick. Das Auslösen per gesprochenem Kürzel ist eine Option, **standardmäßig aus**. Du schaltest sie unter Einstellungen bzw. Textbausteine selbst ein.
5. **Erster Start (Ergänzung vom 20.12.2026):** Hardware-Erkennung mit Modell-Empfehlung. Der Download startet nur nach Zustimmung und hat Fortschritt, Prüfsumme, Abbruch und Fortsetzen (siehe §1).
2. **Korrektur-Engine:** Regeln laufen immer. Ein optionales lokales LLM kommt dazu, mit einer Prüfregel, die jede inhaltliche Änderung verwirft.
3. **Moduswahl:** Umschalter in der unteren Leiste und im Tray, zusätzlich ein eigener Hotkey für „dieses Diktat im Korrekturmodus“ (Standard `Strg+F9`).
4. **Modelle:** werden neu heruntergeladen. Die Sohbet-Modelle werden nicht verwendet, WhisperFlow hat keinen Bezug zum Sohbet-Datenordner. Der Import einzelner `.bin`-Dateien von Hand bleibt möglich.

Ohne Rückfrage lege ich als Standard fest (jederzeit änderbar):
- Start/Stopp `F9`, wie bei dir eingestellt
- Pause/Fortsetzen `Umschalt+F9`
- Abbruch `ESC`
- Schnellnotiz `Strg+Umschalt+N`
- Modus Start/Stopp
- Sprache Deutsch
- Overlay „Kapsel“, Dark, Skin WhisperFlow, oben mittig **unterhalb** der Tab-Leiste
- „Nach der Transkription“: Diktat einfügen und vorherigen Inhalt der Zwischenablage wiederherstellen
