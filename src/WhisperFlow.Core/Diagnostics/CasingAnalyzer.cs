using System.Globalization;
using System.Text;

namespace WhisperFlow.Core.Diagnostics;

/// <summary>Ergebnis des Schreibweisen-Vergleichs eines Transkripts mit dem Referenztext.</summary>
public sealed record CasingReport(
    int ReferenceWords,
    int MatchedWords,
    int SentenceStarts,
    int SentenceStartsLower,
    int CapitalizedInner,
    int CapitalizedInnerLower,
    int LowercaseInner,
    int LowercaseInnerUpper,
    int WordErrors,
    int PunctuationShifts = 0)
{
    /// <summary>Wortfehlerrate ohne Beachtung der Schreibweise (Erkennungsqualität).</summary>
    public double WordErrorRate => ReferenceWords == 0 ? 0 : (double)WordErrors / ReferenceWords;

    /// <summary>Anzahl richtig erkannter Wörter mit falscher Schreibweise. Groß-/Kleinschreibung, die zur
    /// eigenen Zeichensetzung des Transkripts passt (Punkt statt Komma, danach groß), zählt nicht als Fehler,
    /// sondern als <see cref="PunctuationShifts"/>.</summary>
    public int CasingErrors => SentenceStartsLower + CapitalizedInnerLower + LowercaseInnerUpper;

    public double CasingErrorRate => MatchedWords == 0 ? 0 : (double)CasingErrors / MatchedWords;
}

/// <summary>
/// Vergleicht Wörter von Transkript und Referenz ohne Beachtung der Schreibweise (Levenshtein-Ausrichtung)
/// und zählt dann bei den übereinstimmenden Wörtern die Schreibweisenfehler getrennt nach
/// Satzanfang, großgeschriebenem Wort im Satz (z. B. deutsches Substantiv) und kleingeschriebenem Wort.
/// </summary>
public static class CasingAnalyzer
{
    private readonly record struct Token(string Text, bool SentenceStart);

    public static CasingReport Compare(string reference, string hypothesis)
    {
        var refTokens = Tokenize(reference);
        var hypTokens = Tokenize(hypothesis);
        var alignment = Align(refTokens, hypTokens);
        // Wörter, die in der Referenz auch mitten im Satz groß geschrieben sind (z. B. „Zug“, „Montag“).
        // Für Satzanfänge ohne Gegenstück im Satzinneren gilt: deutsche Funktionswörter klein, sonst groß.
        var refInnerUpper = new HashSet<string>(refTokens.Where(t => !t.SentenceStart && char.IsUpper(t.Text[0])).Select(Key));
        foreach (var t in refTokens.Where(t => t.SentenceStart && char.IsUpper(t.Text[0]) && !FunctionWords.Contains(Key(t)))) refInnerUpper.Add(Key(t));

        int matched = 0, starts = 0, startsLower = 0, capInner = 0, capInnerLower = 0, lowInner = 0, lowInnerUpper = 0, shifts = 0;
        foreach (var (r, h) in alignment)
        {
            if (r is not { } rt || h is not { } ht) continue;
            if (!string.Equals(rt.Text, ht.Text, StringComparison.OrdinalIgnoreCase)) continue;
            matched++;
            var refUpper = char.IsUpper(rt.Text[0]);
            var hypUpper = char.IsUpper(ht.Text[0]);
            if (rt.SentenceStart)
            {
                starts++;
                // Kleiner Satzanfang ist ein Fehler – außer das Transkript hat dort keinen Satz beendet (Komma statt Punkt)
                // und das Wort ist im Satzinneren üblicherweise klein.
                if (!hypUpper)
                {
                    if (ht.SentenceStart || refUpperInside(rt)) startsLower++;
                    else shifts++;
                }
            }
            else if (refUpper)
            {
                capInner++;
                if (!hypUpper) capInnerLower++;
            }
            else
            {
                lowInner++;
                if (hypUpper)
                {
                    if (ht.SentenceStart) shifts++; // Transkript beginnt hier einen neuen Satz: groß ist richtig
                    else lowInnerUpper++;
                }
                else if (ht.SentenceStart)
                {
                    startsLower++; // Satzanfang im Transkript kleingeschrieben
                }
            }
        }

        var errors = WordErrorsIgnoringCase(refTokens, hypTokens);
        return new CasingReport(refTokens.Count, matched, starts, startsLower, capInner, capInnerLower, lowInner, lowInnerUpper, errors, shifts);

        // Satzanfang-Wort der Referenz, das auch im Satzinneren groß wäre (Substantiv, Name): bleibt immer groß.
        bool refUpperInside(Token t) => refInnerUpper.Contains(Key(t));
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var sentenceStart = true;
        var sb = new StringBuilder();

        void Flush()
        {
            if (sb.Length == 0) return;
            tokens.Add(new Token(sb.ToString(), sentenceStart));
            sentenceStart = false;
            sb.Clear();
        }

        foreach (var c in text.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c) || c is '\'' or '’' or '-')
            {
                sb.Append(c);
                continue;
            }

            Flush();
            if (c is '.' or '!' or '?' or ':') sentenceStart = true;
        }

        Flush();
        // Bindestriche/Apostrophe am Rand entfernen, reine Ziffern behalten
        return tokens.Select(t => t with { Text = t.Text.Trim('-', '\'', '’') }).Where(t => t.Text.Length > 0 && char.IsLetterOrDigit(t.Text[0])).ToList();
    }

    // Häufige Wörter, die im Satzinneren klein geschrieben werden (DE/EN/TR), für die Einordnung von Satzanfängen.
    private static readonly HashSet<string> FunctionWords = new(StringComparer.Ordinal)
    {
        "der", "die", "das", "den", "dem", "des", "ein", "eine", "einen", "einem", "einer", "und", "oder", "aber", "doch",
        "ich", "du", "er", "es", "wir", "ihr", "sie", "man", "wenn", "weil", "dass", "ob", "als", "wie", "so", "dann", "da",
        "bitte", "danke", "in", "im", "am", "an", "auf", "für", "mit", "von", "zu", "zum", "zur", "bei", "nach", "vor", "außerdem",
        "auch", "noch", "nur", "schon", "hier", "dort", "heute", "morgen", "gestern", "kannst", "können", "kann", "wird", "werden",
        "ist", "sind", "war", "hat", "haben", "habe", "bin", "gibt", "liebe", "lieber", "hallo", "guten", "vielen",
        "the", "a", "an", "and", "but", "or", "we", "you", "it", "this", "that", "please", "thanks",
        "bu", "ve", "ama", "bir", "ben", "sen", "biz", "lütfen", "yarın", "bugün", "merhaba"
    };

    private static string Key(Token t) => t.Text.ToLower(CultureInfo.InvariantCulture);

    private static List<(Token? R, Token? H)> Align(List<Token> r, List<Token> h)
    {
        var n = r.Count;
        var m = h.Count;
        var d = new int[n + 1, m + 1];
        for (var i = 0; i <= n; i++) d[i, 0] = i;
        for (var j = 0; j <= m; j++) d[0, j] = j;
        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var cost = Key(r[i - 1]) == Key(h[j - 1]) ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        }

        var result = new List<(Token?, Token?)>();
        int a = n, b = m;
        while (a > 0 || b > 0)
        {
            if (a > 0 && b > 0 && d[a, b] == d[a - 1, b - 1] + (Key(r[a - 1]) == Key(h[b - 1]) ? 0 : 1))
            {
                result.Add((r[a - 1], h[b - 1]));
                a--;
                b--;
            }
            else if (a > 0 && d[a, b] == d[a - 1, b] + 1)
            {
                result.Add((r[a - 1], null));
                a--;
            }
            else
            {
                result.Add((null, h[b - 1]));
                b--;
            }
        }

        result.Reverse();
        return result;
    }

    private static int WordErrorsIgnoringCase(List<Token> r, List<Token> h)
    {
        var prev = new int[h.Count + 1];
        var cur = new int[h.Count + 1];
        for (var j = 0; j <= h.Count; j++) prev[j] = j;
        for (var i = 1; i <= r.Count; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= h.Count; j++)
            {
                var cost = Key(r[i - 1]) == Key(h[j - 1]) ? 0 : 1;
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
            }

            (prev, cur) = (cur, prev);
        }

        return prev[h.Count];
    }
}
