# Diagnose Groß-/Kleinschreibung (Phase C, 2026-12-20)

Gemessen mit synthetischer Windows-Sprache (Hedda, Katja, Stefan, Tolga, Zira), nicht mit Aufnahmen des Nutzers.
Werkzeug: `src/WhisperFlow.Bench` (`casing`, `context`, `rescore`, `e2e`, `compare`). Rohdaten lokal in `.local\bench\` (nicht im Repository).

## Ergebnis

| Messung | Modell | Echte Schreibfehler | Uneinheitliche Wiederholungen |
|---|---|---|---|
| 84 Aufnahmen DE/TR/EN, 9 Varianten × 3, sauber | large-v3-turbo (Vulkan) | 0 von ~5.800 Wörtern | 0 |
| DE mit Rauschen 15 dB / 5 dB | large-v3-turbo | 0 / 9 (alle „Feste“→„feste“, Hörfehler) | 0 |
| 72 Kurzdiktate (Chat-Bruchstücke), sauber und 10 dB | large-v3-turbo | 0 | 0 |
| CPU statt GPU | large-v3-turbo | 0 | 0 |
| „Nie entladen“: frisch geladen vs. nach 8 Diktaten vs. anderer Vorgänger | large-v3-turbo | 0 Abweichungen bei 36 Vergleichen | – |
| sauber / 10 dB | tiny | 0,4 % / 0,5 % (klein geschriebene Substantive und Satzanfänge) | 0 |

## Folgerungen

- Mit large-v3-turbo ist die Schreibweise in allen Bedingungen korrekt **und deterministisch**. „Nie entladen“ hat keinen Einfluss – passend zur Beobachtung, dass es das Problem nicht löste.
- Schreibfehler entstehen messbar bei **kleinen Modellen**; ein Stil-Prompt senkt sie bei tiny mit Rauschen von 2,3 % auf 0 % klein geschriebene Satzanfänge.
- Festgelegt in `DecodingPolicy`: Greedy, Temperatur-Fallback an, kein Beam; Stil-Prompt nur für tiny/base/small.
- Nicht reproduziert: das unregelmäßige Wechseln der alten App. Wahrscheinliche Ursachen, die nur mit echten Daten prüfbar sind: anderes Modell in der alten App (bitte nachsehen, welches eingestellt war), echte Sprechweise. Werkzeug dafür: `WhisperFlow.Bench compare <modell> <wav-ordner> <ausgabe>` auf freigegebenen WhisperFlow-Aufnahmen.

## Zeiten und Grafikspeicher (e2e, large-v3-turbo, RTX 4080)

- Laden: 0,7 s (Vulkan), 0,4 s (CPU). Belegung WhisperFlow: 1.551 MiB nach Laden, 11 MiB nach Entladen.
- 4 s Diktat → Text: ~220 ms auf GPU, ~5,3 s auf CPU. Pause mitten im Diktat: Audiolänge exakt erhalten.
