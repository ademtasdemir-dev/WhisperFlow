using System.Buffers.Binary;
using WhisperFlow.AssetGen;

namespace WhisperFlow.Tests;

public sealed class AssetGenTests : IDisposable
{
    private const string SampleSvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" width="64" height="64">
          <rect x="4" y="4" width="56" height="56" rx="12" fill="#0B1B13"/>
          <path d="M16 22 L24 44 L32 28 L40 44 L48 22" fill="none" stroke="#B7F500" stroke-width="5" stroke-linecap="round" stroke-linejoin="round"/>
        </svg>
        """;

    private readonly TestDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    [Theory]
    [InlineData(16)]
    [InlineData(48)]
    [InlineData(256)]
    public void Rasterizer_ProducesPngOfRequestedSize(int size)
    {
        var svg = _dir.File("logo.svg");
        File.WriteAllText(svg, SampleSvg);
        using var r = new SvgRasterizer(svg);

        var png = r.RenderPng(size);

        Assert.True(IcoWriter.IsPng(png));
        // PNG-IHDR: Breite/Höhe big-endian ab Byte 16
        Assert.Equal(size, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(size, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
    }

    [Fact]
    public void IcoWriter_WritesValidHeaderAndDirectory()
    {
        var svg = _dir.File("logo.svg");
        File.WriteAllText(svg, SampleSvg);
        using var r = new SvgRasterizer(svg);
        int[] sizes = [256, 16, 32, 48];

        var ico = IcoWriter.Build(sizes.Select(s => new IcoWriter.Entry(s, r.RenderPng(s))).ToList());

        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(0)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(2)));
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4)));

        int[] expectedOrder = [16, 32, 48, 256];
        var expectedOffset = 6 + 16 * 4;
        for (var i = 0; i < 4; i++)
        {
            var entry = ico.AsSpan(6 + 16 * i, 16);
            Assert.Equal(expectedOrder[i] == 256 ? 0 : expectedOrder[i], entry[0]);
            Assert.Equal(32, BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]));
            var length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
            var offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            Assert.Equal(expectedOffset, offset);
            Assert.True(IcoWriter.IsPng(ico.AsSpan(offset, length)));
            expectedOffset += length;
        }

        Assert.Equal(ico.Length, expectedOffset);
    }

    [Fact]
    public void IcoWriter_RejectsInvalidInput()
    {
        Assert.Throws<ArgumentException>(() => IcoWriter.Build([]));
        Assert.Throws<ArgumentException>(() => IcoWriter.Build([new IcoWriter.Entry(16, [1, 2, 3])]));
        Assert.Throws<ArgumentOutOfRangeException>(() => IcoWriter.Build([new IcoWriter.Entry(512, new byte[16])]));
    }

    [Fact]
    public void Rasterizer_RejectsMissingFile()
    {
        Assert.Throws<FileNotFoundException>(() => new SvgRasterizer(_dir.File("fehlt.svg")));
    }

    [Fact]
    public void RenderedImage_IsNotEmpty()
    {
        var svg = _dir.File("logo.svg");
        File.WriteAllText(svg, SampleSvg);
        using var r = new SvgRasterizer(svg);
        var png = r.RenderPng(64);
        // Ein leeres 64er-PNG wäre wenige hundert Byte groß
        Assert.True(png.Length > 500, $"PNG nur {png.Length} Byte");
    }
}
