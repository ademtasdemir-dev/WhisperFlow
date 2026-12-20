using System.Diagnostics;
using System.Text;
using WhisperFlow.Core.Logging;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace WhisperFlow.Core.Transcription;

/// <summary>
/// Whisper über Whisper.net. Je Transkription wird ein neuer Prozessor (eigener whisper-Zustand) erzeugt,
/// damit kein Text eines früheren Diktats als Kontext in das nächste einfließt.
/// </summary>
public sealed class WhisperEngine : ISpeechEngine
{
    private const string Category = "Whisper";
    private static readonly object RuntimeGate = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogger _log;
    private WhisperFactory? _factory;
    private bool _disposed;

    public WhisperEngine(ILogger? logger = null)
    {
        _log = logger ?? NullLogger.Instance;
    }

    public bool IsLoaded => _factory is not null;

    public EngineLoadInfo? Current { get; private set; }

    public EngineLoadInfo Load(string modelPath, string modelId, bool useGpu)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException("Die Modelldatei wurde nicht gefunden.", modelPath);
        }

        _gate.Wait();
        try
        {
            UnloadCore();
            var watch = Stopwatch.StartNew();
            string? fallback = null;

            lock (RuntimeGate)
            {
                // Reihenfolge wirkt nur beim ersten Laden der nativen Bibliothek im Prozess.
                if (RuntimeOptions.LoadedLibrary is null)
                {
                    RuntimeOptions.RuntimeLibraryOrder = useGpu
                        ? [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu]
                        : [RuntimeLibrary.Cpu, RuntimeLibrary.Vulkan];
                }
            }

            var gpu = useGpu;
            try
            {
                _factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseGpu = gpu, UseFlashAttention = gpu });
            }
            catch (Exception ex) when (gpu && ex is not OutOfMemoryException)
            {
                fallback = $"GPU nicht nutzbar ({ex.Message}), Rückfall auf CPU.";
                _log.Warn(Category, fallback, ex);
                gpu = false;
                _factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseGpu = false, UseFlashAttention = false });
            }

            var library = RuntimeOptions.LoadedLibrary;
            var usesGpu = gpu && library is RuntimeLibrary.Vulkan or RuntimeLibrary.Cuda or RuntimeLibrary.Cuda12;
            if (useGpu && !usesGpu && fallback is null)
            {
                fallback = $"GPU-Laufzeit nicht verfügbar (geladen: {library}), es rechnet die CPU.";
            }

            var backend = usesGpu ? $"{library} (GPU)" : "CPU";
            Current = new EngineLoadInfo(modelId, backend, usesGpu, watch.ElapsedMilliseconds, fallback);
            _log.Info(Category, $"Modell {modelId} geladen in {watch.ElapsedMilliseconds} ms, Backend {backend}.");
            return Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Unload()
    {
        _gate.Wait();
        try
        {
            UnloadCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void UnloadCore()
    {
        if (_factory is null) return;
        _factory.Dispose();
        _factory = null;
        _log.Info(Category, $"Modell {Current?.ModelId} entladen.");
        Current = null;
    }

    public async Task<TranscriptionResult> TranscribeAsync(float[] samples16kMono, DecodingOptions options, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var factory = _factory ?? throw new InvalidOperationException("Es ist kein Modell geladen.");
            var watch = Stopwatch.StartNew();
            var builder = factory.CreateBuilder().WithProbabilities();

            var language = string.IsNullOrWhiteSpace(options.Language) ? "auto" : options.Language.Trim().ToLowerInvariant();
            builder = language == "auto" ? builder.WithLanguageDetection() : builder.WithLanguage(language);

            var threads = options.Threads > 0 ? options.Threads : Math.Clamp(Environment.ProcessorCount / 2, 2, 12);
            builder = builder.WithThreads(threads);

            if (!string.IsNullOrWhiteSpace(options.Prompt))
            {
                builder = builder.WithPrompt(options.Prompt.Trim());
                if (options.CarryPrompt) builder = builder.WithCarryInitialPrompt(true);
            }

            if (!options.TemperatureFallback) builder = builder.WithTemperature(0f).WithTemperatureInc(0f);
            if (options.NoContext) builder = builder.WithNoContext();
            if (options.BeamSize > 1)
            {
                var beam = options.BeamSize;
                builder = builder.WithBeamSearchSamplingStrategy(b => b.WithBeamSize(beam));
            }

            var segments = new List<TranscriptSegment>();
            var text = new StringBuilder();
            var detected = language == "auto" ? string.Empty : language;

            await using (var processor = builder.Build())
            {
                await foreach (var s in processor.ProcessAsync(samples16kMono, ct).ConfigureAwait(false))
                {
                    segments.Add(new TranscriptSegment(segments.Count, s.Start, s.End, s.Text ?? string.Empty, s.Language,
                        s.Probability, s.MinProbability, s.NoSpeechProbability));
                    text.Append(s.Text);
                    if (string.IsNullOrEmpty(detected) && !string.IsNullOrWhiteSpace(s.Language)) detected = s.Language;
                }
            }

            return new TranscriptionResult(text.ToString(), segments, detected, watch.ElapsedMilliseconds, Current?.Backend ?? "?");
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Unload();
        _disposed = true;
        _gate.Dispose();
    }
}
