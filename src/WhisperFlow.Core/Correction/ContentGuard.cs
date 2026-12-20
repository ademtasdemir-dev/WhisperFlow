using System.Globalization;
using System.Text;

namespace WhisperFlow.Core.Correction;

public sealed record GuardVerdict(bool Accepted, string Reason, int ChangedWords, int TotalWords);

/// <summary>
/// Prüfregel für die LLM-Korrektur: Verwirft jedes Ergebnis, das den Inhalt verändert.
/// Erlaubt sind nur Änderungen an Schreibweise und Zeichensetzung sowie kleine grammatische Korrekturen
/// einzelner Wörter (Endungen wie „dem“→„den“). Nicht erlaubt: Wörter hinzufügen, weglassen, umstellen,
/// ersetzen, übersetzen, umformulieren.
/// </summary>
public static class ContentGuard
{
    public static GuardVerdict Check(string original, string candidate)
    {
        var a = Words(original);
        var b = Words(candidate);
        if (a.Count == 0) return new GuardVerdict(b.Count == 0, "leer", 0, 0);
        if (Math.Abs(a.Count - b.Count) > Math.Max(1, a.Count / 20))
        {
            return new GuardVerdict(false, $"Wortanzahl geändert ({a.Count} → {b.Count})", Math.Abs(a.Count - b.Count), a.Count);
        }

        // Ausrichtung (Levenshtein auf Wortebene), Kosten 0 wenn Wörter ähnlich genug
        var n = a.Count;
        var m = b.Count;
        var d = new int[n + 1, m + 1];
        for (var i = 0; i <= n; i++) d[i, 0] = i;
        for (var j = 0; j <= m; j++) d[0, j] = j;
        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }
        }

        // Rückverfolgen und geänderte Wörter beurteilen
        int x = n, y = m, changed = 0, inserted = 0, deleted = 0;
        var tooDifferent = new List<string>();
        while (x > 0 || y > 0)
        {
            if (x > 0 && y > 0 && d[x, y] == d[x - 1, y - 1] + (a[x - 1] == b[y - 1] ? 0 : 1))
            {
                if (a[x - 1] != b[y - 1])
                {
                    changed++;
                    if (!SmallEdit(a[x - 1], b[y - 1])) tooDifferent.Add($"{a[x - 1]}→{b[y - 1]}");
                }

                x--;
                y--;
            }
            else if (x > 0 && d[x, y] == d[x - 1, y] + 1)
            {
                deleted++;
                x--;
            }
            else
            {
                inserted++;
                y--;
            }
        }

        if (tooDifferent.Count > 0) return new GuardVerdict(false, $"Wörter ersetzt: {string.Join(", ", tooDifferent.Take(3))}", changed, n);
        if (inserted + deleted > Math.Max(1, n / 20)) return new GuardVerdict(false, $"{inserted} Wörter eingefügt, {deleted} entfernt", changed + inserted + deleted, n);
        if (changed > Math.Max(2, n / 5)) return new GuardVerdict(false, $"zu viele geänderte Wörter ({changed} von {n})", changed, n);
        return new GuardVerdict(true, changed + inserted + deleted == 0 ? "nur Schreibweise/Zeichensetzung" : $"{changed + inserted + deleted} kleine Wortkorrektur(en)", changed + inserted + deleted, n);
    }

    /// <summary>Kleine Änderung: gleiche Wortwurzel, höchstens 2 Zeichen Unterschied und mindestens 3 gemeinsame Anfangszeichen (bzw. Kurzwort mit 1 Zeichen Unterschied).</summary>
    private static bool SmallEdit(string a, string b)
    {
        var dist = CharDistance(a, b);
        if (Math.Min(a.Length, b.Length) <= 3) return dist <= 1 && a[0] == b[0];
        var prefix = 0;
        while (prefix < Math.Min(a.Length, b.Length) && a[prefix] == b[prefix]) prefix++;
        return dist <= 2 && prefix >= 3;
    }

    private static int CharDistance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++) cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }

        return prev[b.Length];
    }

    private static List<string> Words(string text)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLower(c, CultureInfo.InvariantCulture));
            else if (sb.Length > 0)
            {
                list.Add(sb.ToString());
                sb.Clear();
            }
        }

        if (sb.Length > 0) list.Add(sb.ToString());
        return list;
    }
}
