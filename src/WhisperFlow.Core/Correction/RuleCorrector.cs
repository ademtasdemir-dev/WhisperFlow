using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WhisperFlow.Core.Correction;

/// <summary>
/// Regel-Stufe der Korrektur: nur Schreibweise und Zeichensetzung, nie Wörter oder Inhalt.
/// Satzanfänge groß, Leerzeichen um Satzzeichen, englisches „i“ → „I“, optional Schlusspunkt.
/// Türkisch: „i“ wird am Satzanfang zu „İ“ (nicht „I“).
/// </summary>
public static partial class RuleCorrector
{
    public static string Apply(string text, string language, bool addFinalPeriod = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var culture = CultureFor(language);

        var t = MultiSpace().Replace(text.Trim(), " ");
        t = SpaceBeforePunct().Replace(t, "$1");
        // Fehlendes Leerzeichen nach Satzzeichen (nicht bei Zahlen wie 3,5 oder 10.30 und nicht in Adressen wie a.b.de)
        t = MissingSpaceAfterPunct().Replace(t, "$1 $2");
        t = DoublePunct().Replace(t, "$1");

        if (language.StartsWith("en", StringComparison.OrdinalIgnoreCase)) t = EnglishI().Replace(t, "I");

        var sb = new StringBuilder(t);
        var capitalizeNext = true;
        for (var i = 0; i < sb.Length; i++)
        {
            var c = sb[i];
            if (char.IsLetter(c))
            {
                if (capitalizeNext && char.IsLower(c) && !StartsUrlOrMail(sb, i))
                {
                    sb[i] = language.StartsWith("tr", StringComparison.OrdinalIgnoreCase) && c == 'i' ? 'İ' : char.ToUpper(c, culture);
                }

                capitalizeNext = false;
            }
            else if (char.IsDigit(c))
            {
                capitalizeNext = false;
            }
            else if (c is '.' or '!' or '?')
            {
                // „z. B.“, „usw.“ und Zahlen wie „3.“ sind keine Satzenden, wenn klein weitergeschrieben wird – Abkürzungen erkennen
                capitalizeNext = !IsAbbreviationEnd(sb, i) && (i + 1 >= sb.Length || sb[i + 1] == ' ' || sb[i + 1] == '\n');
            }
            else if (c == '\n')
            {
                capitalizeNext = true;
            }
        }

        t = sb.ToString();
        if (addFinalPeriod && t.Length > 0 && (char.IsLetterOrDigit(t[^1]) || t[^1] is '"' or '“' or ')') && WordCount(t) >= 3)
        {
            t += ".";
        }

        return t;
    }

    private static readonly string[] Abbreviations = ["z.B", "z. B", "u.a", "u. a", "bzw", "usw", "ca", "evtl", "ggf", "inkl", "vgl", "Nr", "Dr", "Hr", "Fr", "etc", "e.g", "i.e", "vs", "Mr", "Mrs", "Ms", "St"];

    private static bool IsAbbreviationEnd(StringBuilder sb, int dotIndex)
    {
        if (sb[dotIndex] != '.') return false;
        var start = dotIndex - 1;
        while (start >= 0 && sb[start] != ' ' && sb[start] != '\n') start--;
        var word = sb.ToString(start + 1, dotIndex - start - 1);
        if (word.Length == 0) return false;
        if (word.All(char.IsDigit)) return word.Length <= 2 && dotIndex + 2 < sb.Length && char.IsLower(sb[dotIndex + 2]); // „3. Mai“, aber „…um 3. Dann“
        if (word.Length == 1 && char.IsLetter(word[0])) return true; // Initialen „z.“, „B.“
        return Abbreviations.Any(a => word.EndsWith(a, StringComparison.OrdinalIgnoreCase));
    }

    private static bool StartsUrlOrMail(StringBuilder sb, int i)
    {
        var end = i;
        while (end < sb.Length && sb[end] != ' ') end++;
        var word = sb.ToString(i, end - i);
        return word.Contains('@') || word.StartsWith("www.", StringComparison.OrdinalIgnoreCase) || word.Contains("://", StringComparison.Ordinal);
    }

    public static int WordCount(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));

    public static CultureInfo CultureFor(string language) => language.ToLowerInvariant() switch
    {
        "tr" => CultureInfo.GetCultureInfo("tr-TR"),
        "en" => CultureInfo.GetCultureInfo("en-US"),
        _ => CultureInfo.GetCultureInfo("de-DE")
    };

    [GeneratedRegex(@"[ \t]+")]
    private static partial Regex MultiSpace();

    [GeneratedRegex(@"[ \t]+([,.!?;:])")]
    private static partial Regex SpaceBeforePunct();

    [GeneratedRegex(@"([,;!?])(\p{L})")]
    private static partial Regex MissingSpaceAfterPunct();

    [GeneratedRegex(@"([,;:])\1+")]
    private static partial Regex DoublePunct();

    [GeneratedRegex(@"(?<=^|[\s(""])i(?=[\s,.!?;:'’)]|$)")]
    private static partial Regex EnglishI();
}
