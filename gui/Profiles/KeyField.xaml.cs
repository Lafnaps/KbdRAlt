// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace KbdRAlt.Config.Profiles;

public partial class KeyField : UserControl
{
    private bool multi;
    private readonly HashSet<int> down=new();
    private readonly List<int> pending=new();
    internal bool Listening { get; private set; }
    public string Value { get=>Codes.Text; set=>Codes.Text=value; }
    public KeyField() { InitializeComponent(); }
    public void Configure(string label,bool allowChord) {
        CancelRecording();
        Caption.Text=label;
        multi=allowChord;
        Record.ToolTip=Loc.T(multi?"ReplaceShortcut":"RetryPress");
        Pick.Content=(multi?"+ ":"")+Loc.T("List");
        string pickHint=Loc.T(multi?"AddFromList":"FromList");
        Pick.ToolTip=pickHint;
        AutomationProperties.SetName(Pick,label+" · "+pickHint);
        Update();
    }

    private void Update() {
        // A recording is a replacement. Keep the saved field intact until the last release.
        string keys=Listening?PendingCodes():Value;
        StopRecording.Visibility=Listening?Visibility.Visible:Visibility.Collapsed;
        Remove.Visibility=!Listening && Value.Length>0?Visibility.Visible:Visibility.Collapsed;
        Hint.Visibility=Listening?Visibility.Visible:Visibility.Collapsed;
        Hint.Text=Loc.T(pending.Count>0?"ReleaseToFinish":"CancelCapture");
        Record.SetResourceReference(BackgroundProperty,Listening?"SoftFill":"EditorFill");
        Record.SetResourceReference(BorderBrushProperty,Listening?"Accent":"Edge");
        string label;
        bool bad=false;
        try {
            var n=Keymap.Action(keys).Length;
            if(n>(multi?8:1) || (keys.Length>0 && n==0))throw new InvalidDataException();
            Scan.Text=n==0?"—":Presentation.Codes(keys);
            if(Listening && pending.Count==0)
                label=Loc.T(multi?"ComboNow":"PressNow");
            else label=n==0?Loc.T(multi?"StartCombo":"StartPress"):Presentation.Names(keys);
        } catch(InvalidDataException) {
            bad=true;
            Scan.Text="—";
            label=Loc.T(multi?"EightMax":"OneOnly");
        }
        Resolved.Text=label;
        Resolved.SetResourceReference(TextBlock.ForegroundProperty,bad?"Alert":"Accent");
        AutomationProperties.SetName(Record,Caption.Text+" · "+label);
    }
    private void Changed(object s,TextChangedEventArgs e) { if(IsInitialized)Update(); }
    private string PendingCodes()=>string.Join(" + ",pending.Select(Keymap.DisplayCode));

    // The list is the only way to append a single key to a chord.
    internal void InsertFromList(string code) {
        try {
            string next=multi && Value.Length>0 ? Value+" + "+code : code;
            if(Keymap.Action(next).Length>(multi?8:1))throw new InvalidDataException();
            Value=Presentation.Codes(next);
            Codes.CaretIndex=Value.Length;
        } catch(InvalidDataException) {
            ShowError(Loc.T(multi?"EightMax":"OneOnly"));
        }
    }
    private void ShowError(string reason) {
        Hint.Visibility=Visibility.Visible;
        Hint.Text=reason;
    }
    private void Back(object s,RoutedEventArgs e) {
        CancelRecording();
        string[] tokens=Value.Split(new[]{' ', '+', ','},StringSplitOptions.RemoveEmptyEntries);
        Value=multi?string.Join(" + ",tokens.SkipLast(1)):"";
    }
    private void ToggleCode(object s,RoutedEventArgs e) {
        CancelRecording();
        Codes.Visibility=Codes.IsVisible?Visibility.Collapsed:Visibility.Visible;
        if(Codes.IsVisible) { Codes.Focus(); Codes.SelectAll(); }
    }
    private void Capture(object s,RoutedEventArgs e)=>BeginRecording();
    private void StopCapture(object s,RoutedEventArgs e)=>CancelRecording();

    internal void BeginRecording() {
        if(Listening)return;
        Codes.Visibility=Visibility.Collapsed;
        Record.Focus();
        Listening=true;
        Update();
    }
    private void LostFocusOnRecord(object s,KeyboardFocusChangedEventArgs e)=>CancelRecording();
    internal void CancelRecording() {
        if(!Listening)return;
        Listening=false;
        pending.Clear();
        down.Clear();
        Update();
    }

    // Only the focused field in the active editor can receive these messages.
    // Wait for release so auto-repeat cannot bind a second key or trigger a button.
    internal void OnKey(int code,bool up,bool repeat) {
        if(!Listening)return;
        if((code&255) is 0 or 255) {
            CancelRecording();ShowError(Loc.T("NotSupported"));return;
        }
        if(!up) {
            if(repeat || !down.Add(code))return;
            // A remapped input can emit a whole chord. Never silently take its first key.
            if(!multi && pending.Count>0) {
                CancelRecording();
                ShowError(Loc.T("OneOnly")+" · "+Loc.T("FromList"));
                return;
            }
            if(pending.Count>=8) { CancelRecording();ShowError(Loc.T("EightMax"));return; }
            pending.Add(code);
            Update();
            return;
        }
        if(!down.Remove(code) || down.Count!=0 || pending.Count==0)return;
        Value=PendingCodes();
        CancelRecording();
    }
    private void Choose(object s,RoutedEventArgs e) {
        CancelRecording();
        var dialog=new KeyPicker{Owner=Window.GetWindow(this)};
        if(dialog.ShowDialog()==true && dialog.Result is string code)InsertFromList(code);
    }
}
