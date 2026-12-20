using WhisperFlow.Core.Input;
using WhisperFlow.Core.Output;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.Tests;

public class HotkeyMatcherTests
{
    private const int F9 = 0x78, Esc = 0x1B, LShift = 0xA0, LCtrl = 0xA2, A = 0x41;

    private static HotkeyMatcher Create(Func<HotkeyAction, bool>? applicable = null) => new(AppSettings.DefaultHotkeys(), applicable);

    [Fact]
    public void F9_loest_Start_aus_und_wird_geschluckt()
    {
        var m = Create();
        var r = m.Process(new KeyEvent(F9, true, false, 100));
        Assert.Equal(new HotkeyHit(HotkeyAction.ToggleRecording, HotkeyPhase.Pressed), r.Hit);
        Assert.True(r.Swallow);

        var up = m.Process(new KeyEvent(F9, false, false, 150));
        Assert.Equal(HotkeyPhase.Released, up.Hit!.Value.Phase);
        Assert.True(up.Swallow);
    }

    [Fact]
    public void Tastenwiederholung_loest_nicht_erneut_aus()
    {
        var m = Create();
        Assert.NotNull(m.Process(new KeyEvent(F9, true, false, 100)).Hit);
        for (uint t = 130; t < 1000; t += 30)
        {
            var r = m.Process(new KeyEvent(F9, true, false, t));
            Assert.Null(r.Hit);
            Assert.True(r.Swallow);
        }
    }

    [Fact]
    public void Verpasstes_Loslassen_blockiert_nicht_dauerhaft()
    {
        var m = Create();
        Assert.NotNull(m.Process(new KeyEvent(F9, true, false, 100)).Hit);
        // Kein Loslassen (z. B. Sperrbildschirm). Viel später neuer Druck = neuer Tastendruck.
        Assert.NotNull(m.Process(new KeyEvent(F9, true, false, 100 + HotkeyMatcher.StaleHoldMs + 1)).Hit);
    }

    [Fact]
    public void Modifikatoren_werden_unterschieden()
    {
        var m = Create();
        m.Process(new KeyEvent(LShift, true, false));
        Assert.Equal(HotkeyAction.PauseResume, m.Process(new KeyEvent(F9, true, false, 10)).Hit!.Value.Action);
        m.Process(new KeyEvent(F9, false, false, 20));
        m.Process(new KeyEvent(LShift, false, false));

        m.Process(new KeyEvent(LCtrl, true, false));
        Assert.Equal(HotkeyAction.DictateWithCorrection, m.Process(new KeyEvent(F9, true, false, 30)).Hit!.Value.Action);
    }

    [Fact]
    public void Gemessener_Modifikatorzustand_hat_Vorrang()
    {
        var m = Create();
        // Interner Zustand glaubt, Umschalt sei gedrückt (Loslassen verpasst) – gemessen ist nichts gedrückt.
        m.Process(new KeyEvent(LShift, true, false));
        var r = m.Process(new KeyEvent(F9, true, false, 10, HotkeyModifiers.None));
        Assert.Equal(HotkeyAction.ToggleRecording, r.Hit!.Value.Action);
    }

    [Fact]
    public void Kuenstliche_Eingaben_werden_ignoriert()
    {
        var m = Create();
        var r = m.Process(new KeyEvent(F9, true, true));
        Assert.Null(r.Hit);
        Assert.False(r.Swallow);
    }

    [Fact]
    public void Esc_wird_nur_waehrend_eines_Diktats_geschluckt()
    {
        var active = false;
        var m = Create(a => a != HotkeyAction.Cancel || active);
        var idle = m.Process(new KeyEvent(Esc, true, false, 10));
        Assert.Null(idle.Hit);
        Assert.False(idle.Swallow);
        Assert.False(m.Process(new KeyEvent(Esc, false, false, 20)).Swallow);

        active = true;
        var r = m.Process(new KeyEvent(Esc, true, false, 30));
        Assert.Equal(HotkeyAction.Cancel, r.Hit!.Value.Action);
        Assert.True(r.Swallow);
    }

    [Fact]
    public void Fremde_Tasten_werden_durchgereicht()
    {
        var m = Create();
        var r = m.Process(new KeyEvent(A, true, false));
        Assert.Null(r.Hit);
        Assert.False(r.Swallow);
    }

    [Fact]
    public void Deaktivierte_Bindung_loest_nicht_aus()
    {
        var s = new AppSettings();
        s.Hotkeys.First(b => b.Action == HotkeyAction.ToggleRecording).Enabled = false;
        var m = new HotkeyMatcher(s.Hotkeys);
        Assert.Null(m.Process(new KeyEvent(F9, true, false)).Hit);
    }

    [Fact]
    public void Validator_findet_Doppelbelegung_und_Windows_Kuerzel()
    {
        var bindings = new List<HotkeyBinding>
        {
            new() { Action = HotkeyAction.ToggleRecording, VirtualKey = F9 },
            new() { Action = HotkeyAction.PauseResume, VirtualKey = F9 },
            new() { Action = HotkeyAction.QuickNote, Modifiers = HotkeyModifiers.Control, VirtualKey = 0x56 },
            new() { Action = HotkeyAction.Cancel, VirtualKey = LShift },
        };
        var issues = HotkeyValidator.Validate(bindings);
        Assert.Contains(issues, i => i.Action == HotkeyAction.PauseResume && i.IsError);
        Assert.Contains(issues, i => i.Action == HotkeyAction.QuickNote && i.Message.Contains("Einfügen"));
        Assert.Contains(issues, i => i.Action == HotkeyAction.Cancel && i.IsError);
        Assert.DoesNotContain(HotkeyValidator.Validate(AppSettings.DefaultHotkeys()), i => i.IsError);
    }

    [Theory]
    [InlineData(HotkeyModifiers.None, 0x78, "F9")]
    [InlineData(HotkeyModifiers.Shift, 0x78, "Umschalt+F9")]
    [InlineData(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x4E, "Strg+Umschalt+N")]
    [InlineData(HotkeyModifiers.None, 0x1B, "Esc")]
    public void Beschreibung_ist_deutsch(HotkeyModifiers mods, int vk, string expected) =>
        Assert.Equal(expected, HotkeyValidator.Describe(new HotkeyBinding { Modifiers = mods, VirtualKey = vk }));
}

public class TextInserterTests
{
    private static OutputSettings Settings(Action<OutputSettings>? change = null)
    {
        var s = new OutputSettings();
        change?.Invoke(s);
        return s;
    }

    private static TextInserter Create(FakeClipboard clip, FakeKeyboard kb) => new(clip, kb) { Delay = (_, _) => Task.CompletedTask };

    [Fact]
    public async Task Vorheriger_Inhalt_wird_wiederhergestellt()
    {
        var clip = new FakeClipboard { Content = [FakeClipboard.Text("alt"), (0xC100, new byte[] { 1, 2, 3 })] };
        var kb = new FakeKeyboard();
        string? pasted = null;
        kb.OnPaste = () => pasted = clip.GetText();

        var r = await Create(clip, kb).InsertAsync("neu", Settings(), CancellationToken.None);

        Assert.True(r.Inserted);
        Assert.True(r.ClipboardRestored);
        Assert.Equal("neu", pasted);
        Assert.True(clip.LastSetTemporary);
        Assert.Equal("alt", clip.GetText());
        Assert.Equal(2, clip.Content.Count);
    }

    [Fact]
    public async Task Leere_Zwischenablage_wird_nie_geleert_Diktat_bleibt()
    {
        var clip = new FakeClipboard();
        var r = await Create(clip, new FakeKeyboard()).InsertAsync("Diktat", Settings(), CancellationToken.None);
        Assert.True(r.DictationLeftInClipboard);
        Assert.Equal(0, clip.RestoreCount);
        Assert.Equal("Diktat", clip.GetText());
    }

    [Fact]
    public async Task Zwischenzeitlich_Kopiertes_wird_nicht_ueberschrieben()
    {
        var clip = new FakeClipboard { Content = [FakeClipboard.Text("alt")] };
        var kb = new FakeKeyboard();
        var inserter = new TextInserter(clip, kb)
        {
            Delay = (_, _) =>
            {
                clip.Content = [FakeClipboard.Text("vom Nutzer kopiert")];
                clip.SequenceNumber += 5;
                return Task.CompletedTask;
            }
        };

        var r = await inserter.InsertAsync("neu", Settings(), CancellationToken.None);
        Assert.False(r.ClipboardRestored);
        Assert.Equal("vom Nutzer kopiert", clip.GetText());
    }

    [Fact]
    public async Task Zu_grosse_Zwischenablage_fuehrt_zu_direkter_Eingabe()
    {
        var clip = new FakeClipboard { Content = [FakeClipboard.Text("riesig")], Incomplete = true };
        var kb = new FakeKeyboard();
        var r = await Create(clip, kb).InsertAsync("neu", Settings(), CancellationToken.None);
        Assert.Equal(InsertMethod.DirectTyping, r.MethodUsed);
        Assert.Equal(["neu"], kb.Typed);
        Assert.Empty(clip.History);
        Assert.Equal("riesig", clip.GetText());
    }

    [Fact]
    public async Task Direkte_Eingabe_beruehrt_Zwischenablage_nicht()
    {
        var clip = new FakeClipboard { Content = [FakeClipboard.Text("alt")] };
        var kb = new FakeKeyboard();
        await Create(clip, kb).InsertAsync("Text", Settings(s => s.InsertMethod = InsertMethod.DirectTyping), CancellationToken.None);
        Assert.Equal(["Text"], kb.Typed);
        Assert.Equal(0, kb.PasteCount);
        Assert.Empty(clip.History);
    }

    [Fact]
    public async Task Diktat_behalten_laesst_Diktat_in_Zwischenablage()
    {
        var clip = new FakeClipboard { Content = [FakeClipboard.Text("alt")] };
        var r = await Create(clip, new FakeKeyboard()).InsertAsync("Text", Settings(s => s.ClipboardAfterInsert = ClipboardAfterInsert.KeepDictation), CancellationToken.None);
        Assert.True(r.DictationLeftInClipboard);
        Assert.False(clip.LastSetTemporary);
        Assert.Equal("Text", clip.GetText());
    }

    [Fact]
    public async Task Admin_Fenster_Text_wird_bereitgelegt_statt_verloren()
    {
        var clip = new FakeClipboard { Content = [FakeClipboard.Text("alt")] };
        var kb = new FakeKeyboard { Foreground = new ForegroundInfo(1, 7, "regedit", true) };
        var r = await Create(clip, kb).InsertAsync("Text", Settings(), CancellationToken.None);
        Assert.False(r.Inserted);
        Assert.Equal(0, kb.PasteCount);
        Assert.Equal("Text", clip.GetText());
        Assert.Contains("Administrator", r.Note);
    }
}
