// SPDX-License-Identifier: AGPL-3.0-or-later
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace KbdRAlt.Config.KeyProbe;

public partial class KeyProbeWindow : Window
{
    private enum Phase { Idle, Reference, Target, Done }
    private Phase phase;
    private bool Measuring => phase is Phase.Reference or Phase.Target;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly HashSet<string> warnings = new();
    private readonly HashSet<ProbeSource> shiftsDown = new();
    private ProbeTrial trial = new();
    private HwndSource? windowSource;
    private RawProbe? raw;
    private GHelperTail? tail;
    private long deadline, targetStart, duration;
    private string keyName = "", verdict = "";
    private bool logOpened;

    public KeyProbeWindow()
    {
        InitializeComponent();
        UseGHelper.IsEnabled = File.Exists(GHelperTail.LogPath);
        UseGHelper.ToolTip = UseGHelper.IsEnabled ? Loc.T("LogOnly") : Loc.T("LogAbsent");
        timer.Tick += (_, _) => Tick();
        SourceInitialized += (_, _) => {
            windowSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            windowSource?.AddHook(OnMessage);
        };
        Deactivated += (_, _) => { if (Measuring) Finish(true); };
        Closed += (_, _) => { phase = Phase.Idle; Cleanup(); windowSource?.RemoveHook(OnMessage); };
        PreviewKeyDown += (_, e) => { if (Measuring) e.Handled = true; };
        PreviewKeyUp += (_, e) => { if (Measuring) e.Handled = true; };
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (Measuring) return;
        keyName = KeyLabel.Text.Trim();
        if (keyName.Length == 0) { Prompt.Text = Loc.T("EnterKey"); KeyLabel.Focus(); return; }
        trial = new(); warnings.Clear(); shiftsDown.Clear();
        targetStart = duration = 0; logOpened = false;
        OriginalAction.SelectedIndex = 0;
        ActionNote.Clear();
        ActionNote.IsEnabled = OriginalAction.IsEnabled = ExportButton.IsEnabled = false;
        Results.Clear();
        try
        {
            raw = new RawProbe(new WindowInteropHelper(this).Handle, Observe, Warn);
        }
        catch (Win32Exception)
        {
            phase = Phase.Idle;
            Prompt.Text = Loc.T("Denied");
            TimeLeft.Text = "";
            return;
        }
        phase = Phase.Reference;
        KeyLabel.IsEnabled = StartButton.IsEnabled = UseGHelper.IsEnabled = M4Button.IsEnabled = false;
        SkipButton.Visibility = Visibility.Visible;
        Prompt.Text = Loc.T("ShiftCheck");
        deadline = Environment.TickCount64 + 15000;
        Tick(); timer.Start();
    }

    private void Skip_Click(object sender, RoutedEventArgs e) { if (phase == Phase.Reference) BeginTarget(); }
    private void M4_Click(object sender, RoutedEventArgs e)
    {
        if (!Measuring) new M4ReleaseWindow { Owner = this }.ShowDialog();
    }
    private void BeginTarget()
    {
        if (UseGHelper.IsChecked == true)
        {
            try { tail = new GHelperTail(GHelperTail.LogPath); logOpened = true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Warn(Loc.T("LogUnavailable")); }
        }
        phase = Phase.Target;
        targetStart = Environment.TickCount64;
        deadline = targetStart + 8000;
        SkipButton.Visibility = Visibility.Collapsed;
        Prompt.Text = Loc.F("HoldProbe",keyName);
        Tick();
    }

    private nint OnMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0xff && wParam == 0 && IsActive && Measuring)
        {
            if (Environment.TickCount64 >= deadline) Tick();
            else raw?.Read(lParam);
        }
        return 0; // Let Windows perform the foreground WM_INPUT cleanup.
    }

    private void Observe(Signal signal, Edge edge)
    {
        if (phase == Phase.Reference && signal is { Channel: "keyboard", Code: "2A" } && signal.Source.Id != "unknown")
        {
            if (edge == Edge.Down) shiftsDown.Add(signal.Source);
            if (edge == Edge.Up && shiftsDown.Remove(signal.Source))
            {
                trial.Reference = signal.Source;
                BeginTarget();
            }
        }
        else if (phase == Phase.Target) trial.Observe(signal, edge, Environment.TickCount64 - targetStart);
    }

    private void Warn(string message) { warnings.Add(message); }
    private void PollLog()
    {
        try { tail?.Poll(Observe); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Warn(Loc.T("LogInterrupted")); tail?.Dispose(); tail = null; }
    }
    private void Tick()
    {
        if (!Measuring) return;
        long remaining = deadline - Environment.TickCount64;
        if (remaining <= 0)
        {
            Finish(phase == Phase.Reference);
            return;
        }
        if (phase == Phase.Target) PollLog();
        TimeLeft.Text = Loc.F("TimeLeft",(remaining + 999) / 1000);
    }

    private void Cleanup()
    {
        timer.Stop(); raw?.Dispose(); raw = null; tail?.Dispose(); tail = null;
    }

    private void Finish(bool interrupted)
    {
        if (phase == Phase.Target)
        {
            long now = Environment.TickCount64;
            // A vendor action can take focus immediately after logging the press.
            // Drop late log data if the UI was suspended past the measurement.
            if (now <= deadline + 250) PollLog();
            duration = Math.Clamp(now - targetStart, 0, 8000);
        }
        phase = Phase.Done;
        Cleanup();
        verdict = trial.Verdict(interrupted);
        KeyLabel.IsEnabled = StartButton.IsEnabled = ExportButton.IsEnabled = OriginalAction.IsEnabled = ActionNote.IsEnabled = M4Button.IsEnabled = true;
        UseGHelper.IsEnabled = File.Exists(GHelperTail.LogPath);
        SkipButton.Visibility = Visibility.Collapsed;
        TimeLeft.Text = "";
        Prompt.Text = Explain(verdict);
        var lines = trial.Samples.Select(s => $"{s.Signal.Channel}   {s.Signal.Code}   {s.Signal.Source.Id}   {s.Signal.Source.Family}\n" +
            Loc.F("ProbeCounts",s.Presses,s.Repeats,s.Releases,s.Notifications,s.LongestHoldMs));
        Results.Text = string.Join("\n", lines.Concat(warnings));
        if (Results.Text.Length == 0) Results.Text = Loc.T("NoEvents");
    }

    private static string Explain(string code) => code switch {
        "same-keyboard-candidate" => Loc.T("SameKeyboard"),
        "scan-pair-candidate" => Loc.T("Pair"),
        "other-collection" => Loc.T("OtherSource"),
        "short-pair" => Loc.T("ShortPair"),
        "multiple-signals" => Loc.T("Several"),
        "incomplete-or-repeated" => Loc.T("Incomplete"),
        "unsupported-scan" => Loc.T("Unsupported"),
        "hid-or-notification" => Loc.T("VendorEvent"),
        "interrupted" => Loc.T("Interrupted"),
        _ => Loc.T("NoSignal")
    };

    internal static string? Bios(string field)
    {
        try { return Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", field, null) as string; }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return null; }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (phase != Phase.Done) return;
        var safeLabel = string.Concat(keyName.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_'));
        var dialog = new SaveFileDialog { FileName = $"kbdralt-{safeLabel}.json", Filter = "JSON (*.json)|*.json", DefaultExt = ".json" };
        if (dialog.ShowDialog(this) != true) return;
        var report = new {
            schemaVersion = 1, probe = "KbdRAlt-KeyProbe",
            manufacturer = Bios("SystemManufacturer"), model = Bios("SystemProductName"),
            keyLabel = keyName, verdict, durationMs = duration,
            reference = trial.Reference, gHelperLogOpened = logOpened, overflow = trial.Overflow,
            originalAction = OriginalAction.SelectedIndex switch { 1 => "observed", 2 => "not-observed", _ => "unknown" },
            actionNote = ActionNote.Text.Trim(),
            signals = trial.Samples.Select(s => new { s.Signal.Channel, s.Signal.Code, s.Signal.Source,
                sourceMatch = trial.SourceMatch(s.Signal.Source), s.Presses, s.Repeats, s.Releases,
                s.Pairs, s.LongestHoldMs, s.StillDown, s.Notifications }), warnings
        };
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        try { File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(report, options), new UTF8Encoding(false)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, ex.Message, Loc.T("SaveError")); }
    }
}
