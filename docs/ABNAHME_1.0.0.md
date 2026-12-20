# Abnahme WhisperFlow 1.0.0 – 20.12.2026

Ergebnis: **bestanden**. Alles unten ist tatsächlich gelaufen. Was nicht geprüft werden konnte, steht ausdrücklich unter „Nicht geprüft“.

| | |
|---|---|
| Version | 1.0.0 (`1.0.0+ad85cde…`) |
| Installer | `.local\installer\WhisperFlow-Setup-1.0.0.exe` (nicht im Repository) |
| SHA-256 | `4668BD8A2D15AE903927832785DF928A8BC64C57C1F2CC4978C38152BE8E9A94` |
| Wiederholen | `pwsh scripts\Build.ps1 -Task All -Configuration Release`, `pwsh scripts\Build.ps1 -Task Installer`, `pwsh scripts\Test-Release.ps1` |

## Ablauf

1. Release-Build aus sauberem Stand: 0 Warnungen, 0 Fehler. 212/212 Unit-Tests. Smoke-Test bestanden.
2. `scripts\Test-Release.ps1` installiert still in `.local\installtest`, prüft die installierte App und deinstalliert.
   Es gab bereits eine echte WhisperFlow-Installation unter `%LocalAppData%\Programs\WhisperFlow`. Deshalb wird aus demselben Installer-Skript und denselben Programmdateien eine Testvariante mit eigener AppId gebaut. Der Programmeintrag der echten Installation ist vorher und nachher identisch (geprüft). Alle Testprozesse liefen nachweislich mit Testdatenordner (`--data-dir`).
3. Der Audio-Selbsttest (`WhisperFlow.exe --selftest-audio`) läuft in der installierten App.

## Ergebnisse

| Bereich | Geprüft | Ergebnis |
|---|---|---|
| Installation | still, pro Nutzer, Testordner: Exit 0, 294 Dateien, Version `1.0.0+ad85cde…` | bestanden |
| Start | Hauptfenster erscheint, genau 1 sichtbares Fenster, Prozess reagiert | bestanden |
| Smoke-Test installiert | 13 Prüfungen (Datenbank, Vulkan im Kindprozess, alle Seiten, Overlay, Markendateien …) | bestanden |
| Ereignisse | Start, Pause, Fortsetzen, Ende, Abbruch, Fehler am echten Diktat-Ablauf (Unit-Tests) und für alle 12 Zustandswechsel und 6 Ergebnisarten; Hauptschalter und jeder Einzelschalter | bestanden |
| 20 Klangvarianten | 4 Klänge × 5 Ereignisse: alle verschieden, Fortsetzen ≠ Pause, Länge 30–400 ms, Spitze ≤ 0,25, kein Knacken, Stereo gleich | bestanden |
| Wiedergabe | alle 20 auf dem Standard-Ausgabegerät ohne Fehler abgespielt und 20/20 per Loopback im Systemmix gemessen | bestanden |
| Eigene WAV | 6 Formate (8/16/24 Bit, Float, 8–96 kHz, Mono/Stereo, 10 s → auf 3 s gekürzt): Inhalt (440 Hz), Länge, Pegel; 5 Wiedergaben gemessen. Fehlerfälle (6 Kanäle, kaputt, leer, Text, fehlt) → Hinweis plus Standardton, Datei danach nicht gesperrt | bestanden |
| Lautstärke | linear von 0 bis 100 % (Abweichung < 1 %), Werte über 100 % begrenzt, Regler speichert | bestanden |
| Bedienfeld Töne | Auswahl, eigene Datei wählen und wechseln, Abbruch der Dateiwahl ändert nichts, Probehören spielt die gewählte Datei, Hinweis bei gelöschter Datei | bestanden |
| Speicherung | alle 5 Ereignisse und die Lautstärke aus der Datei neu geladen identisch, Oberfläche zeigt sie wieder an; 7 fehlerhafte oder ältere Dateien (Lautstärke 7 und −1, eigene ohne Pfad, unbekannter Klang, ohne Töne-Abschnitt, Ereignis null, Töne aus) korrekt | bestanden |
| Mikrofon-Auswahl | 6 Einträge mit Namen, Standard zuerst, jede Auswahl gespeichert; fehlendes Gerät → Hinweis, Einstellung bleibt | bestanden |
| Pegelanzeige | alle 6 Geräte liefern Daten (≈ 150 Puffer / 1,5 s); Pegel = unabhängige Rohmessung (z. B. 0,00257 = 0,00257); echtes Signal über VB-Audio Virtual Cable: RMS 0,102, Balken 0,83, „Das Mikrofon funktioniert“ | bestanden |
| Ungefragte Hinweise | Standard aus: Schließen-Hinweis, Fehler-Benachrichtigung, Overlay-Fehler bei ausgeschaltetem Overlay, Overlay im Ruhezustand, Abbruch-Ton. In der laufenden App: Schließen mit X → 0 Fenster, keine Hinweis-Blase | bestanden |
| Zweitstart | zweite Instanz endet (Exit 0), erstes Fenster kommt nach vorn | bestanden |
| Neustart | nach hartem Beenden; sofortiger Start mit `--minimized` (unsichtbar); reguläres Beenden Exit 0; Einstellungen nie überschrieben | bestanden |
| Protokoll | 6 Starts, 0 Fehler, 0 Warnungen | bestanden |
| Deinstallation | Exit 0; kein Programmordner, kein Programmeintrag, kein Autostart-Wert; Testordner gelöscht; echte Installation unverändert | bestanden |

## Gefundene und behobene Fehler

1. **Neustart direkt nach einem Absturz oder hartem Beenden tat nichts.** Die Einzelinstanz-Sperre war noch belegt, der neue Start beendete sich still. Jetzt wartet er bis zu 2 s und übernimmt die freie oder verwaiste Sperre (`App.xaml.cs`).
2. **Eigene WAV-Datei ließ sich nicht wechseln.** Ein erneutes Auswählen von „Eigene WAV-Datei“ löst kein Ereignis aus. Neu ist der Knopf „Datei …“ (`SoundSettingsPanel.cs`).
3. **Fehlende oder unlesbare eigene WAV-Datei ergab Stille.** Jetzt erklingt der Standardton „Sanft“, beim Probehören mit Hinweis (`FeedbackSounds.cs`).
4. Beim Beenden lief ein noch spielender Ton weiter, ohne dass das Ausgabegerät freigegeben wurde. Jetzt wird er vorher gestoppt.
5. Der „Doppelton“ war für Pause und Fortsetzen gleich. Der zweite Ton folgt jetzt der Richtung.
6. Der Pegelwert aus dem vorigen Test blieb beim nächsten Pegeltest kurz stehen. Er wird jetzt zurückgesetzt.

Fehler der Testwerkzeuge selbst, ohne Wirkung auf das Produkt: Klang im Test nach dem Schließen der Datei gelesen, Testordner für das Setup-Protokoll nicht angelegt, Protokollkopien überschrieben. Alle behoben.

## Nicht geprüft (bitte selbst, wenn gewünscht)

- Diktat mit echter Stimme: Alle Mikrofone waren während der Abnahme stumm. Die Pegelkette ist mit einem Testsignal geprüft.
- Klangempfinden der Töne (gemessen sind Pegel und Wiedergabe).
- Der Windows-Dateidialog „Datei …“ selbst. Die Verarbeitung der Auswahl ist geprüft.
- Installer mit Assistent und Rückfrage „Daten löschen“, Installation für alle Nutzer, Update über deine bestehende Installation.
- Klicks im Tray-Menü, Autostart-Eintrag in der Registry, Hotkeys in fremden Programmen, Overlay am Bildschirm, Spiele.

## Hinweise zum Testlauf

- Während der Abnahme erklangen etwa 30 kurze, leise Töne. Die Mikrofone wurden je 1,5 s geöffnet, ausgewertet wurde nur der Pegel, gespeichert wurde nichts.
- Ins virtuelle Kabel wurde 3 s lang ein 440-Hz-Ton gespielt.
- Deine laufende WhisperFlow-Installation (Version vom 20.12., 18:33) wurde weder beendet noch verändert.
