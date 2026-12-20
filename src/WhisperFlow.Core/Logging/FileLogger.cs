using System.Globalization;
using System.Text;

namespace WhisperFlow.Core.Logging;

public enum LogLevel
{
    Debug = 0,
    Info = 1,
    Warning = 2,
    Error = 3
}

public interface ILogger
{
    void Log(LogLevel level, string category, string message, Exception? exception = null);
}

public static class LoggerExtensions
{
    public static void Debug(this ILogger log, string category, string message) => log.Log(LogLevel.Debug, category, message);
    public static void Info(this ILogger log, string category, string message) => log.Log(LogLevel.Info, category, message);
    public static void Warn(this ILogger log, string category, string message, Exception? ex = null) => log.Log(LogLevel.Warning, category, message, ex);
    public static void Error(this ILogger log, string category, string message, Exception? ex = null) => log.Log(LogLevel.Error, category, message, ex);
}

/// <summary>Logger ohne Ausgabe (für Tests und als Rückfall).</summary>
public sealed class NullLogger : ILogger
{
    public static readonly NullLogger Instance = new();
    public void Log(LogLevel level, string category, string message, Exception? exception = null) { }
}

/// <summary>
/// Einfaches, threadsicheres Datei-Protokoll mit Rotation.
/// Grundsatz: Diktat- und Notizinhalte werden NIE protokolliert, nur technische Abläufe.
/// </summary>
public sealed class FileLogger : ILogger, IDisposable
{
    public const string FileBaseName = "whisperflow";
    private readonly object _lock = new();
    private readonly string _directory;
    private readonly long _maxBytes;
    private readonly int _maxFiles;
    private StreamWriter? _writer;
    private bool _disposed;

    public FileLogger(string directory, LogLevel minimumLevel = LogLevel.Info, long maxBytes = 1_048_576, int maxFiles = 5)
    {
        if (maxBytes < 1024) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        if (maxFiles < 1) throw new ArgumentOutOfRangeException(nameof(maxFiles));

        _directory = Path.GetFullPath(directory);
        _maxBytes = maxBytes;
        _maxFiles = maxFiles;
        MinimumLevel = minimumLevel;
        Directory.CreateDirectory(_directory);
    }

    public LogLevel MinimumLevel { get; set; }

    public string CurrentFilePath => Path.Combine(_directory, FileBaseName + ".log");

    public void Log(LogLevel level, string category, string message, Exception? exception = null)
    {
        if (level < MinimumLevel)
        {
            return;
        }

        var line = Format(DateTimeOffset.Now, level, category, message, exception);
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                var writer = EnsureWriter();
                writer.Write(line);
                writer.Flush();
                if (writer.BaseStream.Length >= _maxBytes)
                {
                    Rotate();
                }
            }
            catch (IOException)
            {
                // Protokollfehler dürfen die App niemals stören.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    internal static string Format(DateTimeOffset time, LogLevel level, string category, string message, Exception? exception)
    {
        var tag = level switch
        {
            LogLevel.Debug => "DBG",
            LogLevel.Info => "INF",
            LogLevel.Warning => "WRN",
            _ => "ERR"
        };

        var sb = new StringBuilder(128);
        sb.Append(time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture))
          .Append(" [").Append(tag).Append("] [").Append(category).Append("] ")
          .Append(message.Replace("\r", " ").Replace("\n", " "))
          .AppendLine();

        if (exception is not null)
        {
            sb.Append("    ").Append(exception.GetType().FullName).Append(": ").AppendLine(exception.Message);
            if (exception.StackTrace is { } stack)
            {
                foreach (var stackLine in stack.Split('\n'))
                {
                    sb.Append("    ").AppendLine(stackLine.TrimEnd('\r'));
                }
            }

            if (exception.InnerException is { } inner)
            {
                sb.Append("    --> ").Append(inner.GetType().FullName).Append(": ").AppendLine(inner.Message);
            }
        }

        return sb.ToString();
    }

    private StreamWriter EnsureWriter()
    {
        if (_writer is not null)
        {
            return _writer;
        }

        var stream = new FileStream(CurrentFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false));
        return _writer;
    }

    private void Rotate()
    {
        _writer?.Dispose();
        _writer = null;

        // whisperflow.(n-1).log -> whisperflow.n.log, älteste fällt weg
        var oldest = RotatedPath(_maxFiles - 1);
        if (_maxFiles > 1 && File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        for (var i = _maxFiles - 2; i >= 1; i--)
        {
            var src = RotatedPath(i);
            if (File.Exists(src))
            {
                File.Move(src, RotatedPath(i + 1), overwrite: true);
            }
        }

        if (_maxFiles > 1)
        {
            File.Move(CurrentFilePath, RotatedPath(1), overwrite: true);
        }
        else
        {
            File.Delete(CurrentFilePath);
        }
    }

    private string RotatedPath(int index) => Path.Combine(_directory, $"{FileBaseName}.{index}.log");

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }
}
