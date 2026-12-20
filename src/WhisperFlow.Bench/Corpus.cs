using System.Text.Json;

namespace WhisperFlow.Bench;

public sealed record CorpusItem(string Id, string Language, string Voice, int Rate, string Kind, string Text, string File);

/// <summary>
/// Synthetischer Sprachkorpus mit den Windows-Stimmen (SAPI, inkl. OneCore-Stimmen).
/// Die Texte sind frei erfunden und in korrekter Schreibweise – sie dienen als Referenz.
/// </summary>
internal static class Corpus
{
    public const string IndexFile = "corpus.json";

    // Kurz = Chat/Teams/Unterricht, Mittel = 2–3 Sätze, Lang = über 30 s (mehrere Whisper-Fenster)
    private static readonly (string Id, string Kind, string Text)[] German =
    [
        ("de-k01", "kurz", "Kannst du mir bitte die Unterlagen für das Meeting morgen schicken?"),
        ("de-k02", "kurz", "Ich bin gleich da, der Zug hat zehn Minuten Verspätung."),
        ("de-k03", "kurz", "Die Schüler sollen bis Freitag die Hausaufgaben im Heft abgeben."),
        ("de-k04", "kurz", "Danke für die schnelle Antwort, das hilft mir sehr."),
        ("de-k05", "kurz", "Wir treffen uns um drei Uhr vor dem Eingang der Bibliothek."),
        ("de-k06", "kurz", "Ja, passt. Ich rufe dich heute Abend an."),
        ("de-k07", "kurz", "Hast du das neue Update für die Software schon installiert?"),
        ("de-k08", "kurz", "Bitte denkt an die Einverständniserklärung für den Ausflug."),
        ("de-m01", "mittel", "Heute besprechen wir die Ergebnisse der letzten Klassenarbeit. Die meisten von euch haben die Aufgaben zur Bruchrechnung gut gelöst. Bei der Textaufgabe gab es aber noch einige Fehler."),
        ("de-m02", "mittel", "Hallo zusammen, ich habe die Präsentation für den Kunden fertig. Könnt ihr bis Mittwoch einen Blick auf die Folien werfen? Danach schicke ich alles an die Geschäftsleitung."),
        ("de-m03", "mittel", "Mein Computer startet seit gestern sehr langsam. Ich vermute, dass ein Programm im Hintergrund den Speicher belegt. Kannst du dir das am Nachmittag ansehen?"),
        ("de-l01", "lang", "Liebe Kolleginnen und Kollegen, ich möchte euch kurz über den Stand des Projekts informieren. In der vergangenen Woche haben wir die Planung für das neue Schuljahr abgeschlossen. Die Stundenpläne werden am Montag im Lehrerzimmer ausgehängt. Außerdem gibt es eine Änderung bei der Pausenaufsicht, weil zwei Kollegen im Urlaub sind. Bitte tragt euch bis Donnerstag in die Liste ein. Für die Fortbildung im Oktober suchen wir noch Teilnehmer, die Anmeldung läuft über das Sekretariat. Wenn ihr Fragen habt, meldet euch einfach bei mir. Vielen Dank für eure Unterstützung und eine gute Woche."),
        ("de-l02", "lang", "Die Geschichte der Stadt beginnt im Mittelalter, als Händler an der Kreuzung zweier Straßen einen Markt gründeten. Schon bald entstanden eine Kirche, ein Rathaus und eine Mauer zum Schutz der Bewohner. Im neunzehnten Jahrhundert brachte die Eisenbahn neue Fabriken und viele Arbeiter in die Region. Heute ist die Altstadt ein beliebtes Ziel für Touristen aus der ganzen Welt. Besonders bekannt sind die Brücke über den Fluss und das Museum am Marktplatz. Im Sommer finden dort regelmäßig Konzerte und Feste statt."),
    ];

    private static readonly (string Id, string Kind, string Text)[] Turkish =
    [
        ("tr-k01", "kurz", "Yarınki toplantı için belgeleri bana gönderebilir misin?"),
        ("tr-k02", "kurz", "Öğrenciler ödevlerini cuma gününe kadar teslim etmeli."),
        ("tr-m01", "mittel", "Merhaba arkadaşlar, sunumu bitirdim. Çarşamba gününe kadar slaytlara bakabilir misiniz? Sonra her şeyi müdürlüğe göndereceğim."),
    ];

    private static readonly (string Id, string Kind, string Text)[] English =
    [
        ("en-k01", "kurz", "Can you send me the documents for tomorrow's meeting?"),
        ("en-k02", "kurz", "I will be there in ten minutes, the train is late."),
        ("en-m01", "mittel", "Hello everyone, the presentation for the client is ready. Could you review the slides by Wednesday? After that I will send everything to the management."),
    ];

    // Bruchstücke wie in Chat/Teams: kurz, oft ohne vollständigen Satz – dort zeigt sich unsichere Groß-/Kleinschreibung am ehesten.
    private static readonly (string Id, string Kind, string Text)[] GermanFragments =
    [
        ("de-f01", "fragment", "Morgen früh passt mir gut."),
        ("de-f02", "fragment", "Komme gleich."),
        ("de-f03", "fragment", "Danke dir!"),
        ("de-f04", "fragment", "Neue Nachricht an Herrn Becker."),
        ("de-f05", "fragment", "Termin verschoben auf Dienstag."),
        ("de-f06", "fragment", "Die Unterlagen liegen im Lehrerzimmer."),
        ("de-f07", "fragment", "Okay, mache ich."),
        ("de-f08", "fragment", "Hausaufgaben Seite zwölf, Nummer drei."),
        ("de-f09", "fragment", "Kurze Frage zum Projekt."),
        ("de-f10", "fragment", "Sie können gern vorbeikommen."),
        ("de-f11", "fragment", "Wir sehen uns im Unterricht."),
        ("de-f12", "fragment", "Alles klar, bis später."),
    ];

    public static int Generate(string outputDir, bool fragments = false)
    {
        Directory.CreateDirectory(outputDir);
        var voices = SapiVoices.Load();
        Console.WriteLine("Stimmen: " + string.Join(", ", voices.Keys));
        var items = new List<CorpusItem>();

        void Add(IEnumerable<(string Id, string Kind, string Text)> texts, string lang, string[] voiceNames, int[] rates)
        {
            foreach (var (id, kind, text) in texts)
            {
                foreach (var voice in voiceNames.Where(voices.ContainsKey))
                {
                    foreach (var rate in rates)
                    {
                        var name = $"{id}_{voice}_r{rate}";
                        var file = $"{name}.wav";
                        SapiVoices.Speak(voices[voice], text, rate, Path.Combine(outputDir, file));
                        items.Add(new CorpusItem(name, lang, voice, rate, kind, text, file));
                        Console.WriteLine($"  {file}");
                    }
                }
            }
        }

        if (fragments)
        {
            Add(GermanFragments, "de", ["Hedda", "Katja", "Stefan"], [0, 2]);
        }
        else
        {
            Add(German, "de", ["Hedda", "Katja", "Stefan"], [0, 2]);
            Add(Turkish, "tr", ["Tolga"], [0]);
            Add(English, "en", ["Zira"], [0]);
        }

        File.WriteAllText(Path.Combine(outputDir, IndexFile), JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"{items.Count} Aufnahmen erzeugt.");
        return 0;
    }

    public static List<CorpusItem> Load(string dir) =>
        JsonSerializer.Deserialize<List<CorpusItem>>(File.ReadAllText(Path.Combine(dir, IndexFile)))!;
}

/// <summary>Windows-Sprachausgabe über SAPI-COM (spätgebunden). Schreibt 16 kHz/16 Bit/Mono.</summary>
internal static class SapiVoices
{
    private const int Saft16kHz16BitMono = 18;
    private const int SsfmCreateForWrite = 3;

    public static Dictionary<string, object> Load()
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices" })
        {
            dynamic cat = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpObjectTokenCategory")!)!;
            try
            {
                cat.SetId(category, false);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                continue;
            }

            dynamic tokens = cat.EnumerateTokens();
            for (var i = 0; i < (int)tokens.Count; i++)
            {
                dynamic token = tokens.Item(i);
                string desc = token.GetDescription();
                // "Microsoft Hedda - German (Germany)" / "Microsoft Zira Desktop - English (United States)"
                var name = desc.Replace("Microsoft ", "").Split(' ')[0];
                result.TryAdd(name, token);
            }
        }

        return result;
    }

    public static void Speak(object voiceToken, string text, int rate, string wavPath)
    {
        dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!;
        dynamic format = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpAudioFormat")!)!;
        dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!)!;
        format.Type = Saft16kHz16BitMono;
        stream.Format = format;
        stream.Open(Path.GetFullPath(wavPath), SsfmCreateForWrite, false);
        try
        {
            voice.Voice = (dynamic)voiceToken;
            voice.Rate = rate;
            voice.AudioOutputStream = stream;
            voice.Speak(text, 0);
        }
        finally
        {
            stream.Close();
        }
    }
}
