using System.Diagnostics;
using System.Globalization;
using System.Text;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Diagnostics;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Bench;

/// <summary>Messreihen zur wechselnden Groß-/Kleinschreibung.</summary>
internal static class CasingBench
{
    public static readonly Dictionary<string, Func<string, DecodingOptions>> Variants = new()
    {
        // Wie die alte App: feste Sprache, kein Prompt, whisper.cpp-Standard (Greedy, Temperatur-Fallback an)
        ["sohbet"] = lang => new DecodingOptions { Language = lang },
        ["auto"] = _ => new DecodingOptions { Language = "auto" },
        ["prompt"] = lang => new DecodingOptions { Language = lang, Prompt = StylePrompts.For(lang) },
        ["nofb"] = lang => new DecodingOptions { Language = lang, TemperatureFallback = false },
        ["prompt_nofb"] = lang => new DecodingOptions { Language = lang, Prompt = StylePrompts.For(lang), TemperatureFallback = false },
        ["beam5"] = lang => new DecodingOptions { Language = lang, BeamSize = 5 },
        ["prompt_beam5"] = lang => new DecodingOptions { Language = lang, Prompt = StylePrompts.For(lang), BeamSize = 5 },
        ["prompt_carry"] = lang => new DecodingOptions { Language = lang, Prompt = StylePrompts.For(lang), CarryPrompt = true },
        ["nocontext"] = lang => new DecodingOptions { Language = lang, NoContext = true },
    };

    public static async Task<int> RunAsync(string[] args)
    {
        var model = args[0];
        var corpusDir = args[1];
        var output = args[2];
        var repeats = int.Parse(Option(args, "--repeats") ?? "3", CultureInfo.InvariantCulture);
        var variants = (Option(args, "--variants") ?? string.Join(',', Variants.Keys)).Split(',', StringSplitOptions.RemoveEmptyEntries);
        var noiseDb = Option(args, "--noise-snr") is { } n ? double.Parse(n, CultureInfo.InvariantCulture) : (double?)null;
        var filter = Option(args, "--filter");
        var cpu = args.Contains("--cpu");

        var items = Corpus.Load(corpusDir).Where(i => filter is null || i.Id.StartsWith(filter, StringComparison.Ordinal)).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using var engine = new WhisperEngine();
        var load = engine.Load(model, Path.GetFileNameWithoutExtension(model), useGpu: !cpu);
        Console.WriteLine($"Modell {load.ModelId}, Backend {load.Backend}, geladen in {load.LoadMs} ms {load.FallbackReason}");

        var rows = new List<Row>();
        var total = items.Count * variants.Length * repeats;
        var watch = Stopwatch.StartNew();

        foreach (var item in items)
        {
            var (samples, rate) = WavFile.ReadMono(Path.Combine(corpusDir, item.File));
            if (rate != WavFile.WhisperSampleRate) throw new InvalidDataException($"{item.File}: {rate} Hz");
            if (noiseDb is { } snr) samples = AddNoise(samples, snr, StableSeed(item.Id));

            foreach (var variant in variants)
            {
                var options = Variants[variant](item.Language);
                for (var r = 0; r < repeats; r++)
                {
                    var result = await engine.TranscribeAsync(samples, options, CancellationToken.None);
                    var minProb = result.Segments.Count == 0 ? 0 : result.Segments.Min(s => s.Probability);
                    rows.Add(new Row(item, variant, r, result.TranscriptionMs, result.RawText.Trim(), result.Segments.Count, minProb));
                }
            }

            Console.WriteLine($"  [{rows.Count}/{total}] {item.Id} ({watch.Elapsed.TotalMinutes:0.0} min)");
        }

        var header = $"Modell {load.ModelId}, Backend {load.Backend}, Wiederholungen {repeats}, Rauschen {(noiseDb is null ? "aus" : noiseDb.Value.ToString(CultureInfo.InvariantCulture) + " dB SNR")}, {items.Count} Aufnahmen";
        WriteOutputs(rows, noiseDb, header, output);
        return 0;
    }

    private sealed record Row(CorpusItem Item, string Variant, int Repeat, long Ms, string Text, int Segments, float MinProb);

    /// <summary>Bewertet eine vorhandene Messreihe (CSV) mit der aktuellen Auswertung neu, ohne erneut zu transkribieren.</summary>
    public static int Rescore(string[] args)
    {
        var input = args[0];
        var corpus = Corpus.Load(args[1]).ToDictionary(i => i.Id);
        var output = args[2];
        var lines = File.ReadAllLines(input, Encoding.UTF8).Skip(1).Where(l => l.Length > 0);
        var rows = new List<Row>();
        double? noise = null;
        foreach (var line in lines)
        {
            var quote = line.IndexOf('"');
            var fields = line[..quote].Split(';');
            var text = line[(quote + 1)..^1].Replace("\"\"", "\"");
            if (fields[5].Length > 0) noise = double.Parse(fields[5], CultureInfo.InvariantCulture);
            rows.Add(new Row(corpus[fields[0]], fields[6], int.Parse(fields[7], CultureInfo.InvariantCulture), long.Parse(fields[8], CultureInfo.InvariantCulture),
                text, int.Parse(fields[^3], CultureInfo.InvariantCulture), float.Parse(fields[^2], CultureInfo.InvariantCulture)));
        }

        WriteOutputs(rows, noise, $"Neu bewertet aus {Path.GetFileName(input)}, Rauschen {(noise is null ? "aus" : noise.Value.ToString(CultureInfo.InvariantCulture) + " dB SNR")}, {rows.Select(r => r.Item.Id).Distinct().Count()} Aufnahmen", output);
        return 0;
    }

    private static void WriteOutputs(List<Row> rows, double? noiseDb, string header, string output)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        var csv = new StringBuilder();
        csv.AppendLine("item;lang;voice;rate;kind;noise;variant;repeat;ms;ref_words;matched;wer;starts;starts_lower;cap_inner;cap_inner_lower;low_inner;low_inner_upper;punct_shifts;casing_errors;segments;min_seg_prob;text");
        var aggregate = new Dictionary<string, (int Matched, int Errors, int Starts, int StartsLower, int Cap, int CapLower, int Low, int LowUpper, int Shifts, int Ref, int WordErr, long Ms, int Runs)>();
        var distinct = new Dictionary<string, HashSet<string>>();

        foreach (var row in rows)
        {
            var item = row.Item;
            var rep = CasingAnalyzer.Compare(item.Text, row.Text);
            csv.AppendLine(string.Join(';', item.Id, item.Language, item.Voice, item.Rate, item.Kind, noiseDb?.ToString(CultureInfo.InvariantCulture) ?? "", row.Variant, row.Repeat,
                row.Ms, rep.ReferenceWords, rep.MatchedWords, rep.WordErrorRate.ToString("0.000", CultureInfo.InvariantCulture),
                rep.SentenceStarts, rep.SentenceStartsLower, rep.CapitalizedInner, rep.CapitalizedInnerLower, rep.LowercaseInner, rep.LowercaseInnerUpper, rep.PunctuationShifts,
                rep.CasingErrors, row.Segments, row.MinProb.ToString("0.000", CultureInfo.InvariantCulture), "\"" + row.Text.Replace("\"", "\"\"") + "\""));

            var key = $"{item.Language}|{row.Variant}";
            aggregate.TryGetValue(key, out var a);
            aggregate[key] = (a.Matched + rep.MatchedWords, a.Errors + rep.CasingErrors, a.Starts + rep.SentenceStarts, a.StartsLower + rep.SentenceStartsLower,
                a.Cap + rep.CapitalizedInner, a.CapLower + rep.CapitalizedInnerLower, a.Low + rep.LowercaseInner, a.LowUpper + rep.LowercaseInnerUpper, a.Shifts + rep.PunctuationShifts,
                a.Ref + rep.ReferenceWords, a.WordErr + (int)Math.Round(rep.WordErrorRate * rep.ReferenceWords), a.Ms + row.Ms, a.Runs + 1);

            var dk = $"{item.Language}|{row.Variant}|{item.Id}";
            if (!distinct.TryGetValue(dk, out var set)) distinct[dk] = set = [];
            set.Add(row.Text);
        }

        File.WriteAllText(output, csv.ToString(), new UTF8Encoding(true));

        var summary = new StringBuilder();
        summary.AppendLine(header);
        summary.AppendLine("Sprache|Variante | Schreibfehler/erkannte Wörter | Satzanfang klein | Großwort klein | Kleinwort groß | Satzzeichen-Verschiebung | WER (ohne Schreibweise) | Ø ms | uneinheitliche Wiederholungen");
        foreach (var (key, a) in aggregate.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var groups = distinct.Where(d => d.Key.StartsWith(key + "|", StringComparison.Ordinal)).ToList();
            var unstable = groups.Count(g => g.Value.Count > 1);
            summary.AppendLine(CultureInfo.InvariantCulture, $"{key,-16} | {a.Errors}/{a.Matched} = {Pct(a.Errors, a.Matched)} | {a.StartsLower}/{a.Starts} = {Pct(a.StartsLower, a.Starts)} | {a.CapLower}/{a.Cap} = {Pct(a.CapLower, a.Cap)} | {a.LowUpper}/{a.Low} = {Pct(a.LowUpper, a.Low)} | {a.Shifts} | {Pct(a.WordErr, a.Ref)} | {a.Ms / Math.Max(1, a.Runs)} | {unstable}/{groups.Count}");
        }

        File.WriteAllText(Path.ChangeExtension(output, ".summary.txt"), summary.ToString(), new UTF8Encoding(true));
        Console.WriteLine(summary);
    }

    private static int StableSeed(string s)
    {
        unchecked
        {
            var h = 17;
            foreach (var c in s) h = h * 31 + c;
            return h;
        }
    }

    /// <summary>
    /// Prüft, ob ein Diktat vom vorherigen Diktat oder von der Ladedauer des Modells („Nie entladen“) abhängt.
    /// Gleiche Aufnahme X: (1) frisch geladenes Modell, (2) nach vielen anderen Diktaten im selben geladenen Modell,
    /// (3) nach unterschiedlichen Vorgängern. Bei deterministischer Dekodierung müssen alle Texte identisch sein.
    /// </summary>
    public static async Task<int> ContextLeakAsync(string[] args)
    {
        var model = args[0];
        var corpusDir = args[1];
        var output = args[2];
        var items = Corpus.Load(corpusDir).Where(i => i.Language == "de" && i.Rate == 0).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        var targets = items.Where(i => i.Voice == "Katja").Take(6).ToList();
        var predecessors = items.Where(i => i.Voice == "Stefan").ToList();
        var sb = new StringBuilder();
        var differences = 0;
        var comparisons = 0;

        foreach (var (name, options) in new[] { ("sohbet (Fallback an)", new DecodingOptions { Language = "de" }), ("nofb (deterministisch)", new DecodingOptions { Language = "de", TemperatureFallback = false }) })
        {
            sb.AppendLine($"== Variante {name}");
            foreach (var target in targets)
            {
                var x = WavFile.ReadMono(Path.Combine(corpusDir, target.File)).Samples;
                var texts = new List<(string Condition, string Text)>();

                using (var fresh = new WhisperEngine())
                {
                    fresh.Load(model, "m", true);
                    texts.Add(("frisch geladen", (await fresh.TranscribeAsync(x, options, CancellationToken.None)).RawText.Trim()));
                }

                using (var kept = new WhisperEngine())
                {
                    kept.Load(model, "m", true);
                    foreach (var p in predecessors.Take(8))
                    {
                        await kept.TranscribeAsync(WavFile.ReadMono(Path.Combine(corpusDir, p.File)).Samples, options, CancellationToken.None);
                    }

                    texts.Add(("nach 8 anderen Diktaten, Modell durchgehend geladen", (await kept.TranscribeAsync(x, options, CancellationToken.None)).RawText.Trim()));
                    await kept.TranscribeAsync(WavFile.ReadMono(Path.Combine(corpusDir, predecessors[^1].File)).Samples, options, CancellationToken.None);
                    texts.Add(("direkt nach anderem Vorgänger", (await kept.TranscribeAsync(x, options, CancellationToken.None)).RawText.Trim()));
                }

                var reference = texts[0].Text;
                sb.AppendLine($"-- {target.Id}");
                foreach (var (condition, text) in texts)
                {
                    var same = text == reference;
                    comparisons++;
                    if (!same) differences++;
                    sb.AppendLine($"   {(same ? "gleich " : "ANDERS ")} {condition}: {text}");
                }
            }
        }

        sb.AppendLine($"ERGEBNIS: {differences} Abweichungen bei {comparisons} Vergleichen (inkl. Referenz).");
        File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
        Console.WriteLine(sb);
        return 0;
    }

    private static float[] AddNoise(float[] samples, double snrDb, int seed)
    {
        double sum = 0;
        var active = 0;
        foreach (var s in samples)
        {
            if (Math.Abs(s) > 0.01) { sum += s * s; active++; }
        }

        var signalRms = Math.Sqrt(sum / Math.Max(1, active));
        var noiseRms = signalRms / Math.Pow(10, snrDb / 20);
        var rng = new Random(seed);
        var result = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            // Gauß-Rauschen (Box-Muller)
            var g = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
            result[i] = (float)Math.Clamp(samples[i] + g * noiseRms, -1, 1);
        }

        return result;
    }

    private static string Pct(int a, int b) => b == 0 ? "–" : (100.0 * a / b).ToString("0.0", CultureInfo.InvariantCulture) + " %";

    private static string? Option(string[] args, string key)
    {
        var i = Array.IndexOf(args, key);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
