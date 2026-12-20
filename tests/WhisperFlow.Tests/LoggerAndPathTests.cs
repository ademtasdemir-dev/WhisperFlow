using WhisperFlow.Core.Infrastructure;
using WhisperFlow.Core.Logging;

namespace WhisperFlow.Tests;

public sealed class LoggerTests : IDisposable
{
    private readonly TestDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void WritesLinesWithLevelAndCategory_AndFiltersBelowMinimum()
    {
        using (var log = new FileLogger(_dir.Path, LogLevel.Info))
        {
            log.Debug("Test", "unsichtbar");
            log.Info("Test", "sichtbar");
            log.Error("Test", "kaputt", new InvalidOperationException("Grund"));
        }

        var text = File.ReadAllText(Path.Combine(_dir.Path, "whisperflow.log"));
        Assert.DoesNotContain("unsichtbar", text);
        Assert.Contains("[INF] [Test] sichtbar", text);
        Assert.Contains("[ERR] [Test] kaputt", text);
        Assert.Contains("System.InvalidOperationException: Grund", text);
    }

    [Fact]
    public void LineBreaksInMessages_DoNotSplitEntries()
    {
        var line = FileLogger.Format(DateTimeOffset.Now, LogLevel.Info, "X", "a\r\nb\nc", null);
        Assert.Single(line.TrimEnd().Split(Environment.NewLine));
    }

    [Fact]
    public void Rotates_AndKeepsAtMostMaxFiles()
    {
        using (var log = new FileLogger(_dir.Path, LogLevel.Info, maxBytes: 2048, maxFiles: 3))
        {
            for (var i = 0; i < 400; i++) log.Info("Rot", $"Zeile {i:D4} " + new string('x', 40));
        }

        var files = Directory.GetFiles(_dir.Path, "whisperflow*.log").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(["whisperflow.1.log", "whisperflow.2.log", "whisperflow.log"], files);
        Assert.All(Directory.GetFiles(_dir.Path), f => Assert.True(new FileInfo(f).Length < 2048 + 200));
        Assert.Contains("Zeile 0399", File.ReadAllText(Path.Combine(_dir.Path, "whisperflow.log")));
    }

    [Fact]
    public void ConcurrentWrites_LoseNothing()
    {
        using (var log = new FileLogger(_dir.Path, LogLevel.Info, maxBytes: 10_000_000))
        {
            Parallel.For(0, 8, t =>
            {
                for (var i = 0; i < 250; i++) log.Info("P", $"t{t} i{i}");
            });
        }

        var lines = File.ReadAllLines(Path.Combine(_dir.Path, "whisperflow.log"));
        Assert.Equal(2000, lines.Length);
        Assert.All(lines, l => Assert.Contains("[INF] [P] t", l));
    }

    [Fact]
    public void AfterDispose_LoggingIsIgnored()
    {
        var log = new FileLogger(_dir.Path);
        log.Dispose();
        log.Info("X", "nach Dispose"); // darf nicht werfen
    }
}

public sealed class AppPathsTests : IDisposable
{
    private readonly TestDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void DefaultRoot_IsInLocalAppData()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WhisperFlow");
        Assert.Equal(expected, AppPaths.DefaultRoot);
        Assert.Equal(expected, AppPaths.FromArguments([]).Root);
    }

    [Theory]
    [InlineData("--data-dir=C:\\Daten\\WF", "C:\\Daten\\WF")]
    [InlineData("--DATA-DIR=\"C:\\Mit Leerzeichen\\WF\"", "C:\\Mit Leerzeichen\\WF")]
    [InlineData("--data-dir=", null)]
    [InlineData("--smoke-test", null)]
    public void ParsesDataDirArgument(string arg, string? expected)
    {
        Assert.Equal(expected, AppPaths.TryGetDataDirArgument([arg]));
    }

    [Fact]
    public void EnsureCreated_CreatesAllFolders()
    {
        var paths = new AppPaths(Path.Combine(_dir.Path, "root")).EnsureCreated();
        foreach (var d in new[] { paths.Root, paths.LogsDirectory, paths.AudioDirectory, paths.ModelsDirectory, paths.BackupDirectory })
        {
            Assert.True(Directory.Exists(d), d);
        }

        Assert.Equal(Path.Combine(paths.Root, "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(paths.Root, "whisperflow.db"), paths.DatabaseFile);
    }

    [Fact]
    public void EmptyRoot_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => new AppPaths(" "));
    }

    [Fact]
    public void AtomicFile_ReplacesContentWithoutLeftovers()
    {
        var file = _dir.File("a.json");
        AtomicFile.WriteAllText(file, "eins");
        AtomicFile.WriteAllText(file, "zwei – äöü");

        Assert.Equal("zwei – äöü", File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(_dir.Path));
        Assert.NotEqual(0xEF, File.ReadAllBytes(file)[0]); // kein BOM
    }
}
