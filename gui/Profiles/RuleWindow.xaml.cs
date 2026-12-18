// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace KbdRAlt.Config.Profiles;

public partial class RuleWindow : Window
{
    private readonly KeyboardProfile profile;
    private readonly Binding? original;
    private readonly string layer;
    internal Binding? Result { get; private set; }

    internal RuleWindow(KeyboardProfile profile,string layer,List<string> layers,Binding? original,Binding? inherited=null) {
        this.profile=profile; this.layer=layer; this.original=original;
        InitializeComponent();
        MaxHeight=Math.Max(MinHeight,SystemParameters.WorkArea.Height-16);
        Heading.Text=Loc.T(original!=null?"EditBinding":inherited!=null?"OverrideBinding":"NewBinding");
        Done.Content=Loc.T(original==null?"AddBinding":"Done");
        Scope.Text=Presentation.Profile(profile)+"   /   "+Presentation.Layer(layer);
        Delete.Visibility=original==null?Visibility.Collapsed:Visibility.Visible;
        var source=original??inherited??new Binding { Mode=MappingMode.Remap };
        Input.Configure(Loc.T("Source"),false);
        Hold.Configure(Loc.T("LongPress"),true);
        Input.Value=source.Key; Output.Value=source.Output; Hold.Value=source.LongOutput;
        Delay.Text=source.ThresholdMs.ToString();
        Target.ItemsSource=layers.Skip(1).ToDictionary(k=>k,Presentation.Layer);
        Target.SelectedValue=source.TargetLayer;
        if(Target.SelectedIndex<0) Target.SelectedIndex=0;
        Mode.ItemsSource=new Dictionary<MappingMode,string>(Presentation.Modes) {
            [MappingMode.Layer]=Loc.T("LayerMode"), [MappingMode.TapHold]=Loc.T("DualMode")
        };
        Mode.SelectedValue=source.Mode;
        // Code edits, list picks and threshold changes bypass the keyboard-message filter.
        AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>Problem.Visibility=Visibility.Collapsed));
        Target.SelectionChanged+=(_,_)=>Problem.Visibility=Visibility.Collapsed;
        Loaded+=(_,_)=>{
            ComponentDispatcher.ThreadFilterMessage+=FilterEditorKey;
            if(source.Key.Length==0)Input.BeginRecording();
            else Input.Record.Focus();
        };
        Deactivated+=(_,_)=>StopListening();
        Closed+=(_,_)=>{
            ComponentDispatcher.ThreadFilterMessage-=FilterEditorKey;
            StopListening();
        };
    }

    private void StopListening() {
        Input.CancelRecording();
        Output.CancelRecording();
        Hold.CancelRecording();
    }

    // Read the scan code and E0 flag from this window's own WM_KEY / WM_SYSKEY messages.
    // No global hook, layout conversion or recording when focus leaves the field.
    private void FilterEditorKey(ref MSG message,ref bool handled) {
        if(handled || !IsActive || message.message is not (0x100 or 0x101 or 0x104 or 0x105)
            || message.hwnd!=new WindowInteropHelper(this).Handle)return;
        var field=Input.Listening?Input:Output.Listening?Output:Hold.Listening?Hold:null;
        if(field==null || !field.IsVisible || !field.Record.IsKeyboardFocused)return;
        handled=true;
        Problem.Visibility=Visibility.Collapsed;
        long flags=message.lParam.ToInt64();
        field.OnKey((int)((flags>>16)&0x1ff),message.message is 0x101 or 0x105,(flags&(1L<<30))!=0);
    }
    private void ModeChanged(object sender,SelectionChangedEventArgs e) {
        if(Mode.SelectedValue is not MappingMode m)return;
        Problem.Visibility=Visibility.Collapsed;
        Output.Visibility=m is MappingMode.Chord or MappingMode.Remap or MappingMode.TapHold ? Visibility.Visible:Visibility.Collapsed;
        Output.Configure(m==MappingMode.TapHold?Loc.T("ShortPress"):m==MappingMode.Remap?Loc.T("Destination"):Loc.T("Combination"),m!=MappingMode.Remap);
        Hold.Visibility=Threshold.Visibility=m==MappingMode.TapHold?Visibility.Visible:Visibility.Collapsed;
        Switch.Visibility=m==MappingMode.Layer?Visibility.Visible:Visibility.Collapsed;
        Hint.Text=m switch {
            MappingMode.Standard=>Loc.T("NormalHint"),
            MappingMode.Remap=>Loc.T("SingleHint"),
            MappingMode.Chord=>Loc.T("ChordHint"),
            MappingMode.Layer=>Loc.T("LayerHint"),
            _=>Loc.T("DualHint")
        };
    }
    internal Binding Build() => Draft.Create(Input.Value,(MappingMode)Mode.SelectedValue,Output.Value,Hold.Value,
        Delay.Text,layer,Target.SelectedValue as string,profile.Rules.Where(b=>b!=original));
    private void Accept(object sender,RoutedEventArgs e) {
        try {
            Result=Build();
            DialogResult=true;
        } catch(InvalidDataException ex) {
            Problem.Text=ex.Message;
            Problem.Visibility=Visibility.Visible;
        }
    }
    private void Delete_Click(object sender,RoutedEventArgs e) {
        if(MessageBox.Show(this,Loc.T("DeleteConfirm"),
            Loc.T("DeleteTitle"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes) {
            Result=null; DialogResult=true;
        }
    }
}
