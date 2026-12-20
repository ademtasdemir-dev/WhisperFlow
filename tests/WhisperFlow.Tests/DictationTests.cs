using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Output;
using WhisperFlow.Core.Settings;
using WhisperFlow.Core.Text;
using WhisperFlow.Core.Transcription;

namespace WhisperFlow.Tests;

public class RecordingSessionTests
{
    [Fact]
    public async Task Pause_behaelt_Puffer_und_ignoriert_Audio_in_der_Pause()
    {
        var src = new FakeAudioSource();
        using var s = new RecordingSession(src);
        s.Start();
        src.FeedTone(1.0);
        await s.PauseAsync();
        Assert.Equal(RecordingState.Paused, s.State);
        Assert.False(src.Running); // Mikrofon wirklich aus

        src.FeedTone(2.0); // darf nicht in die Aufnahme
        s.Resume();
        Assert.True(src.Running);
        src.FeedTone(0.5);

        var audio = await s.StopAsync();
        Assert.Equal(16000 * 3 / 2, audio.Length);
        Assert.Equal(2, src.StartCount);
    }

    [Fact]
    public async Task Abbruch_verwirft_Audio()
    {
        var src = new FakeAudioSource();
        using var s = new RecordingSession(src);
        s.Start();
        src.FeedTone(1.0);
        await s.CancelAsync();
        Assert.Equal(RecordingState.Cancelled, s.State);
        Assert.Equal(TimeSpan.Zero, s.RecordedDuration);
    }

    [Fact]
    public async Task Resampling_von_48kHz_auf_16kHz()
    {
        var src = new FakeAudioSource();
        using var s = new RecordingSession(src);
        s.Start();
        for (var i = 0; i < 100; i++) src.FeedTone(0.01, 48000); // 100 Blöcke à 10 ms
        var audio = await s.StopAsync();
        Assert.InRange(audio.Length, 15500, 16100);
        Assert.InRange(RecordingSession.Rms(audio.AsSpan(2000, 10000)), 0.12f, 0.16f); // Sinus 0.2 → RMS ≈ 0.141
    }

    [Fact]
    public void Pegel_und_Sprachdauer_werden_gemessen()
    {
        var src = new FakeAudioSource();
        using var s = new RecordingSession(src) { VoiceThreshold = 0.05f };
        var levels = new List<float>();
        s.Level += levels.Add;
        s.Start();
        src.FeedTone(0.5, amplitude: 0.2f);
        src.Feed(new float[8000]);
        Assert.Equal(2, levels.Count);
        Assert.InRange(s.VoicedDuration.TotalSeconds, 0.49, 0.51);
        Assert.InRange(s.PeakLevel, 0.13f, 0.15f);
    }

    [Fact]
    public void Geraetefehler_wird_gemeldet()
    {
        var src = new FakeAudioSource();
        using var s = new RecordingSession(src);
        Exception? failed = null;
        s.Failed += e => failed = e;
        s.Start();
        src.FailDevice();
        Assert.IsType<IOException>(failed);
        Assert.Equal(RecordingState.Failed, s.State);
    }

    [Fact]
    public void ToMono_mittelt_Kanaele_und_liest_Float()
    {
        var format = NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        var bytes = new byte[16];
        BitConverter.GetBytes(0.5f).CopyTo(bytes, 0);
        BitConverter.GetBytes(-0.5f).CopyTo(bytes, 4);
        BitConverter.GetBytes(1.0f).CopyTo(bytes, 8);
        BitConverter.GetBytes(0.0f).CopyTo(bytes, 12);
        var mono = WasapiAudioSource.ToMono(bytes, 16, format);
        Assert.Equal([0f, 0.5f], mono);
    }
}

public class ModelManagerTests : IDisposable
{
    private readonly TestDirectory _dir = new();
    private readonly ModelStore _store;
    private readonly FakeSpeechEngine _engine = new();
    private readonly ManualTimeProvider _time = new();

    public ModelManagerTests()
    {
        _store = new ModelStore(_dir.Path);
        var tiny = ModelCatalog.Get("tiny");
        using var fs = File.Create(_store.PathFor(tiny));
        fs.SetLength(tiny.SizeBytes); // Platzhalter mit richtiger Größe
    }

    private ModelManager Create(ModelUnloadPolicy policy, int minutes = 10) =>
        new(_engine, _store, new ModelSettings { SelectedModelId = "tiny", UnloadPolicy = policy, UnloadAfterMinutes = minutes }, new FakeVram(), _time);

    private static float[] Audio => new float[16000];

    [Fact]
    public async Task Nie_entladen_entlaedt_auch_nach_Tagen_nicht()
    {
        using var m = Create(ModelUnloadPolicy.Never);
        await m.TranscribeAsync(Audio, new DecodingOptions(), CancellationToken.None);
        Assert.Equal(0, _time.ActiveTimers);
        Assert.Null(m.ScheduledUnloadAt);
        _time.Advance(TimeSpan.FromDays(30));
        await m.TranscribeAsync(Audio, new DecodingOptions(), CancellationToken.None);
        Assert.Equal(1, _engine.LoadCount);
        Assert.Equal(0, _engine.UnloadCount);
        Assert.Equal(ModelState.Loaded, m.Status.State);
    }

    [Fact]
    public async Task Nach_Leerlauf_entlaedt_genau_nach_der_Frist()
    {
        using var m = Create(ModelUnloadPolicy.AfterIdle, 10);
        await m.TranscribeAsync(Audio, new DecodingOptions(), CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(9));
        Assert.True(_engine.IsLoaded);

        // Neues Diktat startet die Frist neu.
        await m.TranscribeAsync(Audio, new DecodingOptions(), CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(9));
        Assert.True(_engine.IsLoaded);

        _time.Advance(TimeSpan.FromMinutes(1.1));
        await WaitUntil(() => !_engine.IsLoaded);
        Assert.Equal(1, _engine.UnloadCount);
        Assert.Equal(ModelState.Unloaded, m.Status.State);
    }

    [Fact]
    public async Task Nach_jedem_Diktat_entlaedt_sofort()
    {
        using var m = Create(ModelUnloadPolicy.AfterEachTranscription);
        await m.TranscribeAsync(Audio, new DecodingOptions(), CancellationToken.None);
        Assert.False(_engine.IsLoaded);
        Assert.Equal(1, _engine.UnloadCount);
    }

    [Fact]
    public async Task Wechsel_auf_Nie_entladen_stoppt_laufenden_Timer()
    {
        using var m = Create(ModelUnloadPolicy.AfterIdle, 5);
        await m.EnsureLoadedAsync();
        Assert.Equal(1, _time.ActiveTimers);
        m.UpdateSettings(new ModelSettings { SelectedModelId = "tiny", UnloadPolicy = ModelUnloadPolicy.Never, UnloadAfterMinutes = 5 });
        Assert.Equal(0, _time.ActiveTimers);
        _time.Advance(TimeSpan.FromHours(5));
        Assert.True(_engine.IsLoaded);
    }

    [Fact]
    public async Task Manuelles_Entladen_und_Status()
    {
        using var m = Create(ModelUnloadPolicy.Never);
        var states = new List<ModelState>();
        m.StatusChanged += (_, s) => states.Add(s.State);
        await m.EnsureLoadedAsync();
        Assert.Equal("Test-GPU", m.Status.Vram!.GpuName);
        await m.UnloadAsync("Knopf");
        Assert.Equal([ModelState.Loading, ModelState.Loaded, ModelState.Unloaded], states);
    }

    [Fact]
    public async Task Fehlendes_Modell_meldet_klaren_Fehler()
    {
        using var m = new ModelManager(_engine, _store, new ModelSettings { SelectedModelId = "large-v3" }, new FakeVram(), _time);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => m.EnsureLoadedAsync());
        Assert.Contains("nicht heruntergeladen", ex.Message);
        Assert.Equal(ModelState.NotInstalled, m.Status.State);
        Assert.False(await m.TryLoadAsync());
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    public void Dispose() => _dir.Dispose();
}

public class DictationControllerTests : IDisposable
{
    private readonly TestDirectory _dir = new();
    private readonly FakeAudioSource _src = new();
    private readonly FakeSpeechEngine _engine = new();
    private readonly FakeClipboard _clip = new();
    private readonly FakeKeyboard _kb = new();
    private readonly AppSettings _settings = new();
    private readonly AppDatabase _db;
    private readonly DictationController _c;
    private readonly ModelManager _models;

    public DictationControllerTests()
    {
        var store = new ModelStore(Path.Combine(_dir.Path, "models"));
        Directory.CreateDirectory(store.Directory);
        var tiny = ModelCatalog.Get("tiny");
        using (var fs = File.Create(store.PathFor(tiny))) fs.SetLength(tiny.SizeBytes);
        _settings.Models.SelectedModelId = "tiny";
        _settings.Models.UnloadPolicy = ModelUnloadPolicy.Never;
        _models = new ModelManager(_engine, store, _settings.Models, new FakeVram(), new ManualTimeProvider());
        _db = new AppDatabase(_dir.File("wf.db"));
        _db.Migrate();
        var inserter = new TextInserter(_clip, _kb) { Delay = (_, _) => Task.CompletedTask };
        var dictStore = new DictationStore(new RecordingRepository(_db), Path.Combine(_dir.Path, "audio"));
        _c = new DictationController(() => _src, _models, inserter, dictStore, () => _settings);
    }

    private async Task<DictationOutcome> RunUntilDone(Func<Task> action)
    {
        var tcs = new TaskCompletionSource<DictationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _c.Completed += (_, o) => tcs.TrySetResult(o);
        await action();
        return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Vollstaendiges_Diktat_wird_eingefuegt_und_gespeichert()
    {
        _clip.Content = [FakeClipboard.Text("vorher")];
        await _c.ToggleAsync();
        Assert.Equal(DictationState.Recording, _c.State);
        _src.FeedTone(1.0);

        var outcome = await RunUntilDone(() => _c.ToggleAsync());

        Assert.Equal(DictationOutcomeKind.Inserted, outcome.Kind);
        Assert.Equal(DictationState.Idle, _c.State);
        Assert.Equal(1, _kb.PasteCount);
        Assert.Equal("Hallo Welt. ", _clip.History.Single());
        Assert.Equal("vorher", _clip.GetText());
        Assert.Equal(StylePrompts.German, _engine.LastOptions!.Prompt); // tiny = kleines Modell: Stil-Prompt (Messergebnis)
        Assert.Equal("de", _engine.LastOptions.Language);

        var saved = new RecordingRepository(_db).Recent(5).Single();
        Assert.Equal("Hallo Welt.", saved.RawText);
        Assert.True(saved.Inserted);
        Assert.Single(Directory.GetFiles(Path.Combine(_dir.Path, "audio"), "*.wav"));
    }

    [Fact]
    public async Task Pause_und_Fortsetzen_behalten_den_Anfang()
    {
        await _c.ToggleAsync();
        _src.FeedTone(0.6);
        await _c.PauseResumeAsync();
        Assert.Equal(DictationState.Paused, _c.State);
        Assert.True(_c.IsApplicable(HotkeyAction.Cancel));
        _src.FeedTone(5.0); // in der Pause, wird ignoriert
        await _c.PauseResumeAsync();
        _src.FeedTone(0.4);
        var outcome = await RunUntilDone(() => _c.ToggleAsync());
        Assert.InRange(outcome.AudioDuration.TotalSeconds, 0.99, 1.01);
    }

    [Fact]
    public async Task Abbruch_fuegt_nichts_ein_und_speichert_nichts()
    {
        await _c.ToggleAsync();
        _src.FeedTone(1.0);
        var outcome = await RunUntilDone(() => _c.CancelAsync());
        Assert.Equal(DictationOutcomeKind.Cancelled, outcome.Kind);
        Assert.Equal(0, _kb.PasteCount);
        Assert.Empty(new RecordingRepository(_db).Recent(5));
        Assert.False(_c.IsApplicable(HotkeyAction.Cancel));
    }

    [Fact]
    public async Task Abbruch_waehrend_Verarbeitung()
    {
        _engine.Gate = new TaskCompletionSource();
        await _c.ToggleAsync();
        _src.FeedTone(1.0);
        var done = RunUntilDone(() => _c.ToggleAsync());
        for (var i = 0; i < 100 && _c.State != DictationState.Processing; i++) await Task.Delay(5);
        await _c.ToggleAsync(); // F9 während Verarbeitung: ignoriert
        await _c.CancelAsync();
        var outcome = await done;
        Assert.Equal(DictationOutcomeKind.Cancelled, outcome.Kind);
        Assert.Equal(0, _kb.PasteCount);
    }

    [Fact]
    public async Task Stille_wird_nicht_transkribiert()
    {
        await _c.ToggleAsync();
        _src.Feed(new float[16000]);
        var outcome = await RunUntilDone(() => _c.ToggleAsync());
        Assert.Equal(DictationOutcomeKind.NothingRecognized, outcome.Kind);
        Assert.Contains("Mikrofon", outcome.Message);
        Assert.Null(_engine.LastOptions);
    }

    [Fact]
    public async Task Zu_kurze_Aufnahme()
    {
        await _c.ToggleAsync();
        _src.FeedTone(0.1);
        var outcome = await RunUntilDone(() => _c.ToggleAsync());
        Assert.Equal(DictationOutcomeKind.NothingRecognized, outcome.Kind);
    }

    [Fact]
    public async Task Schnellnotiz_wird_als_Notiz_gespeichert_und_nicht_eingefuegt()
    {
        _engine.Text = "Milch kaufen.";
        await _c.ToggleAsync(DictationTarget.Note);
        _src.FeedTone(1.0);
        var outcome = await RunUntilDone(() => _c.ToggleAsync());
        Assert.Equal(DictationOutcomeKind.SavedAsNote, outcome.Kind);
        Assert.Equal(0, _kb.PasteCount);
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT body FROM notes";
        Assert.Equal("Milch kaufen.", cmd.ExecuteScalar());
    }

    [Fact]
    public async Task Verlauf_aus_speichert_nichts()
    {
        _settings.History.SaveHistory = false;
        await _c.ToggleAsync();
        _src.FeedTone(1.0);
        var outcome = await RunUntilDone(() => _c.ToggleAsync());
        Assert.Equal(DictationOutcomeKind.Inserted, outcome.Kind);
        Assert.Empty(new RecordingRepository(_db).Recent(5));
        Assert.NotNull(_c.LastOutcome!.FinalText);
    }

    [Fact]
    public async Task Fehlendes_Mikrofon_meldet_Fehler_und_bleibt_bereit()
    {
        _src.FailOnStart = true;
        var outcome = await RunUntilDone(() => _c.ToggleAsync());
        Assert.Equal(DictationOutcomeKind.Failed, outcome.Kind);
        Assert.Contains("Mikrofon", outcome.Message);
        Assert.Equal(DictationState.Idle, _c.State);
    }

    [Fact]
    public async Task Mikrofon_weg_waehrend_Aufnahme_verarbeitet_bisheriges_Audio()
    {
        await _c.ToggleAsync();
        _src.FeedTone(1.0);
        var outcome = await RunUntilDone(() => { _src.FailDevice(); return Task.CompletedTask; });
        Assert.Equal(DictationOutcomeKind.Inserted, outcome.Kind);
        Assert.Contains("getrennt", outcome.Message);
    }

    [Fact]
    public async Task Stille_Floskel_wird_bei_sprachfreiem_Audio_verworfen()
    {
        _engine.Text = "Vielen Dank.";
        _engine.NoSpeech = 0.9f;
        await _c.ToggleAsync();
        _src.FeedTone(1.0);
        var outcome = await RunUntilDone(() => _c.ToggleAsync());
        Assert.Equal(DictationOutcomeKind.NothingRecognized, outcome.Kind);
    }

    public void Dispose()
    {
        _c.Dispose();
        _models.Dispose();
        _dir.Dispose();
    }
}

public class DecodingPolicyTests
{
    [Theory]
    [InlineData("large-v3-turbo", "de", false)]
    [InlineData("large-v3", "de", false)]
    [InlineData("large-v3-turbo-q5_0", "tr", false)]
    [InlineData("tiny", "de", true)]
    [InlineData("small", "en", true)]
    [InlineData("small", "auto", false)]
    public void Stilprompt_nur_fuer_kleine_Modelle_mit_fester_Sprache(string model, string lang, bool prompt)
    {
        var s = new AppSettings();
        s.Models.SelectedModelId = model;
        s.Dictation.Language = lang;
        var o = DecodingPolicy.For(s);
        Assert.Equal(prompt, o.Prompt is not null);
        Assert.True(o.TemperatureFallback);
        Assert.Equal(0, o.BeamSize);
        Assert.Equal(lang, o.Language);
    }
}

public class TranscriptCleanerTests
{
    private static TranscriptionResult Result(string text, float noSpeech) =>
        new(text, [new TranscriptSegment(0, TimeSpan.Zero, TimeSpan.FromSeconds(1), text, "de", 0.9f, 0.5f, noSpeech)], "de", 1, "CPU");

    [Theory]
    [InlineData("  Hallo   Welt .  ", "Hallo Welt.")]
    [InlineData("[BLANK_AUDIO] Guten Morgen", "Guten Morgen")]
    [InlineData("(Musik) Test", "Test")]
    [InlineData("Die Firma iPhone und SAP AG", "Die Firma iPhone und SAP AG")]
    public void Clean_aendert_keine_Schreibweise(string raw, string expected) => Assert.Equal(expected, TranscriptCleaner.Clean(raw));

    [Fact]
    public void Echtes_Vielen_Dank_bleibt_erhalten() =>
        Assert.Equal("Vielen Dank.", TranscriptCleaner.CleanResult(Result("Vielen Dank.", 0.05f)));

    [Fact]
    public void Halluzination_bei_Stille_wird_entfernt() =>
        Assert.Equal(string.Empty, TranscriptCleaner.CleanResult(Result("Vielen Dank.", 0.8f)));

    [Fact]
    public void Normaler_Text_bei_hoher_NoSpeech_bleibt() =>
        Assert.Equal("Ich komme morgen.", TranscriptCleaner.CleanResult(Result("Ich komme morgen.", 0.8f)));
}
