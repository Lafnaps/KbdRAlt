// SPDX-License-Identifier: AGPL-3.0-or-later
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace KbdRAlt.Config.KeyProbe;

public partial class M4ReleaseWindow : Window
{
    private readonly Stopwatch watch = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private HwndSource? windowSource;
    private M4ReleaseTrial? trial;
    private RawProbe? raw;
    private ProbeSource? source;
    private M4Result? result;
    private string? warning;
    private bool Running => trial is { Phase: not M4Phase.Done };

    public M4ReleaseWindow()
    {
        InitializeComponent();
        timer.Tick += (_, _) => Tick();
        SourceInitialized += (_, _) => {
            windowSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            windowSource?.AddHook(OnMessage);
        };
        Deactivated += (_, _) => { if (Running) Stop("focus-lost"); };
        Closed += (_, _) => { Cleanup(); windowSource?.RemoveHook(OnMessage); };
        PreviewKeyDown += (_, e) => { if (Running) e.Handled = true; };
        PreviewKeyUp += (_, e) => { if (Running) e.Handled = true; };
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (Running) return;
        trial = new(); result = null; source = null; warning = null;
        watch.Restart();
        try
        {
            raw = new RawProbe(new WindowInteropHelper(this).Handle, Receive, message => warning = message);
            source = raw.M4Source;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        { warning = ex.Message; Stop("device-error"); return; }
        if (warning != null) { Stop("device-error"); return; }
        if (source == null) { Stop("target-not-found"); return; }
        watch.Restart(); // Start the baseline after registration.
        StartButton.IsEnabled = ExportButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        Details.Text = Loc.T("OptionalMark");
        ShowPhase(); timer.Start();
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0xff && wParam == 0 && IsActive && Running)
        {
            raw?.Read(lParam);
            if (warning != null) Stop("read-error");
            else if (trial!.Phase == M4Phase.Done) Finish();
        }
        return 0;
    }

    private void Receive(ReadOnlyMemory<byte> batch, int width) => trial?.Receive(watch.ElapsedMilliseconds, batch, width);
    private void Tick()
    {
        if (!Running) return;
        var last = trial!.Phase;
        trial.Advance(watch.ElapsedMilliseconds);
        if (trial.Phase == M4Phase.Done) { Finish(); return; }
        if (trial.Phase != last) ShowPhase();
        Counter.Text = Loc.F("NextCue",Math.Max(0, trial.DueMs - watch.ElapsedMilliseconds) / 1000.0);
    }
    private void ShowPhase()
    {
        var t = trial!;
        Counter.Text = "";
        MarkButton.IsEnabled = t.Rounds.Count > 0 && t.Rounds[^1].MouseMarkerMs == null;
        Step.Text = t.Phase == M4Phase.Baseline ? Loc.T("Baseline") :
            Loc.F("Round",t.Rounds.Count,t.Rounds[^1].RequestedMs / 1000);
        Cue.Text = t.Phase switch {
            M4Phase.Baseline => Loc.T("KeepUp"),
            M4Phase.Hold => Loc.T("HoldM4"),
            _ => Loc.T("ReleaseM4")
        };
    }
    private void Mark_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!Running) return;
        trial!.MarkRelease(watch.ElapsedMilliseconds);
        MarkButton.IsEnabled = false;
        e.Handled = true;
    }
    private void Stop_Click(object sender, RoutedEventArgs e) => Stop("stopped");
    private void Stop(string reason)
    {
        trial?.Stop(reason, watch.ElapsedMilliseconds);
        Finish();
    }
    private void Cleanup() { timer.Stop(); raw?.Dispose(); raw = null; watch.Stop(); }
    private void Finish()
    {
        Cleanup();
        result = trial!.Evaluate();
        StartButton.IsEnabled = ExportButton.IsEnabled = true;
        MarkButton.IsEnabled = StopButton.IsEnabled = false;
        Step.Text = Loc.T("Result");
        Counter.Text = Loc.F("Frames",trial.Frames.Count);
        Cue.Text = result.Status switch {
            "release-candidate" => Loc.T("Candidate"),
            "no-repeatable-release" => Loc.T("NotRepeatable"),
            "missing-m4" => Loc.T("MissingM4"),
            "marker-off-cue" => Loc.T("OffCue"),
            "timing-gap" => Loc.T("TimingGap"),
            "capture-limit" => Loc.T("CaptureLimit"),
            "focus-lost" => Loc.T("LostFocus"),
            "stopped" => Loc.T("Stopped"),
            "target-not-found" => Loc.T("MissingCollection"),
            _ => Loc.T("ReadError")
        };
        Details.Text = result.Status switch {
            "release-candidate" => result.PressCodeAtEveryPress ?
                Loc.T("ConfirmedPress") :
                Loc.T("ReleaseOnly"),
            "target-not-found" => Loc.T("Collection"),
            "no-repeatable-release" => Loc.T("M4Received"),
            "focus-lost" => Loc.T("DisableM4"),
            _ => warning ?? Loc.T("Retry")
        };
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (result == null || trial == null) return;
        var dialog = new SaveFileDialog { FileName = "kbdralt-M4-release.json", Filter = "JSON (*.json)|*.json", DefaultExt = ".json" };
        if (dialog.ShowDialog(this) != true) return;
        var data = new {
            schemaVersion = 1, probe = "KbdRAlt-M4Release",
            manufacturer = KeyProbeWindow.Bios("SystemManufacturer"), model = KeyProbeWindow.Bios("SystemProductName"),
            keyLabel = "M4", source, durationMs = trial.FinishedMs, trial.StopReason, result, warning,
            rounds = trial.Rounds, frames = trial.Frames
        };
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        try { File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(data, options)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, ex.Message, Loc.T("SaveError")); }
    }
}
