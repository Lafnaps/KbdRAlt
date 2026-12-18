// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace KbdRAlt.Config.Profiles;

public partial class ProfileWindow : Window
{
    private Keymap set = new();
    private Guid revision;
    private string saved = "";
    private bool binding, ready, offline=true, paused, compact, changed;
    private KeyboardProfile Selected => Profiles.SelectedValue as KeyboardProfile ?? set.Global;
    private string Layer => Layers.SelectedValue as string ?? "Base";
    private sealed record Scenario(Binding Rule,string Title);
    private sealed record Scope(KeyboardProfile Profile,string Title);
    private static Visibility ShowIf(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    private readonly DispatcherTimer refresh=new(){Interval=TimeSpan.FromSeconds(1)};
    private int remaining;

    public ProfileWindow() {
        InitializeComponent();
        Width=Math.Clamp(SystemParameters.WorkArea.Width-24,MinWidth,Width);
        Height=Math.Clamp(SystemParameters.WorkArea.Height-24,MinHeight,Height);
        ShowTheme();
        Navigation.SelectedIndex=0;
        Loaded+=(_,_)=>Guard(LoadSaved);
        refresh.Tick+=(_,_)=> {
            if(--remaining<=0) refresh.Stop();
            Guard(RefreshState);
        };
        Deactivated+=(_,_)=>StopSearchCapture();
        Closed+=(_,_)=>{StopSearchCapture();refresh.Stop();};
    }
    private void Guard(Action run) {
        try { run(); } catch(Exception ex) {
            MessageBox.Show(this,ex.Message,"KbdRAlt",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
    private void WindowSizeChanged(object s,SizeChangedEventArgs e) {
        compact=ActualWidth<950;
        SearchBar.Width=compact?260:305;
        var shortWindow=ActualHeight<520;
        Logo.Margin=shortWindow?new Thickness(6,7,0,7):new Thickness(6,20,0,20);
        Preferences.Margin=new Thickness(4,0,4,shortWindow?8:20);
        StatusPanel.Margin=shortWindow?new Thickness(6,0,0,6):new Thickness(6,0,0,12);
        Side.Width=new GridLength(compact?74:202);
        LanguageLabel.Visibility=ThemeLabel.Visibility=Brand.Visibility=State.Visibility=ShowIf(!compact);
        foreach(ListBoxItem item in Navigation.Items)
            ((StackPanel)item.Content).Children[1].Visibility=ShowIf(!compact);
        Body.Margin=ActualHeight<600 || compact?new Thickness(16):new Thickness(28,24,28,24);
        StatusPanel.HorizontalAlignment=compact?HorizontalAlignment.Center:HorizontalAlignment.Left;
        PauseLabel();
    }
    private void Language_Click(object sender,RoutedEventArgs e) =>
        Config.Language.Open(SwitchLanguage,code=>Guard(()=>SwitchTo(code)));

    internal void SwitchTo(string code) {
        if(code==Loc.Code)return;
        var selected=(Rules.SelectedItem as RuleRow)?.Rule;
        var profile=Selected;
        var layer=Layer;
        var example=Example.SelectedValue;
        var sequence=Sequence.Text;
        var device=Devices.Text;
        var pendingLayer=LayerName.Text;
        var pendingProfile=NewProfileName.Text;
        bool savedLanguage=Config.Language.Change(code);
        ShowTheme();
        ShowPage();
        if(ready) {
            BindAll(profile,layer);
            if(exactKey is ushort key)ShowKeySearch(key);
            Rules.SelectedItem=Rules.Items.Cast<RuleRow>().FirstOrDefault(r=>r.Rule==selected);
            Example.SelectedValue=example;
            Sequence.Text=sequence;
            if(profile!=set.Global || device.Length>0)Devices.Text=device;
            LayerName.Text=pendingLayer;
            NewProfileName.Text=pendingProfile;
        }
        RefreshState();
        if(!savedLanguage)Status.Text=Loc.T("LanguageSaveError");
    }
    private void Theme_Click(object sender,RoutedEventArgs e) => OpenThemes();
    internal ContextMenu OpenThemes() =>
        ChoiceMenu.Open(SwitchTheme,new Dictionary<ThemeMode,string> {
            [ThemeMode.System]=Loc.T("SystemTheme"),[ThemeMode.Light]=Loc.T("Light"),[ThemeMode.Dark]=Loc.T("Dark")
        },Appearance.Mode,mode=>Guard(()=>SelectTheme(mode)));

    internal void SelectTheme(ThemeMode mode) {
        bool persisted=Appearance.Select(mode);
        ShowTheme();
        if(!persisted)Status.Text=Loc.T("ThemeSaveError");
    }
    private void ShowTheme() {
        LanguageLabel.Text=Loc.Languages[Loc.Code];
        var mode=Appearance.Mode;
        Sun.Visibility=ShowIf(mode==ThemeMode.Light);
        Moon.Visibility=ShowIf(mode==ThemeMode.Dark);
        Monitor.Visibility=ShowIf(mode==ThemeMode.System);
        ThemeLabel.Text=Loc.T(mode switch {ThemeMode.Light=>"Light",ThemeMode.Dark=>"Dark",_=>"SystemTheme"});
        SwitchLanguage.ToolTip=Loc.T("Language")+" · "+LanguageLabel.Text;
        SwitchTheme.ToolTip=mode==ThemeMode.System?Loc.T("SystemThemeHelp"):Loc.T("Theme")+" · "+ThemeLabel.Text;
        System.Windows.Automation.AutomationProperties.SetName(SwitchLanguage,Loc.T("Language")+" · "+LanguageLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(SwitchTheme,Loc.T("Theme")+" · "+ThemeLabel.Text);
    }
    private void PauseLabel() {
        string action=paused?Loc.T("Resume"):Loc.T("Pause");
        Pause.Content=compact?(paused?"▶":"Ⅱ"):action;
        System.Windows.Automation.AutomationProperties.SetName(Pause,action);
    }
    private void RefreshState() {
        offline=ProfileStore.Boot==null;
        paused=!offline && SystemState.IsBypassed();
        State.Text=offline?Loc.T("Offline"):paused?Loc.T("Paused"):Loc.T("Running");
        StateDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,offline?"Offline":paused?"Warning":"Success");
        StateDot.ToolTip=StatusPanel.ToolTip=State.Text;
        Pause.IsEnabled=!offline;
        Pause.ToolTip=Loc.T(offline?"DriverRequired":"PauseHint");
        Trial.ToolTip=Loc.T(offline?"DriverRequired":"TrialHelp");
        ApplyButton.ToolTip=Loc.T(offline?"DriverRequired":"ApplyHelp");
        PauseLabel();
        Undo.IsEnabled=!offline && ProfileStore.HasHistory;
        Review.IsEnabled=ready;
        Trial.IsEnabled=ApplyButton.IsEnabled=ready && !offline;
        Status.Text=ProfileStore.Status();
    }
    private void Mark() {
        if(binding)return;
        set.Name=SetName.Text;
        changed=set.ToJson()!=saved;
        SavedState.Text=changed?Loc.T("Dirty"):Loc.T("SetPrefix")+(set.Name=="My keyboards"?Loc.T("MyKeyboards"):set.Name);
        SavedState.SetResourceReference(TextBlock.ForegroundProperty,changed?"Accent":"Ink");
    }
    private void NameChanged(object s,TextChangedEventArgs e) {if(ready)Mark();}
    private bool Discard()=> !changed || MessageBox.Show(this,Loc.T("Discard"),"KbdRAlt",
        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;

    private void LoadSaved() {
        // Never allow a failed read to turn into a save of an empty document.
        ready=false;
        Review.IsEnabled=Trial.IsEnabled=ApplyButton.IsEnabled=false;
        RefreshState();
        set=ProfileStore.Read(out revision); saved=set.ToJson();
        BindAll();
        ready=true;
        RefreshState();
    }
    internal void BindDocument(Keymap document) {
        document.Compile();
        foreach(var k in document.Keyboards) k.Devices.Clear();
        set=document;
        BindAll();
        Navigation.SelectedIndex=0;
        Status.Text=set.Keyboards.Count>0?Loc.T("LinkReminder"):
            offline?Loc.T("OfflineHelp"):Loc.T("Review");
    }
    private void BindAll(KeyboardProfile? target=null,string? layer=null) {
        binding=true;
        try {
            Profiles.ItemsSource=new[]{set.Global}.Concat(set.Keyboards)
                .Select(p=>new Scope(p,Presentation.Profile(p))).ToArray();
            Profiles.SelectedValue=target ?? set.Global;
            Layers.ItemsSource=set.Layers.ToDictionary(k=>k,Presentation.Layer);
            Layers.SelectedValue=layer ?? "Base";
            SetName.Text=set.Name;
            if(target==null) { NewProfileName.Clear(); LayerName.Clear(); SearchBox.Clear(); }
        } finally { binding=false; }
        RefreshGrid();
        Mark();
    }
    private void Navigate(object s,SelectionChangedEventArgs e)=>ShowPage();
    private void ShowPage() {
        if(RulesPage==null)return;
        var page=Navigation.SelectedIndex;
        RulesPage.Visibility=NewRule.Visibility=SearchBar.Visibility=ShowIf(page==0);
        if(page!=0)StopSearchCapture();
        Effective.Visibility=ShowIf(page==0 && (Selected!=set.Global || Layer!="Base"));
        TestBlock.Visibility=ShowIf(page==2);
        DevicesPage.Visibility=ShowIf(page==1);
        TestPage.Visibility=ShowIf(page==2);
        FilesPage.Visibility=ShowIf(page==3);
        ScopeBar.Visibility=ShowIf(page!=3);
        LayerBlock.Visibility=ShowIf(page!=2);
        (PageHeading.Text,Subtitle.Text)=page switch {
            1=>(Loc.T("Profiles"),Loc.T("ProfilesSubtitle")),
            2=>(Loc.T("Test"),Loc.T("TestSubtitle")),
            3=>(Loc.T("Sets"),Loc.T("SetsSubtitle")),
            _=>(Loc.T("Bindings"),Loc.T("BindingsSubtitle"))
        };
    }
    private void ScopeChanged(object s,SelectionChangedEventArgs e) {
        if(binding || !IsLoaded)return;
        LayerName.Clear();
        Guard(RefreshGrid);
    }
    private void RefreshGrid() {
        var profile=Selected;
        var layer=Layer;
        var global=profile==set.Global;
        IEnumerable<RuleRow> rows=profile.Rules.Where(r=>r.Layer==layer).Select(r=>new RuleRow(r));
        Effective.IsEnabled=!global || layer!="Base";
        Effective.Visibility=ShowIf(Effective.IsEnabled && Navigation.SelectedIndex==0);
        if(Effective.IsEnabled && Effective.IsChecked==true) {
            // Overlay by scan code in the same precedence order as Keymap.Find.
            var entries=new Dictionary<ushort,RuleRow>();
            foreach(var level in new[]{"Base",layer}.Distinct())
                foreach(var source in new[]{set.Global,profile}.Distinct())
                    foreach(var r in source.Rules.Where(r=>r.Layer==level))
                        entries[Keymap.Code(r.Key)]=new RuleRow(r,source==profile && level==layer ? "" :
                            Presentation.Profile(source)+" / "+Presentation.Layer(level));
            rows=entries.Values;
        }
        visibleScope=rows.ToArray();
        FilterRules();
        ShowKeyboards(profile,profile.Devices.FirstOrDefault()??"");
        Rename.IsEnabled=layer!="Base";
        var samples=profile.Rules.Concat(set.Global.Rules).Where(r=>r.Layer=="Base").DistinctBy(r=>Keymap.Code(r.Key))
            .Select(r=>new Scenario(r,Presentation.Names(r.Key)+"   ·   "+Presentation.Modes[r.Mode])).ToArray();
        Example.ItemsSource=samples;
        Example.SelectedIndex=samples.Length>0?0:-1;
        QuickTest.Visibility=ShowIf(samples.Length>0);
        TestBlock.IsEnabled=samples.Length>0;
        Simulation.Clear();
    }
    private bool syncingDevice;
    private void ShowKeyboards(KeyboardProfile profile,string id) {
        bool global=profile==set.Global;
        var list=KeyboardNames.List(profile.Devices.Concat(SystemState.Devices()));
        LinkActions.Visibility=ShowIf(!global);
        Bindings.Visibility=ShowIf(!global || list.Length>0);
        Devices.IsReadOnly=global;
        KeyboardList.ToolTip=Devices.ToolTip=Loc.T(global?"GlobalHelp":"DeviceHint");
        Bound.Text=global?Loc.T("GlobalHelp"):profile.Devices.Count==0?Loc.T("Unbound"):
            Loc.T("Linked")+string.Join(", ",list.Take(profile.Devices.Count).Select(c=>c.Title));
        syncingDevice=true;
        try {
            KeyboardList.ItemsSource=list;
            var chosen=list.FirstOrDefault(c=>StringComparer.OrdinalIgnoreCase.Equals(id,c.Id));
            if(global)chosen??=list.FirstOrDefault();
            KeyboardList.SelectedItem=chosen;
            Devices.Text=chosen?.Id??(global?"":id);
        } finally {syncingDevice=false;}
        UpdateDeviceActions();
    }
    private void UpdateDeviceActions() {
        var id=Devices.Text.Trim();
        UnlinkDevice.IsEnabled=Selected.Devices.Contains(id,StringComparer.OrdinalIgnoreCase);
        LinkDevice.IsEnabled=Selected!=set.Global && id.Length is >0 and <=200 && !id.Any(char.IsControl) &&
            !set.Keyboards.Any(p=>p.Devices.Contains(id,StringComparer.OrdinalIgnoreCase));
        LinkDevice.ToolTip=Loc.T(LinkDevice.IsEnabled || id.Length==0?"DeviceHint":"CheckDevice");
        UnlinkDevice.ToolTip=Loc.T(UnlinkDevice.IsEnabled?"Unlink":"ChooseLinked");
    }
    private void RefreshKeyboards(object sender,EventArgs e)=>Guard(()=>ShowKeyboards(Selected,Devices.Text));
    private void KeyboardChanged(object sender,SelectionChangedEventArgs e) {
        if(!syncingDevice && KeyboardList.SelectedItem is KeyboardChoice keyboard)
            Devices.Text=keyboard.Id;
    }
    private void DeviceIdChanged(object sender,TextChangedEventArgs e) {
        if(syncingDevice)return;
        syncingDevice=true;
        try {
            KeyboardList.SelectedItem=KeyboardList.Items.Cast<KeyboardChoice>().FirstOrDefault(
                c=>StringComparer.OrdinalIgnoreCase.Equals(c.Id,Devices.Text.Trim()));
        } finally {syncingDevice=false;}
        UpdateDeviceActions();
    }

    private void Effective_Click(object s,RoutedEventArgs e)=>Guard(RefreshGrid);
    private void AddProfile_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        var n=NewProfileName.Text.Trim();
        if(n.Length==0 || new[]{set.Global}.Concat(set.Keyboards).Any(k=>
          StringComparer.OrdinalIgnoreCase.Equals(k.Name,n)||StringComparer.OrdinalIgnoreCase.Equals(Presentation.Profile(k),n)))
            throw new InvalidDataException(Loc.T("UniqueProfile"));
        var profile=new KeyboardProfile{Name=n}; set.Keyboards.Add(profile);
        BindAll(profile,Layer);
        NewProfileName.Clear();
    });
    private void Bind_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        var id=Devices.Text.Trim();
        if(Selected==set.Global || id.Length is <1 or >200 || id.Any(char.IsControl) ||
           set.Keyboards.Any(p=>p.Devices.Contains(id,StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException(Loc.T("CheckDevice"));
        if(set.Keyboards.Sum(k=>k.Devices.Count)>=63)throw new InvalidDataException(Loc.T("DeviceLimit"));
        Selected.Devices.Add(id); Mark(); RefreshGrid();
    });
    private void Unbind_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        if(Selected.Devices.RemoveAll(id=>StringComparer.OrdinalIgnoreCase.Equals(id,Devices.Text.Trim()))==0)
            throw new InvalidDataException(Loc.T("ChooseLinked"));
        Mark(); RefreshGrid();
    });
    private void EditLayer(bool rename) {
        string name=LayerName.Text.Trim(), old=Layer;
        if(rename && old=="Base") throw new InvalidDataException(Loc.T("BaseName"));
        if(name.Length==0 || set.Layers.Concat(set.Layers.Select(Presentation.Layer)).Contains(name,StringComparer.OrdinalIgnoreCase) || (!rename && set.Layers.Count>=16))
            throw new InvalidDataException(Loc.T("UniqueLayer"));
        if(rename) {
            set.Layers[set.Layers.IndexOf(old)]=name;
            foreach(var p in new[]{set.Global}.Concat(set.Keyboards)) foreach(var r in p.Rules) {
                if(r.Layer==old) r.Layer=name; if(r.TargetLayer==old) r.TargetLayer=name;
            }
        } else set.Layers.Add(name);
        BindAll(Selected,name);
        LayerName.Clear();
    }
    private void AddLayer_Click(object s,RoutedEventArgs e)=>Guard(()=>EditLayer(false));
    private void RenameLayer_Click(object s,RoutedEventArgs e)=>Guard(()=>EditLayer(true));
    private void Edit(RuleRow? row) {
        var original=string.IsNullOrEmpty(row?.Origin)?row?.Rule:null;
        var editor=new RuleWindow(Selected,Layer,set.Layers,original,row?.Rule){Owner=this};
        if(editor.ShowDialog()!=true)return;
        var rules=Selected.Rules;
        if(original!=null) {
            if(editor.Result==null)rules.Remove(original);
            else rules[rules.IndexOf(original)]=editor.Result;
        } else if(editor.Result!=null)rules.Add(editor.Result);
        if(editor.Result!=null && !RuleSearch.Matches(editor.Result,SearchBox.Text,exactKey))SearchBox.Clear();
        Mark(); RefreshGrid();
        if(editor.Result!=null && Rules.Items.Cast<RuleRow>().FirstOrDefault(r=>r.Rule==editor.Result) is RuleRow added) {
            Rules.SelectedItem=added;
            Rules.ScrollIntoView(added);
            if(added.Rule.Layer=="Base")Example.SelectedValue=added.Rule;
        }
    }
    private void AddRule_Click(object s,RoutedEventArgs e)=>Guard(()=>Edit(null));
    private void Edit_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        if(s is Button { DataContext: RuleRow row })Edit(row);
    });
    private void DoubleClick(object s,MouseButtonEventArgs e) {
        if(ItemsControl.ContainerFromElement(Rules,e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: RuleRow row })
            Guard(()=>Edit(row));
    }
    private void ListKey(object s,KeyEventArgs e) {
        if(e.Key==Key.Enter && Rules.SelectedItem is RuleRow row) {e.Handled=true; Guard(()=>Edit(row));}
    }
    internal ReviewWindow PrepareReview(ReviewAction action) {
        set.Compile();
        var baseline=Keymap.Parse(saved);
        baseline.Compile();
        return new ReviewWindow(new ChangeSet(baseline,set),action){Owner=this};
    }
    private void Review_Click(object sender,RoutedEventArgs e)=>Guard(()=>{
        if(ready)PrepareReview(ReviewAction.Inspect).ShowDialog();
    });
    internal bool ConfirmReview(bool trial)=>
        PrepareReview(trial?ReviewAction.Trial:ReviewAction.Save).ShowDialog()==true;

    private void Publish(bool trial) {
        if(!ready)return;
        if(ProfileStore.Active!=revision)throw new IOException(Loc.T("Conflict"));
        if(!ConfirmReview(trial))return;
        // The writer repeats the generation check under its mutex after confirmation.
        ProfileStore.Write(trial?"preview":"save",revision,set);
        if(!trial) {revision=ProfileStore.Active; saved=set.ToJson();Mark();}
        RefreshState();
        Status.Text=trial?Loc.T("TrialStarted"):Loc.T("Applied");
        remaining=trial?17:3;
        refresh.Start();
    }
    private void Save_Click(object s,RoutedEventArgs e)=>Guard(()=>Publish(false));
    private void Trial_Click(object s,RoutedEventArgs e)=>Guard(()=>Publish(true));
    private void Undo_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        if(!Discard() || MessageBox.Show(this,Loc.T("RestoreConfirm"),
            Loc.T("Recovery"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        ProfileStore.Write("rollback",revision,null); LoadSaved();
    });
    private void Reload_Click(object s,RoutedEventArgs e)=>Guard(()=>{if(Discard()) LoadSaved();});
    private void Probe_Click(object s,RoutedEventArgs e)=>new KeyProbe.KeyProbeWindow{Owner=this}.ShowDialog();
    private void Bypass_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        if(!SystemState.Write(SystemState.IsBypassed()?"enable":"bypass",null,out var error)) throw new IOException(error);
        RefreshState();
    });
    private void Import_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        var dlg=new OpenFileDialog{Filter="KbdRAlt JSON|*.json"};if(dlg.ShowDialog(this)!=true)return;
        var imported=ProfileStore.ReadFile(dlg.FileName);
        if(Discard()) BindDocument(imported);
    });
    private void Export_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        set.Compile();var dlg=new SaveFileDialog{Filter="KbdRAlt JSON|*.json",FileName="kbdralt-profile.json"};
        if(dlg.ShowDialog(this)!=true)return;
        var portable=Keymap.Parse(set.ToJson());foreach(var k in portable.Keyboards) k.Devices.Clear();
        File.WriteAllText(dlg.FileName,portable.ToJson());
        Status.Text=Loc.T("Exported");
    });
    private void ExampleChanged(object s,SelectionChangedEventArgs e) {
        Simulation.Clear();
        if(Example.SelectedValue is not Binding r)return;
        var dual=r.Mode==MappingMode.TapHold;
        SimHold.Visibility=ShowIf(dual);
        SimTap.Content=dual?Loc.T("Tap"):Loc.T("Press");
        TestHint.Text=dual?Loc.F("HoldTime",r.ThresholdMs):
            r.Mode==MappingMode.Layer?Loc.T("LayerTest"):Loc.T("DownUp");
        Sequence.Text=Events(r,false);
    }
    private string Events(Binding r,bool hold) {
        string inner=hold?$" {r.ThresholdMs}":"";
        if(r.Mode==MappingMode.Layer) {
            var next=Selected.Rules.Concat(set.Global.Rules)
                .FirstOrDefault(k=>k.Layer==r.TargetLayer && Keymap.Code(k.Key)!=Keymap.Code(r.Key));
            if(next!=null) inner=$" +{next.Key} -{next.Key}";
            else TestHint.Text=Loc.T("LayerEmpty");
        }
        return $"+{r.Key}{inner} -{r.Key}";
    }
    private void Quick(bool hold) {
        if(Example.SelectedValue is not Binding r)return;
        Sequence.Text=Events(r,hold);
        Simulate_Click(this,new RoutedEventArgs());
    }
    private void SimTap_Click(object s,RoutedEventArgs e)=>Quick(false);
    private void SimHold_Click(object s,RoutedEventArgs e)=>Quick(true);
    private void Simulate_Click(object s,RoutedEventArgs e)=>Guard(()=>{
        Simulation.Clear(); set.Compile();
        Simulation.Text=Simulator.Run(set,Selected,Sequence.Text,
            key=>Presentation.Name(key)+" ("+Keymap.DisplayCode(key)+")",mode=>Presentation.Modes[mode],Presentation.Layer);
        Simulation.BringIntoView();
    });
    protected override void OnClosing(CancelEventArgs e) {
        if(IsLoaded && !Discard())e.Cancel=true;
        base.OnClosing(e);
    }
}
