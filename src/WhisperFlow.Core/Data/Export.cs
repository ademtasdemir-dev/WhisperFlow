using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WhisperFlow.Core.Data;

public enum ExportFormat { Text, Markdown, Json }

/// <summary>Export von Aufnahmen und Notizen. Rohtext wird immer mit ausgegeben, wenn er vom Endtext abweicht.</summary>
public static class Export
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static string Recordings(IEnumerable<RecordingDetail> items, ExportFormat format)
    {
        var list = items.ToList();
        if (format == ExportFormat.Json)
        {
            return JsonSerializer.Serialize(list.Select(r => new
            {
                r.Id,
                Created = r.CreatedUtc,
                r.Title,
                Text = r.FinalText,
                Raw = r.RawText,
                Corrected = r.CorrectedText,
                r.Language,
                Model = r.ModelId,
                Mode = r.ProcessingMode,
                AudioSeconds = r.AudioDurationMs / 1000.0,
                r.Favorite
            }), new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }

        var sb = new StringBuilder();
        foreach (var r in list)
        {
            var when = r.CreatedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", German);
            var head = string.IsNullOrWhiteSpace(r.Title) ? when : $"{r.Title} ({when})";
            if (format == ExportFormat.Markdown)
            {
                sb.AppendLine($"## {head}").AppendLine();
                sb.AppendLine(r.FinalText).AppendLine();
                if (r.RawText != r.FinalText) sb.AppendLine($"> Rohtext: {r.RawText}").AppendLine();
            }
            else
            {
                sb.AppendLine(head).AppendLine(r.FinalText);
                if (r.RawText != r.FinalText) sb.AppendLine($"[Rohtext] {r.RawText}");
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    public static string Notes(IEnumerable<Note> items, ExportFormat format)
    {
        var list = items.ToList();
        if (format == ExportFormat.Json)
        {
            return JsonSerializer.Serialize(list.Select(n => new { n.Id, Created = n.CreatedUtc, Updated = n.UpdatedUtc, n.Title, n.Body, n.Favorite }),
                new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }

        var sb = new StringBuilder();
        foreach (var n in list)
        {
            var title = string.IsNullOrWhiteSpace(n.Title) ? "Notiz" : n.Title;
            if (format == ExportFormat.Markdown) sb.AppendLine($"## {title}").AppendLine().AppendLine(n.Body).AppendLine();
            else sb.AppendLine(title).AppendLine(n.Body).AppendLine();
        }

        return sb.ToString();
    }

    public static ExportFormat FromExtension(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".md" => ExportFormat.Markdown,
        ".json" => ExportFormat.Json,
        _ => ExportFormat.Text
    };
}
