using System.Globalization;
using WhisperFlow.Bench;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length == 0)
{
    Console.WriteLine("""
        WhisperFlow.Bench <befehl>
          hw                                     Hardware und VRAM anzeigen
          download <modellId> <ordner> [--cancel-after-mb N]
          corpus <ordner> [--fragments]          Sprachsynthese-Korpus (SAPI/OneCore) erzeugen
          casing <modell.bin> <korpusordner> <ausgabe.csv> [--repeats N] [--variants a,b,..] [--noise-snr dB] [--filter präfix] [--cpu]
          rescore <messung.csv> <korpusordner> <ausgabe.csv>   vorhandene Messung neu bewerten
          context <modell.bin> <korpusordner> <ausgabe.txt>
          e2e <modell.bin> <korpusordner> <arbeitsordner>       ganze Diktierkette + VRAM/Zeiten (GPU und CPU)
          compare <modell.bin> <wav-ordner> <ausgabe.txt> [--lang de] [--repeats N]   echte Diktate: Varianten vergleichen
          probe <vulkan|cpu|cuda>                Backend-Probe (für Kindprozess)
        """);
    return 1;
}

try
{
    return args[0] switch
    {
        "hw" => Commands.Hardware(),
        "download" => await Commands.DownloadAsync(args[1..]),
        "corpus" => Corpus.Generate(args[1], args.Contains("--fragments")),
        "casing" => await CasingBench.RunAsync(args[1..]),
        "context" => await CasingBench.ContextLeakAsync(args[1..]),
        "rescore" => CasingBench.Rescore(args[1..]),
        "e2e" => await EndToEnd.RunAsync(args[1..]),
        "compare" => await VariantCompare.RunAsync(args[1..]),
        "probe" => Commands.Probe(args[1]),
        _ => throw new ArgumentException($"Unbekannter Befehl {args[0]}")
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FEHLER: {ex.GetType().Name}: {ex.Message}");
    return 2;
}
