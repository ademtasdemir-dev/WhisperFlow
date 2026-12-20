using System.Text.Json.Nodes;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly TestDirectory _dir = new();
    private string SettingsFile => _dir.File("settings.json");

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Defaults_MatchAgreedProductDefaults()
    {
        var s = new AppSettings();
        Assert.Equal(0, SettingsNormalizer.Normalize(s));

        Assert.Equal(AppTheme.Dark, s.General.Theme);
        Assert.Equal(RecordingMode.Toggle, s.Dictation.RecordingMode);
        Assert.Equal(ProcessingMode.Fast, s.Dictation.ProcessingMode);
        Assert.Equal("de", s.Dictation.Language);
        Assert.Equal(InsertMethod.ClipboardPaste, s.Output.InsertMethod);
        Assert.Equal(ClipboardAfterInsert.RestorePrevious, s.Output.ClipboardAfterInsert);
        Assert.Equal(OverlayDesign.Capsule, s.Overlay.Design);
        Assert.Equal(OverlaySkin.WhisperFlow, s.Overlay.Skin);
        Assert.False(s.Snippets.VoiceTriggerEnabled); // Nutzerentscheidung: standardmäßig AUS
        Assert.Equal(string.Empty, s.Models.SelectedModelId); // Erststart-Assistent wählt

        AssertHotkey(s, HotkeyAction.ToggleRecording, HotkeyModifiers.None, AppSettings.VkF9);
        AssertHotkey(s, HotkeyAction.PauseResume, HotkeyModifiers.Shift, AppSettings.VkF9);
        AssertHotkey(s, HotkeyAction.Cancel, HotkeyModifiers.None, AppSettings.VkEscape);
        AssertHotkey(s, HotkeyAction.DictateWithCorrection, HotkeyModifiers.Control, AppSettings.VkF9);
        AssertHotkey(s, HotkeyAction.QuickNote, HotkeyModifiers.Control | HotkeyModifiers.Shift, AppSettings.VkN);
    }

    [Fact]
    public void Load_WithoutFile_CreatesFileWithDefaults()
    {
        var store = new SettingsStore(SettingsFile);
        var loaded = store.Load();

        Assert.True(File.Exists(SettingsFile));
        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal("de", loaded.Dictation.Language);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllChanges()
    {
        var store = new SettingsStore(SettingsFile);
        store.Load();
        store.Update(s =>
        {
            s.General.Theme = AppTheme.Light;
            s.Dictation.Language = "tr";
            s.Models.UnloadPolicy = ModelUnloadPolicy.Never;
            s.Overlay.Opacity = 0.55;
            s.Overlay.Placements["\\\\.\\DISPLAY2"] = new OverlayPlacement { RelativeX = 0.25, RelativeY = 0.04 };
            s.Snippets.VoiceTriggerEnabled = true;
        });

        var reloaded = new SettingsStore(SettingsFile).Load();
        Assert.Equal(AppTheme.Light, reloaded.General.Theme);
        Assert.Equal("tr", reloaded.Dictation.Language);
        Assert.Equal(ModelUnloadPolicy.Never, reloaded.Models.UnloadPolicy);
        Assert.Equal(0.55, reloaded.Overlay.Opacity, 3);
        Assert.Equal(0.25, reloaded.Overlay.Placements["\\\\.\\display2"].RelativeX, 3);
        Assert.True(reloaded.Snippets.VoiceTriggerEnabled);
    }

    [Fact]
    public void EnumsAreStoredAsReadableText()
    {
        var store = new SettingsStore(SettingsFile);
        store.Load();
        var json = File.ReadAllText(SettingsFile);

        Assert.Contains("\"Theme\": \"Dark\"", json);
        Assert.Contains("\"UnloadPolicy\": \"AfterIdle\"", json);
    }

    [Fact]
    public void CorruptFile_IsBackedUpAndDefaultsAreUsed()
    {
        File.WriteAllText(SettingsFile, "{ das ist kein JSON ");
        var loaded = new SettingsStore(SettingsFile).Load();

        Assert.Equal("de", loaded.Dictation.Language);
        var backups = Directory.GetFiles(_dir.Path, "settings.bad-*.json");
        Assert.Single(backups);
        Assert.Equal("{ das ist kein JSON ", File.ReadAllText(backups[0]));
        // Neue Datei ist wieder gültig
        Assert.Equal(AppSettings.CurrentSchemaVersion, new SettingsStore(SettingsFile).Load().SchemaVersion);
    }

    [Fact]
    public void OutOfRangeValues_AreClampedAndPersisted()
    {
        var json = new JsonObject
        {
            ["SchemaVersion"] = 1,
            ["Dictation"] = new JsonObject { ["Language"] = "xx", ["MinRecordingMs"] = 5 },
            ["Models"] = new JsonObject { ["UnloadAfterMinutes"] = 0 },
            ["Output"] = new JsonObject { ["ClipboardRestoreDelayMs"] = 99999 },
            ["Overlay"] = new JsonObject { ["Opacity"] = 7.5 },
            ["Statistics"] = new JsonObject { ["TypingWordsPerMinute"] = -3 }
        };
        File.WriteAllText(SettingsFile, json.ToJsonString());

        var s = new SettingsStore(SettingsFile).Load();
        Assert.Equal("de", s.Dictation.Language);
        Assert.Equal(100, s.Dictation.MinRecordingMs);
        Assert.Equal(1, s.Models.UnloadAfterMinutes);
        Assert.Equal(2000, s.Output.ClipboardRestoreDelayMs);
        Assert.Equal(1.0, s.Overlay.Opacity);
        Assert.Equal(5, s.Statistics.TypingWordsPerMinute);

        // Korrigierte Werte wurden zurückgeschrieben
        Assert.Contains("\"UnloadAfterMinutes\": 1", File.ReadAllText(SettingsFile));
    }

    [Fact]
    public void LanguageIsNormalizedToLowerCase()
    {
        var s = new AppSettings();
        s.Dictation.Language = " EN ";
        Assert.True(SettingsNormalizer.Normalize(s) > 0);
        Assert.Equal("en", s.Dictation.Language);
    }

    [Fact]
    public void UnknownEnumValue_FallsBackWithoutLosingOtherSettings()
    {
        File.WriteAllText(SettingsFile, """
            { "SchemaVersion": 1, "General": { "Theme": "Neon" }, "Dictation": { "Language": "tr" } }
            """);
        var s = new SettingsStore(SettingsFile).Load();

        Assert.Equal(AppTheme.Dark, s.General.Theme);
        Assert.Equal("tr", s.Dictation.Language);
        Assert.Empty(Directory.GetFiles(_dir.Path, "settings.bad-*.json"));
    }

    [Fact]
    public void NullSections_AreRestored()
    {
        File.WriteAllText(SettingsFile, """{ "SchemaVersion": 1, "Overlay": null, "Hotkeys": null }""");
        var s = new SettingsStore(SettingsFile).Load();

        Assert.NotNull(s.Overlay);
        Assert.Equal(Enum.GetValues<HotkeyAction>().Length, s.Hotkeys.Count);
    }

    [Fact]
    public void DuplicateHotkeyCombination_DisablesTheLaterAction()
    {
        var s = new AppSettings();
        s.GetHotkey(HotkeyAction.Cancel)!.Modifiers = HotkeyModifiers.None;
        s.GetHotkey(HotkeyAction.Cancel)!.VirtualKey = AppSettings.VkF9; // kollidiert mit Start/Stopp

        SettingsNormalizer.Normalize(s);

        Assert.Equal(AppSettings.VkF9, s.GetHotkey(HotkeyAction.ToggleRecording)!.VirtualKey);
        Assert.Equal(0, s.GetHotkey(HotkeyAction.Cancel)!.VirtualKey);
    }

    [Fact]
    public void MissingAndDuplicateActions_AreRepaired()
    {
        var s = new AppSettings
        {
            Hotkeys =
            [
                new HotkeyBinding { Action = HotkeyAction.ToggleRecording, VirtualKey = 0x77 },
                new HotkeyBinding { Action = HotkeyAction.ToggleRecording, VirtualKey = 0x76 }
            ]
        };

        SettingsNormalizer.Normalize(s);

        Assert.Equal(Enum.GetValues<HotkeyAction>().Length, s.Hotkeys.Count);
        Assert.Equal(0x77, s.GetHotkey(HotkeyAction.ToggleRecording)!.VirtualKey);
        Assert.Equal(AppSettings.VkEscape, s.GetHotkey(HotkeyAction.Cancel)!.VirtualKey);
    }

    [Fact]
    public void InvalidOverlayPlacements_AreDroppedOrClamped()
    {
        var s = new AppSettings();
        s.Overlay.Placements["A"] = new OverlayPlacement { RelativeX = double.NaN, RelativeY = 0.5 };
        s.Overlay.Placements["B"] = new OverlayPlacement { RelativeX = 1.7, RelativeY = -2 };

        SettingsNormalizer.Normalize(s);

        Assert.False(s.Overlay.Placements.ContainsKey("A"));
        Assert.Equal(1.0, s.Overlay.Placements["B"].RelativeX);
        Assert.Equal(0.0, s.Overlay.Placements["B"].RelativeY);
    }

    [Fact]
    public void NewerSchemaVersion_IsBackedUpBeforeOverwriting()
    {
        File.WriteAllText(SettingsFile, """{ "SchemaVersion": 99, "Dictation": { "Language": "en" }, "ZukunftsFeld": 1 }""");
        var s = new SettingsStore(SettingsFile).Load();

        Assert.Equal("en", s.Dictation.Language);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.Single(Directory.GetFiles(_dir.Path, "settings.v99-*.json"));
    }

    [Fact]
    public void PlacementKeysDifferingOnlyInCase_DoNotBreakLoading()
    {
        File.WriteAllText(SettingsFile, """
            { "SchemaVersion": 1, "Overlay": { "Placements": {
                "\\\\.\\DISPLAY1": { "RelativeX": 0.1, "RelativeY": 0.1 },
                "\\\\.\\display1": { "RelativeX": 0.2, "RelativeY": 0.2 } } } }
            """);
        var s = new SettingsStore(SettingsFile).Load();

        Assert.Single(s.Overlay.Placements);
        Assert.Equal(0.2, s.Overlay.Placements["\\\\.\\Display1"].RelativeX, 3);
    }

    [Fact]
    public void SchemaZero_IsMigrated()
    {
        File.WriteAllText(SettingsFile, """{ "SchemaVersion": 0 }""");
        var s = new SettingsStore(SettingsFile).Load();
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
    }

    [Fact]
    public void Current_ReturnsIndependentCopy()
    {
        var store = new SettingsStore(SettingsFile);
        store.Load();
        var copy = store.Current;
        copy.Dictation.Language = "en";

        Assert.Equal("de", store.Current.Dictation.Language);
    }

    [Fact]
    public void Save_RaisesChangedAndLeavesNoTempFiles()
    {
        var store = new SettingsStore(SettingsFile);
        store.Load();
        AppSettings? received = null;
        store.Changed += (_, s) => received = s;

        store.Update(s => s.General.Theme = AppTheme.System);

        Assert.Equal(AppTheme.System, received?.General.Theme);
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp"));
    }

    private static void AssertHotkey(AppSettings s, HotkeyAction action, HotkeyModifiers modifiers, int vk)
    {
        var binding = s.GetHotkey(action);
        Assert.NotNull(binding);
        Assert.Equal(modifiers, binding.Modifiers);
        Assert.Equal(vk, binding.VirtualKey);
        Assert.True(binding.Enabled);
    }
}
