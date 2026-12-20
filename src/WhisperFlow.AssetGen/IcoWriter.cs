namespace WhisperFlow.AssetGen;

/// <summary>
/// Schreibt eine Windows-ICO-Datei mit PNG-komprimierten Einträgen (ab Windows Vista unterstützt).
/// Aufbau: ICONDIR (6 Byte), je Bild ICONDIRENTRY (16 Byte), danach die PNG-Daten.
/// </summary>
public static class IcoWriter
{
    public sealed record Entry(int Size, byte[] Png);

    public static byte[] Build(IReadOnlyList<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count is 0 or > ushort.MaxValue)
        {
            throw new ArgumentException("Eine ICO-Datei braucht mindestens ein Bild.", nameof(entries));
        }

        foreach (var e in entries)
        {
            if (e.Size is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(entries), $"Ungültige Größe {e.Size}.");
            if (!IsPng(e.Png)) throw new ArgumentException($"Eintrag {e.Size}px ist kein PNG.", nameof(entries));
        }

        var ordered = entries.OrderBy(e => e.Size).ToList();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        w.Write((ushort)0);              // reserviert
        w.Write((ushort)1);              // Typ 1 = Icon
        w.Write((ushort)ordered.Count);  // Anzahl

        var offset = 6 + 16 * ordered.Count;
        foreach (var e in ordered)
        {
            w.Write((byte)(e.Size >= 256 ? 0 : e.Size)); // Breite (0 = 256)
            w.Write((byte)(e.Size >= 256 ? 0 : e.Size)); // Höhe
            w.Write((byte)0);       // Palette
            w.Write((byte)0);       // reserviert
            w.Write((ushort)1);     // Farbebenen
            w.Write((ushort)32);    // Bit pro Pixel
            w.Write(e.Png.Length);  // Datenlänge
            w.Write(offset);        // Datenposition
            offset += e.Png.Length;
        }

        foreach (var e in ordered)
        {
            w.Write(e.Png);
        }

        w.Flush();
        return ms.ToArray();
    }

    public static bool IsPng(ReadOnlySpan<byte> data) =>
        data.Length >= 8 && data[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
}
