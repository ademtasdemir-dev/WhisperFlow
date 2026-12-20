using WhisperFlow.App.Runtime;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Text;
using WhisperFlow.Core.Transcription;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Dictation;
using WhisperFlow.Core.Models;
using WhisperFlow.Core.Output;
using WhisperFlow.Core.Settings;
using Xunit;

namespace WhisperFlow.Tests;

/// <summary>Töne am echten Diktat-Ablauf: welche Töne erklingen bei Start, Pause/Fortsetzen, Ende, Abbruch und Fehler.</summary>
public sealed class FeedbackSoundTests : IDisposable
{
    private readonly TestDirectory _dir = new();
    private readonly FakeAudioSource _src = new();
    private readonly FakeSpeechEngine _engine = new();
    private readonly AppSettings _settings = new();
    private readonly AppDatabase _db;
    private readonly DictationController _c;
    private readonly ModelManager _models;
    private readonly FeedbackSounds _sounds = new() { OutputOverride = _ => { } };
    private readonly List<SoundEvent> _played = [];

    public FeedbackSoundTests()
    {
        var store = new ModelStore(Path.Combine(_dir.Path, "models"));
        Directory.CreateDirectory(store.Directory);
        var tiny = ModelCatalog.Get("tiny");
        using (var fs = File.Create(store.PathFor(tiny))) fs.SetLength(tiny.SizeBytes);
        _settings.Models.SelectedModelId = "tiny";
        _settings.Models.UnloadPolicy = ModelUnloadPolicy.Never;
        var models = _models = new ModelManager(_engine, store, _settings.Models, new FakeVram(), new ManualTimeProvider());
        _db = new AppDatabase(_dir.File("wf.db"));
        _db.Migrate();
        var inserter = new TextInserter(new FakeClipboard(), new FakeKeyboard()) { Delay = (_, _) => Task.CompletedTask };
        _c = new DictationController(() => _src, models, inserter, new DictationStore(new RecordingRepository(_db), Path.Combine(_dir.Path, "audio")), () => _settings);
        // gleiche Verdrahtung wie DictationRuntime
        _c.StatusChanged += (_, s) => _sounds.OnStatus(s, _settings.General);
        _c.Completed += (_, o) => _sounds.OnOutcome(o, _settings.General);
        _sounds.Played += e => { lock (_played) _played.Add(e); };
    }

    private async Task<DictationOutcome> Finish(Func<Task> action)
    {
        var tcs = new TaskCompletionSource<DictationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _c.Completed += (_, o) => tcs.TrySetResult(o);
        await action();
        return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private string Played()
    {
        lock (_played) return string.Join(",", _played);
    }

    [Fact]
    public async Task Diktat_mit_Pause_spielt_Start_Pause_Fortsetzen_Ende()
    {
        await _c.ToggleAsync();
        _src.FeedTone(0.5);
        await _c.PauseResumeAsync();
        await _c.PauseResumeAsync();
        _src.FeedTone(0.5);
        var o = await Finish(() => _c.ToggleAsync());
        Assert.Equal(DictationOutcomeKind.Inserted, o.Kind);
        Assert.Equal("Start,Pause,Pause,Stop", Played());
    }

    [Fact]
    public async Task Abbruch_ist_standardmaessig_still_und_einschaltbar()
    {
        await _c.ToggleAsync();
        _src.FeedTone(0.5);
        await Finish(() => _c.CancelAsync());
        Assert.Equal("Start", Played());

        _settings.General.Sounds.Cancel.Enabled = true;
        await _c.ToggleAsync();
        _src.FeedTone(0.5);
        await Finish(() => _c.CancelAsync());
        Assert.Equal("Start,Start,Cancel", Played());
    }

    [Fact]
    public async Task Fehler_beim_Erkennen_spielt_Fehlerton()
    {
        _engine.Fail = new InvalidOperationException("Testfehler");
        await _c.ToggleAsync();
        _src.FeedTone(0.5);
        var o = await Finish(() => _c.ToggleAsync());
        Assert.Equal(DictationOutcomeKind.Failed, o.Kind);
        Assert.Equal("Start,Stop,Error", Played());
    }

    [Fact]
    public async Task Hauptschalter_und_Einzelschalter_werden_live_beachtet()
    {
        _settings.General.Sounds.Start.Enabled = false;
        await _c.ToggleAsync();
        _src.FeedTone(0.5);
        _settings.General.PlayFeedbackSounds = false;
        await Finish(() => _c.ToggleAsync());
        Assert.Equal("", Played());
    }

    [Fact]
    public void Lautstaerke_skaliert_linear_und_eigene_Datei_ersetzt_fehlende_durch_Standardton()
    {
        static float Peak(NAudio.Wave.ISampleProvider p)
        {
            var buf = new float[200000];
            var n = p.Read(buf, 0, buf.Length);
            return buf.AsSpan(0, n).ToArray().Max(Math.Abs);
        }

        var full = Peak(FeedbackSounds.BuildSource(SoundEvent.Start, new SoundEventSettings(), 1.0, false, out _, out _));
        var third = Peak(FeedbackSounds.BuildSource(SoundEvent.Start, new SoundEventSettings(), 0.3, false, out _, out _));
        Assert.InRange(third / full, 0.299, 0.301);
        Assert.InRange(full, 0.02f, 0.25f);

        var missing = new SoundEventSettings { Sound = SoundChoice.Custom, CustomFile = Path.Combine(_dir.Path, "fehlt.wav") };
        var src = FeedbackSounds.BuildSource(SoundEvent.Start, missing, 1.0, false, out var file, out var note);
        Assert.Null(file);
        Assert.Contains("nicht gefunden", note);
        Assert.True(Peak(src) > 0.02f);
    }

    public void Dispose()
    {
        _sounds.Dispose();
        _c.Dispose();
        _models.Dispose();
        _dir.Dispose();
    }
}
