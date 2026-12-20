namespace WhisperFlow.Core.Models;

/// <summary>Ein herunterladbares Whisper-Modell (ggml-Format für whisper.cpp).</summary>
/// <param name="Id">Stabile Kennung, wird in den Einstellungen gespeichert.</param>
/// <param name="SizeBytes">Exakte Dateigröße laut HuggingFace-LFS-Metadaten.</param>
/// <param name="Sha256">SHA-256 laut HuggingFace-LFS-Metadaten (Kleinbuchstaben, hex).</param>
/// <param name="RequiredMemoryBytes">Geschätzter Speicherbedarf beim Rechnen (Modell + Puffer), für VRAM bzw. RAM.</param>
public sealed record ModelEntry(
    string Id,
    string DisplayName,
    string FileName,
    long SizeBytes,
    string Sha256,
    long RequiredMemoryBytes,
    int QualityRank,
    string Description)
{
    public Uri DownloadUri => new($"{ModelCatalog.BaseUrl}{FileName}");
}

/// <summary>
/// Feste Modellliste. Größen und Prüfsummen wurden am 2026-12-20 aus
/// https://huggingface.co/api/models/ggerganov/whisper.cpp/tree/main ermittelt.
/// </summary>
public static class ModelCatalog
{
    public const string BaseUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

    private const long MiB = 1024L * 1024;

    public const string Tiny = "tiny";
    public const string Base = "base";
    public const string Small = "small";
    public const string LargeV3TurboQ5 = "large-v3-turbo-q5_0";
    public const string LargeV3Turbo = "large-v3-turbo";
    public const string LargeV3Q5 = "large-v3-q5_0";
    public const string LargeV3 = "large-v3";

    public static IReadOnlyList<ModelEntry> All { get; } =
    [
        new(Tiny, "Tiny", "ggml-tiny.bin", 77_691_713,
            "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21", 400 * MiB, 1,
            "Sehr klein und schnell, deutlich ungenauer. Für Tests und sehr schwache PCs."),
        new(Base, "Base", "ggml-base.bin", 147_951_465,
            "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe", 520 * MiB, 2,
            "Klein und schnell auf jeder CPU, für einfache Diktate."),
        new(Small, "Small", "ggml-small.bin", 487_601_967,
            "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b", 1_000 * MiB, 3,
            "Guter Kompromiss für PCs ohne Grafikkarte."),
        new(LargeV3TurboQ5, "Large V3 Turbo (komprimiert)", "ggml-large-v3-turbo-q5_0.bin", 574_041_195,
            "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2", 1_300 * MiB, 4,
            "Fast so genau wie Turbo, braucht weniger Speicher. Für kleinere Grafikkarten und starke CPUs."),
        new(LargeV3Turbo, "Large V3 Turbo", "ggml-large-v3-turbo.bin", 1_624_555_275,
            "1fc70f774d38eb169993ac391eea357ef47c88757ef72ee5943879b7e8e2bc69", 2_400 * MiB, 5,
            "Sehr genau und schnell. Empfehlung für Grafikkarten ab 6 GB."),
        new(LargeV3Q5, "Large V3 (komprimiert)", "ggml-large-v3-q5_0.bin", 1_081_140_203,
            "d75795ecff3f83b5faa89d1900604ad8c780abd5739fae406de19f23ecd98ad1", 2_000 * MiB, 5,
            "Höchste Genauigkeit mit weniger Speicher, langsamer als Turbo."),
        new(LargeV3, "Large V3", "ggml-large-v3.bin", 3_095_033_483,
            "64d182b440b98d5203c4f9bd541544d84c605196c4f7b845dfa11fb23594d1e2", 4_200 * MiB, 6,
            "Maximale Präzision, deutlich langsamer als Turbo. Für Grafikkarten ab 10 GB."),
    ];

    public static ModelEntry? Find(string? id) =>
        All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    public static ModelEntry Get(string id) =>
        Find(id) ?? throw new KeyNotFoundException($"Unbekanntes Modell: {id}");

    public static ModelEntry? FindBySha256(string sha256) =>
        All.FirstOrDefault(m => string.Equals(m.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
}
