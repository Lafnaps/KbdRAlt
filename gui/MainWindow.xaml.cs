// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KbdRAlt.Config;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Rule> _rules = new();
    private bool _dirty;
    private bool _suppressEditorEvents;

    /// <summary>
    /// Outputs of the rules actually stored in the registry — i.e. the ones that can be
    /// affecting key capture right now. Deliberately NOT the edit buffer: rules the user
    /// has only just typed in are not installed and cannot be remapping anything yet.
    /// </summary>
    private HashSet<(ushort, bool)> _storedOutputs = new();

    public MainWindow()
    {
        InitializeComponent();
        Locale.Content=Loc.Languages[Loc.Code];
        RuleList.ItemsSource = _rules;
        RefreshDevices();
        RefreshStatus();
        LoadFromRegistry(quiet: true);
    }

    private bool Dirty
    {
        get => _dirty;
        set { _dirty = value; DirtyMark.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
    }

    private Rule? Selected => RuleList.SelectedItem as Rule;

    /// <summary>Snapshot what is now on disk, for the capture warning's basis.</summary>
    private void RememberAsStored()
        => _storedOutputs = new HashSet<(ushort, bool)>(
               _rules.SelectMany(r => r.Output).Select(o => (o.Scan, o.Extended)));

    // ------------------------------------------------------------- status

    private void RefreshStatus()
    {
        var s = SystemState.Query();
        var lines = new List<string>();
        var problems = new List<string>();

        lines.Add(s.ServiceInstalled
            ? Loc.F("Service",s.ServiceState)
            : Loc.T("Absent"));

        lines.Add($"UpperFilters: {(string.IsNullOrEmpty(s.UpperFilters) ? Loc.T("EmptyClassic") : s.UpperFilters)}");

        if (!s.ServiceInstalled)
            // Name something the user can actually reach. This tool is downloadable on its
            // own, so deploy.ps1 may well not exist anywhere on the machine.
            problems.Add(Loc.T("NoDriver"));
        else if (!s.FilterRegistered)
            problems.Add(Loc.T("MissingFilter"));
        else if (!s.FilterOrderCorrect)
            problems.Add(Loc.T("FilterOrder"));

        if (s.ScancodeMapPresent)
            problems.Add(Loc.T("ScanMap"));

        var ids = SystemState.Devices();
        bool live = s.ServiceState == "Running" && ids.Any(id => SystemState.Applied(id) is not null);
        BypassButton.IsEnabled = live;
        PreviewButton.IsEnabled = live;
        if (s.ServiceState == "Running" && !live)
            problems.Add(Loc.T("NoLive"));
        if (s.ServiceState == "Running") {
            foreach (var id in ids.Where(id => SystemState.Target == SystemState.Global || SystemState.Target == "Device:" + id)) {
                var active = SystemState.Applied(id);
                if (active is not null) lines.Add($"{id} · {active}");
            }
        }
        BypassButton.Content = SystemState.IsBypassed() ? Loc.T("ResumeRules") : Loc.T("StopRules");
        StatusText.Text = string.Join("    ·    ", lines);

        if (problems.Count > 0)
        {
            StatusHint.Text = string.Join("\n\n", problems);
            StatusHint.Visibility = Visibility.Visible;
            StatusBox.SetResourceReference(Border.BackgroundProperty,"WarningWash");
            StatusBox.SetResourceReference(Border.BorderBrushProperty,"Warning");
        }
        else
        {
            StatusHint.Visibility = Visibility.Collapsed;
            StatusBox.SetResourceReference(Border.BackgroundProperty,"CardFill");
            StatusBox.SetResourceReference(Border.BorderBrushProperty,"Line");
        }
    }

    // ------------------------------------------------------- load and save

    private void LoadFromRegistry(bool quiet)
    {
        var blob = SystemState.ReadBlob();
        _rules.Clear();
        _storedOutputs.Clear();

        if (blob is null)
        {
            if (!quiet)
                MessageBox.Show(this,
                    SystemState.Target == SystemState.Global ? Loc.T("NoTable") : Loc.T("NoLocal"),
                    "kbdralt", MessageBoxButton.OK, MessageBoxImage.Information);
            Dirty = false;
            return;
        }

        var parsed = BlobSerializer.TryParse(blob, out var problem);
        if (parsed is null)
        {
            MessageBox.Show(this,
                Loc.T("Rejected")+"\n\n"
                + Loc.F("BuildNew",problem),
                "kbdralt", MessageBoxButton.OK, MessageBoxImage.Warning);
            Dirty = false;
            return;
        }

        foreach (var r in parsed) _rules.Add(r);
        RememberAsStored();
        Dirty = false;
        if (_rules.Count > 0) RuleList.SelectedIndex = 0;

        // Belt and braces: TryParse now mirrors the driver's checks, but the validator is
        // the authority on what Save would accept. If the two ever drift apart, say so
        // rather than presenting a table the driver is quietly discarding as the live one.
        var errors = RuleValidator.Validate(_rules);
        if (errors.Count > 0)
        {
            MessageBox.Show(this,
                Loc.T("TableProblems")+"\n\n • "
                + string.Join("\n • ", errors)
                + "\n\n"+Loc.T("FixTable"),
                "kbdralt", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        CommitEditor();

        var errors = RuleValidator.Validate(_rules);
        if (errors.Count > 0)
        {
            MessageBox.Show(this,
                Loc.T("RejectTable")+"\n\n • "
                + string.Join("\n • ", errors),
                "kbdralt", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        byte[] blob;
        try { blob = BlobSerializer.Serialize(_rules); }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "kbdralt", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (!TryWrite(blob)) return;

        Dirty = false;
        RememberAsStored();
        StatusHintPreview.Text = Loc.T("Saved");
        RefreshStatus();
    }

    private bool TryWrite(byte[]? blob, string? operation = null)
    {
        if (SystemState.Write(operation ?? (blob is null ? "reset" : "save"), blob, out var error)) return true;
        MessageBox.Show(this, error, "KbdRAlt", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }
    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, Loc.T("ResetAsk"),
            "KbdRAlt", MessageBoxButton.OKCancel) != MessageBoxResult.OK || !TryWrite(null)) return;
        LoadFromRegistry(true);
        RefreshStatus();
    }
    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        CommitEditor();
        var errors = RuleValidator.Validate(_rules);
        if (errors.Count != 0) { MessageBox.Show(this, string.Join("\\n", errors)); return; }
        if (TryWrite(BlobSerializer.Serialize(_rules), "preview"))
            StatusHintPreview.Text = Loc.T("PreviewHelp");
        RefreshStatus();
    }
    private void Bypass_Click(object sender, RoutedEventArgs e)
    {
        if (TryWrite(null, SystemState.IsBypassed() ? "enable" : "bypass")) RefreshStatus();
    }
    private bool _loadingProfiles;
    private void RefreshDevices()
    {
        _loadingProfiles = true;
        var profiles = new[] {SystemState.Global}.Concat(SystemState.Devices().Select(id => "Device:" + id)).ToArray();
        Profiles.ItemsSource = profiles;
        Profiles.SelectedItem = SystemState.Target;
        _loadingProfiles = false;
    }
    private void Refresh_Click(object sender, RoutedEventArgs e) { RefreshDevices(); RefreshStatus(); }
    private void Advanced_Click(object sender, RoutedEventArgs e) {
        new Profiles.ProfileWindow { Owner = this }.ShowDialog();
        RefreshLabels();
    }
    private void Locale_Click(object sender,RoutedEventArgs e) =>
        Config.Language.Open(Locale,code=>{
            var saved=Config.Language.Change(code);
            RefreshLabels();
            if(!saved)StatusHintPreview.Text=Loc.T("LanguageSaveError");
        },below:true);
    private void RefreshLabels() {
        Locale.Content=Loc.Languages[Loc.Code];
        foreach(var rule in _rules)rule.RaiseSummary();
        if(Selected is Rule r) {
            UpdateModeHint(r.Mode);
            InputName.Text=ScanCodes.NameOf(r.Input.Scan,r.Input.Extended)??Loc.T("Unnamed");
            OutputList.Items.Refresh();
        }
        RefreshStatus();
    }
    private void KeyProbe_Click(object sender, RoutedEventArgs e) => new KeyProbe.KeyProbeWindow { Owner = this }.ShowDialog();
    private void Profile_Click(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingProfiles || Profiles.SelectedItem is not string profile || profile == SystemState.Target) return;
        if (Dirty && MessageBox.Show(this, Loc.T("DiscardSwitch"), "KbdRAlt", MessageBoxButton.OKCancel) != MessageBoxResult.OK) {
            RefreshDevices(); return;
        }
        SystemState.Target = profile;
        LoadFromRegistry(true);
        RefreshStatus();
    }

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (Dirty && MessageBox.Show(this,
                Loc.T("DiscardReload"),
                "kbdralt", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        RefreshStatus();
        LoadFromRegistry(quiet: false);
    }

    private void Defaults_Click(object sender, RoutedEventArgs e)
    {
        if (Dirty && MessageBox.Show(this,
                Loc.T("DefaultsAsk"),
                "kbdralt", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        _rules.Clear();

        // Exactly the rule the driver falls back to on its own, and nothing else. This
        // button used to add a CapsLock remap as well — one person's keyboard layout
        // presented as the product default, which takes a key away from anyone who presses
        // a button labelled "Defaults" to get back to a known state.
        var chord = new Rule { Input = new KeyRef(0x38, true), Mode = RuleMode.Chord };
        chord.Output.Add(new KeyRef(0x38, false));   // LAlt
        chord.Output.Add(new KeyRef(0x2A, false));   // LShift
        _rules.Add(chord);

        Dirty = true;
        RuleList.SelectedIndex = 0;
    }

    // -------------------------------------------------------------- rules

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        CommitEditor();

        // Ask for the key FIRST. Adding a placeholder rule and then opening the dialog
        // would leave an unusable "00 → chord : (empty)" row behind if the user cancels,
        // along with a dirty marker for a change they explicitly declined.
        var key = CaptureKey(isInputKey: true);
        if (key is null) return;

        var r = new Rule { Input = key, Mode = RuleMode.Chord };
        _rules.Add(r);
        Dirty = true;
        RuleList.SelectedItem = r;
    }

    private void RemoveRule_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } r) return;
        _rules.Remove(r);
        Dirty = true;
    }

    private void RuleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Commit edits from the rule we are leaving, not the one we arrived at.
        if (e.RemovedItems.Count > 0 && e.RemovedItems[0] is Rule prev) CommitEditor(prev);
        BindEditor(Selected);
    }

    private void BindEditor(Rule? r)
    {
        _suppressEditorEvents = true;
        try
        {
            Editor.IsEnabled = r is not null;
            if (r is null)
            {
                InputBox.Text = "";
                InputName.Text = "";
                OutputList.ItemsSource = null;
                return;
            }

            ClearInputError();
            InputBox.Text = r.Input.Code;
            InputName.Text = ScanCodes.NameOf(r.Input.Scan, r.Input.Extended) ?? Loc.T("Unnamed");
            ModeBox.SelectedIndex = (int)r.Mode;
            UpdateModeHint(r.Mode);
            OutputList.ItemsSource = r.Output;
        }
        finally { _suppressEditorEvents = false; }
    }

    private void UpdateModeHint(RuleMode mode)
        => ModeHint.Text = mode == RuleMode.Chord
            ? Loc.T("ClassicChordHelp")
            : Loc.T("ClassicRemapHelp");

    private void CommitEditor(Rule? target = null)
    {
        target ??= Selected;
        if (target is null || _suppressEditorEvents) return;
        ApplyInputText(target);
    }

    private void ApplyInputText(Rule r)
    {
        var parsed = ParseCode(InputBox.Text);
        if (parsed is null) return;
        if (r.Input.Scan != parsed.Scan || r.Input.Extended != parsed.Extended)
        {
            r.Input = parsed;
            r.RaiseSummary();
            Dirty = true;
        }
    }

    private void InputBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressEditorEvents || Selected is not { } r) return;

        var parsed = ParseCode(InputBox.Text);
        if (parsed is null)
        {
            // Report inline, never with a MessageBox.
            //
            // A modal dialog opened from LostFocus is entered during the mouse-DOWN of
            // whatever button the user clicked, so it eats the matching mouse-up: the
            // click never reaches Save, and the button can stay visually latched. The
            // user sees no confirmation and no error about what they actually clicked.
            ShowInputError(Loc.F("BadScan",InputBox.Text));
            return;
        }

        ClearInputError();
        ApplyInputText(r);
        BindEditor(r);
    }

    private void ShowInputError(string message)
    {
        InputName.Text = message;
        InputName.SetResourceReference(TextBlock.ForegroundProperty,"Alert");
        InputBox.SetResourceReference(TextBox.BorderBrushProperty,"Alert");
        InputBox.BorderThickness = new Thickness(1.6);
    }

    private void ClearInputError()
    {
        InputName.SetResourceReference(TextBlock.ForegroundProperty,"Secondary");
        InputBox.ClearValue(BorderBrushProperty);
        InputBox.ClearValue(Control.BorderThicknessProperty);
    }

    private void ModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEditorEvents || Selected is not { } r) return;
        var mode = (RuleMode)Math.Max(0, ModeBox.SelectedIndex);
        if (r.Mode == mode) return;
        r.Mode = mode;
        UpdateModeHint(mode);
        Dirty = true;
    }

    // ------------------------------------------------------------ outputs

    private void AddOutput_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } r) return;
        if (r.Output.Count >= Limits.MaxOutPerRule)
        {
            MessageBox.Show(this, Loc.F("OutputLimit",Limits.MaxOutPerRule),
                "kbdralt", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var key = CaptureKey(isInputKey: false);
        if (key is null) return;
        r.Output.Add(key);
        r.RaiseSummary();
        Dirty = true;
    }

    private void RemoveOutput_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } r || OutputList.SelectedItem is not KeyRef k) return;
        r.Output.Remove(k);
        r.RaiseSummary();
        Dirty = true;
    }

    private void MoveOutputUp_Click(object sender, RoutedEventArgs e) => MoveOutput(-1);
    private void MoveOutputDown_Click(object sender, RoutedEventArgs e) => MoveOutput(+1);

    private void MoveOutput(int delta)
    {
        if (Selected is not { } r || OutputList.SelectedItem is not KeyRef k) return;
        int i = r.Output.IndexOf(k), j = i + delta;
        if (i < 0 || j < 0 || j >= r.Output.Count) return;
        r.Output.Move(i, j);
        OutputList.SelectedIndex = j;
        r.RaiseSummary();
        Dirty = true;
    }

    // ------------------------------------------------------------ capture

    private void CaptureInput_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } r) return;
        var key = CaptureKey(isInputKey: true);
        if (key is null) return;
        r.Input = key;
        r.RaiseSummary();
        Dirty = true;
        BindEditor(r);
    }

    /// <summary>
    /// Shows the capture dialog. Returns null if the user cancelled.
    /// </summary>
    /// <param name="isInputKey">
    /// True when choosing a rule's INPUT. The "this key is already remapped" warning only
    /// makes sense there. When picking an OUTPUT the user is deliberately naming a key to
    /// emit, and telling them to "edit the existing rule instead" would be wrong advice.
    /// </param>
    private KeyRef? CaptureKey(bool isInputKey)
    {
        // Only rules actually stored in the registry can be remapping the keyboard right
        // now, so only those form a basis for the warning. Using the edit buffer would
        // accuse unsaved rules of interfering when they are not installed at all.
        var basis = isInputKey ? _storedOutputs : null;

        var dlg = new CaptureWindow(basis) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.Result_Key : null;
    }

    // ------------------------------------------------------------- helpers

    /// <summary>Parses "3A" or "E0:38". Returns null when the text is not a valid code.</summary>
    private static KeyRef? ParseCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        bool ext = false;

        if (t.StartsWith("E0:", StringComparison.OrdinalIgnoreCase))
        {
            ext = true;
            t = t[3..].Trim();
        }

        if (!ushort.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var scan))
            return null;
        if (scan == 0 || scan > 0xFF) return null;

        return new KeyRef(scan, ext);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (Dirty &&
            MessageBox.Show(this, Loc.T("ExitAsk"),
                "kbdralt", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            e.Cancel = true;
        }
        base.OnClosing(e);
    }
}
