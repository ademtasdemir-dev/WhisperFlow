using WhisperFlow.Core.Logging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WhisperFlow.Core.Output;
using WhisperFlow.Core.Settings;

namespace WhisperFlow.App;

/// <summary>
/// <c>WhisperFlow.exe --selftest-input --data-dir=…</c>: prüft Einfügen per Zwischenablage, direktes Tippen und die
/// Wiederherstellung der Zwischenablage an einem eigenen Testfenster. Sicherheitsregel: Es wird nur gesendet, wenn das
/// eigene Testfenster im Vordergrund ist – sonst bricht der Test ab, damit nie Text in fremden Fenstern landet.
/// Ergebnis: <c>selftest-input.txt</c> im Datenordner, Exit-Code 0 = bestanden.
/// </summary>
internal static class InputSelfTest
{
    private const string PasteText = "WhisperFlow Einfügetest: Größe, Übung, ğüşıöç İstanbul – 42 €.";
    private const string TypeText = "Tipptest: Äpfel, Öl, Straße; şeker, ılık, İzmir? Ja!";

    public static void Start(AppServices services, Action<int> exit)
    {
        var box = new TextBox { AcceptsReturn = true, FontSize = 16, Margin = new Thickness(12) };
        var window = new Window
        {
            Title = "WhisperFlow Eingabe-Selbsttest",
            Width = 720,
            Height = 220,
            Content = box,
            Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

        window.ContentRendered += async (_, _) =>
        {
            var report = new StringBuilder();
            var failures = 0;
            void Line(bool ok, string text)
            {
                if (!ok) failures++;
                report.AppendLine(CultureInfo.InvariantCulture, $"{(ok ? "OK  " : "FAIL")} {text}");
            }

            var clipboard = new Win32Clipboard();
            var hwnd = new WindowInteropHelper(window).Handle;
            ClipboardSnapshot? original = null;
            try
            {
                original = clipboard.Capture(TextInserter.MaxSnapshotBytes);
                Line(original.IsComplete, $"Zwischenablage vorher gesichert: {original.Formats.Count} Formate, {original.TotalBytes:N0} Byte, {original.SkippedFormats} übersprungen (vom System erzeugt)");

                var inserter = new TextInserter(clipboard, new Win32KeyboardSender(), services.Log);
                var settings = new OutputSettings { ClipboardRestoreDelayMs = 400 };

                // 1. Einfügen über die Zwischenablage
                if (!await EnsureForeground(window, hwnd))
                {
                    Line(false, "Testfenster ist nicht im Vordergrund – Test abgebrochen, es wurde nichts gesendet.");
                }
                else
                {
                    box.Focus();
                    var r = await inserter.InsertAsync(PasteText, settings, CancellationToken.None);
                    await Task.Delay(150);
                    Line(box.Text == PasteText, $"Einfügen per Strg+V: „{box.Text}“");
                    var after = clipboard.Capture(TextInserter.MaxSnapshotBytes);
                    if (original.IsEmpty)
                    {
                        Line(clipboard.GetText() == PasteText && r.DictationLeftInClipboard, "Zwischenablage war leer: Diktat bleibt darin (wird nie geleert)");
                    }
                    else
                    {
                        Line(r.ClipboardRestored && SameContent(original, after), $"Vorheriger Inhalt wiederhergestellt ({after.Formats.Count} Formate, byte-gleich)");
                    }

                    // 2. Direktes Tippen
                    box.Clear();
                    if (!await EnsureForeground(window, hwnd))
                    {
                        Line(false, "Testfenster ist nicht im Vordergrund – Tipptest abgebrochen.");
                    }
                    else
                    {
                        box.Focus();
                        var before = clipboard.SequenceNumber;
                        await inserter.InsertAsync(TypeText, new OutputSettings { InsertMethod = InsertMethod.DirectTyping }, CancellationToken.None);
                        await Task.Delay(300);
                        Line(box.Text == TypeText, $"Direktes Tippen (Unicode): „{box.Text}“");
                        Line(clipboard.SequenceNumber == before, "Direktes Tippen lässt die Zwischenablage unberührt");
                    }
                }
            }
            catch (Exception ex)
            {
                Line(false, $"Ausnahme: {ex.GetType().Name}: {ex.Message}");
                services.Log.Error("Selbsttest", "Eingabe-Selbsttest fehlgeschlagen.", ex);
            }
            finally
            {
                // Ursprungszustand sicherstellen: vorherigen Inhalt zurück; war sie leer, bleibt sie leer wie vorher.
                try
                {
                    if (original is { IsEmpty: false, IsComplete: true } && !SameContent(original, clipboard.Capture(TextInserter.MaxSnapshotBytes)))
                    {
                        clipboard.Restore(original);
                        report.AppendLine("Hinweis: Zwischenablage am Testende zurückgesetzt.");
                    }
                    else if (original is { IsEmpty: true })
                    {
                        ClearForSelfTest();
                    }
                }
                catch (Exception ex)
                {
                    report.AppendLine(CultureInfo.InvariantCulture, $"WARNUNG: Zwischenablage konnte am Ende nicht zurückgesetzt werden: {ex.Message}");
                }
            }

            report.Insert(0, $"WhisperFlow {AppInfo.Version} Eingabe-Selbsttest {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}{Environment.NewLine}");
            report.AppendLine(failures == 0 ? "ERGEBNIS: BESTANDEN" : $"ERGEBNIS: {failures} FEHLER");
            File.WriteAllText(Path.Combine(services.Paths.Root, "selftest-input.txt"), report.ToString(), new UTF8Encoding(false));
            window.Close();
            exit(failures == 0 ? 0 : 3);
        };

        window.Show();
    }

    private static bool SameContent(ClipboardSnapshot a, ClipboardSnapshot b)
    {
        if (a.Formats.Count != b.Formats.Count) return false;
        var bm = b.Formats.ToDictionary(f => f.Format, f => f.Data);
        return a.Formats.All(f => bm.TryGetValue(f.Format, out var d) && d.AsSpan().SequenceEqual(f.Data));
    }

    private static async Task<bool> EnsureForeground(Window window, IntPtr hwnd)
    {
        for (var i = 0; i < 20; i++)
        {
            if (GetForegroundWindow() == hwnd) return true;
            window.Activate();
            SetForegroundWindow(hwnd);
            await Task.Delay(100);
        }

        return GetForegroundWindow() == hwnd;
    }

    private static void ClearForSelfTest()
    {
        // Nur im Selbsttest: Die Zwischenablage war vor dem Test leer und wird wieder leer.
        if (!OpenClipboard(IntPtr.Zero)) return;
        EmptyClipboard();
        CloseClipboard();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
}
