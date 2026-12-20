using System.Globalization;
using WhisperFlow.AssetGen;

// Aufruf: WhisperFlow.AssetGen <eingabe.svg> <ausgabeordner> [--name basisname] [--png 16,32,...] [--ico 16,24,...]
// Erzeugt <name>-<größe>.png und <name>.ico (PNG-Einträge).

int[] defaultPng = [16, 24, 32, 48, 64, 128, 256, 512, 1024];
int[] defaultIco = [16, 20, 24, 32, 40, 48, 64, 256];

if (args.Length < 2 || args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("WhisperFlow.AssetGen <eingabe.svg> <ausgabeordner> [--name basisname] [--png 16,32,...] [--ico 16,24,...]");
    return args.Length < 2 ? 1 : 0;
}

try
{
    var input = Path.GetFullPath(args[0]);
    var output = Path.GetFullPath(args[1]);
    var name = Option("--name") ?? Path.GetFileNameWithoutExtension(input);
    var pngSizes = ParseSizes(Option("--png")) ?? defaultPng;
    var icoSizes = ParseSizes(Option("--ico")) ?? defaultIco;

    Directory.CreateDirectory(output);
    using var rasterizer = new SvgRasterizer(input);

    var cache = new Dictionary<int, byte[]>();
    byte[] Render(int size) => cache.TryGetValue(size, out var png) ? png : cache[size] = rasterizer.RenderPng(size);

    foreach (var size in pngSizes.Distinct())
    {
        var file = Path.Combine(output, $"{name}-{size}.png");
        File.WriteAllBytes(file, Render(size));
        Console.WriteLine($"PNG  {file}");
    }

    if (icoSizes.Length > 0)
    {
        var ico = IcoWriter.Build(icoSizes.Distinct().Where(s => s <= 256).Select(s => new IcoWriter.Entry(s, Render(s))).ToList());
        var icoFile = Path.Combine(output, $"{name}.ico");
        File.WriteAllBytes(icoFile, ico);
        Console.WriteLine($"ICO  {icoFile}");
    }

    return 0;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or FormatException or OverflowException)
{
    Console.Error.WriteLine($"Fehler: {ex.Message}");
    return 2;
}

string? Option(string key)
{
    var i = Array.FindIndex(args, a => string.Equals(a, key, StringComparison.OrdinalIgnoreCase));
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static int[]? ParseSizes(string? value) =>
    value is null
        ? null
        : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
               .Select(s => int.Parse(s, CultureInfo.InvariantCulture))
               .ToArray();
