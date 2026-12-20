using System.Buffers.Binary;
using System.Text;

namespace WhisperFlow.Core.Audio;

/// <summary>Einfaches Lesen/Schreiben von PCM-WAV (16 Bit). Whisper erwartet 16 kHz Mono als float.</summary>
public static class WavFile
{
    public const int WhisperSampleRate = 16_000;

    public static void WriteMono16(string path, ReadOnlySpan<float> samples, int sampleRate = WhisperSampleRate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        WriteMono16(fs, samples, sampleRate);
    }

    public static void WriteMono16(Stream stream, ReadOnlySpan<float> samples, int sampleRate = WhisperSampleRate)
    {
        var dataBytes = samples.Length * 2;
        Span<byte> header = stackalloc byte[44];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], 36 + dataBytes);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
        Encoding.ASCII.GetBytes("data").CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], dataBytes);
        stream.Write(header);

        var buffer = new byte[Math.Min(dataBytes, 64 * 1024)];
        var pos = 0;
        while (pos < samples.Length)
        {
            var n = Math.Min(buffer.Length / 2, samples.Length - pos);
            for (var i = 0; i < n; i++)
            {
                var v = (short)Math.Clamp(MathF.Round(samples[pos + i] * 32767f), -32768f, 32767f);
                BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(i * 2), v);
            }

            stream.Write(buffer, 0, n * 2);
            pos += n;
        }
    }

    /// <summary>Liest 16-Bit-PCM (Mono oder Stereo, beliebige Rate) und liefert Mono-float samt Rate.</summary>
    public static (float[] Samples, int SampleRate) ReadMono(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 44 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF" || Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE")
        {
            throw new InvalidDataException("Keine WAV-Datei.");
        }

        int channels = 0, rate = 0, bits = 0, offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, offset, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 4));
            var body = offset + 8;
            if (id == "fmt ")
            {
                var format = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(body));
                channels = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(body + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(body + 14));
                if (format != 1 || bits != 16) throw new InvalidDataException("Nur 16-Bit-PCM wird unterstützt.");
            }
            else if (id == "data")
            {
                if (channels == 0) throw new InvalidDataException("fmt-Block fehlt.");
                var length = Math.Min(size, bytes.Length - body);
                var frames = length / (2 * channels);
                var result = new float[frames];
                for (var f = 0; f < frames; f++)
                {
                    float sum = 0;
                    for (var c = 0; c < channels; c++)
                    {
                        sum += BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(body + (f * channels + c) * 2)) / 32768f;
                    }

                    result[f] = sum / channels;
                }

                return (result, rate);
            }

            offset = body + size + (size & 1);
        }

        throw new InvalidDataException("data-Block fehlt.");
    }
}
