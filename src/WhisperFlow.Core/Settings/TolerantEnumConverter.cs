using System.Text.Json;
using System.Text.Json.Serialization;

namespace WhisperFlow.Core.Settings;

/// <summary>
/// Speichert Enums als lesbaren Text. Beim Lesen werden unbekannte Werte (z. B. aus einer neueren Version)
/// nicht als Fehler behandelt, sondern auf den ersten Enum-Wert gesetzt, damit eine einzelne Einstellung
/// nicht die ganze Datei unbrauchbar macht.
/// </summary>
public sealed class TolerantEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(TolerantEnumConverter<>).MakeGenericType(typeToConvert))!;
}

public sealed class TolerantEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    private static readonly bool IsFlags = typeof(T).IsDefined(typeof(FlagsAttribute), inherit: false);
    private static readonly long AllFlags = Enum.GetValues<T>().Aggregate(0L, (acc, v) => acc | Convert.ToInt64(v));

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var text = reader.GetString();
                if (!string.IsNullOrWhiteSpace(text)
                    && Enum.TryParse<T>(text.Trim(), ignoreCase: true, out var parsed)
                    && IsValid(parsed))
                {
                    return parsed;
                }

                return default;

            case JsonTokenType.Number when reader.TryGetInt64(out var number):
                var value = (T)Enum.ToObject(typeof(T), number);
                return IsValid(value) ? value : default;

            default:
                reader.Skip();
                return default;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());

    internal static bool IsValid(T value)
    {
        if (!IsFlags)
        {
            return Enum.IsDefined(value);
        }

        var bits = Convert.ToInt64(value);
        return (bits & ~AllFlags) == 0;
    }
}
