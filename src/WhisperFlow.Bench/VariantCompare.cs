using System.Globalization;
using System.Text;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Bench;

/// <summary>
/// Für echte Diktate ohne Referenztext: Jede WAV-Datei wird mit allen Varianten mehrfach transkribiert.
/// Gemeldet wird, wo sich Ergebnisse NUR in der Groß-/Kleinschreibung unterscheiden – zwischen Wiederholungen
/// (Zufall im Dekodieren) und zwischen Varianten (Einfluss von Prompt, Fallback, Beam).
/// Läuft nur auf ausdrücklich freigegebenen Aufnahmen (WhisperFlow-Datenordner\audio).
/// </summary>
internal static class VariantCompare
{
    public static async Task<int> RunAsync(string[] args)
    {
        var model = args[0];
        var wavDir = args[1];
        var output = Path.GetFullPath(args[2]);
        var language = Option(args, "--lang") ?? "de";
        var repeats = int.Parse(Option(args, "--repeats") ?? "3", CultureInfo.InvariantCulture);
        var variants = (Option(args, "--variants") ?? "sohbet,prompt,nofb,prompt_nofb,beam5,prompt_beam5").Split(',');
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);

        using var engine = new WhisperEngine();
        var load = engine.Load(model, Path.GetFileNameWithoutExtension(model), useGpu: true);
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Modell {load.ModelId}, {load.Backend}, Sprache {language}, {repeats} Wiederholungen");
        int files = 0, casingOnlyRepeat = 0, casingOnlyVariant = 0;

        foreach (var wav in Directory.EnumerateFiles(wavDir, "*.wav").Order(StringComparer.Ordinal))
        {
            var (samples, rate) = WavFile.ReadMono(wav);
            if (rate != WavFile.WhisperSampleRate) continue;
            files++;
            sb.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"== {Path.GetFileName(wav)} ({samples.Length / 16000.0:0.0} s)");
            var firstPerVariant = new Dictionary<string, string>();
            foreach (var v in variants)
            {
                var texts = new List<string>();
                for (var r = 0; r < repeats; r++)
                {
                    texts.Add((await engine.TranscribeAsync(samples, CasingBench.Variants[v](language), CancellationToken.None)).RawText.Trim());
                }

                var distinct = texts.Distinct(StringComparer.Ordinal).ToList();
                var casingOnly = distinct.Count > 1 && texts.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
                if (casingOnly) casingOnlyRepeat++;
                sb.AppendLine(CultureInfo.InvariantCulture, $"{v,-13} {(distinct.Count == 1 ? "stabil" : casingOnly ? "WECHSELT NUR SCHREIBWEISE" : "wechselt")}: {texts[0]}");
                foreach (var other in distinct.Skip(1)) sb.AppendLine(CultureInfo.InvariantCulture, $"{"",-13} auch: {other}");
                firstPerVariant[v] = texts[0];
            }

            var baseText = firstPerVariant[variants[0]];
            foreach (var (v, t) in firstPerVariant.Skip(1))
            {
                if (!string.Equals(t, baseText, StringComparison.Ordinal) && string.Equals(t, baseText, StringComparison.OrdinalIgnoreCase))
                {
                    casingOnlyVariant++;
                    sb.AppendLine(CultureInfo.InvariantCulture, $"   -> {v} unterscheidet sich von {variants[0]} nur in der Schreibweise: {Diff(baseText, t)}");
                }
            }
        }

        sb.AppendLine().AppendLine(CultureInfo.InvariantCulture,
            $"ERGEBNIS: {files} Aufnahmen; Wiederholungen mit reinem Schreibweisen-Wechsel: {casingOnlyRepeat}; Varianten mit reinem Schreibweisen-Unterschied: {casingOnlyVariant}");
        File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
        Console.WriteLine(sb);
        return 0;
    }

    private static string Diff(string a, string b)
    {
        var wa = a.Split(' ');
        var wb = b.Split(' ');
        var parts = new List<string>();
        for (var i = 0; i < Math.Min(wa.Length, wb.Length); i++)
        {
            if (!string.Equals(wa[i], wb[i], StringComparison.Ordinal)) parts.Add($"„{wa[i]}“ ↔ „{wb[i]}“");
        }

        return string.Join(", ", parts);
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
