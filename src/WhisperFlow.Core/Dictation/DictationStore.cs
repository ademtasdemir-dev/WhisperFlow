using System.Globalization;
using WhisperFlow.Core.Audio;
using WhisperFlow.Core.Data;
using WhisperFlow.Core.Logging;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Core.Dictation;

/// <summary>Speichert Diktate im Verlauf (Datenbank) und optional das Audio als WAV.</summary>
public sealed class DictationStore(RecordingRepository repository, string audioDirectory, ILogger? logger = null) : IDictationStore
{
    private readonly ILogger _log = logger ?? NullLogger.Instance;

    public long? SaveRecording(DictationRecord record, AppSettings settings)
    {
        if (!settings.History.SaveHistory) return null;

        string? audioFile = null;
        if (settings.History.SaveAudio && record.Audio.Length > 0)
        {
            Directory.CreateDirectory(audioDirectory);
            audioFile = $"{record.CreatedUtc.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}.wav";
            WavFile.WriteMono16(Path.Combine(audioDirectory, audioFile), record.Audio);
        }

        var t = record.Transcription;
        return repository.Insert(new NewRecording(
            record.CreatedUtc,
            record.RawText,
            record.CorrectedText,
            record.FinalText,
            t.Language,
            record.ModelId,
            t.Backend,
            record.Target == DictationTarget.InsertWithCorrection ? "correction" : "fast",
            (long)(record.Audio.Length * 1000.0 / WavFile.WhisperSampleRate),
            t.TranscriptionMs,
            record.Inserted,
            audioFile,
            settings.Diagnostics.SaveRawSegments ? t.Segments : null));
    }

    public long SaveNote(string text, long? recordingId)
    {
        var title = text.Length <= 60 ? text : text[..60].TrimEnd() + " …";
        return repository.AddNote(title, text, recordingId);
    }

    /// <summary>Löscht Audiodateien, die älter als die Aufbewahrungsfrist sind (0 = nie).</summary>
    public int PurgeOldAudio(int retentionDays, DateTimeOffset now)
    {
        if (retentionDays <= 0 || !Directory.Exists(audioDirectory)) return 0;
        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(audioDirectory, "*.wav"))
        {
            if (now - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(retentionDays))
            {
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (IOException ex)
                {
                    _log.Warn("Verlauf", $"Audiodatei {Path.GetFileName(file)} konnte nicht gelöscht werden.", ex);
                }
            }
        }

        return removed;
    }
}
