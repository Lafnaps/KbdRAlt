// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KbdRAlt.Config;
using KbdRAlt.Config.Profiles;

internal static class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);

    static int count;
    static string? directory;

    static void Check(bool condition,string description) {
        if(!condition)throw new Exception(description);
        Console.WriteLine("PASS "+description);count++;
    }
    static double Luminance(Color color) {
        static double Linear(byte v) {double f=v/255d;return f<=0.04045?f/12.92:Math.Pow((f+0.055)/1.055,2.4);}
        return 0.2126*Linear(color.R)+0.7152*Linear(color.G)+0.0722*Linear(color.B);
    }
    static void Contrast(string text,string background) {
        var fg=((SolidColorBrush)Application.Current.FindResource(text)).Color;
        var bg=Application.Current.FindResource(background);
        Color[] colors=bg is GradientBrush g ? g.GradientStops.Select(x=>x.Color).ToArray() : [((SolidColorBrush)bg).Color];
        var a=Luminance(fg);
        double ratio=colors.Select(Luminance).Min(b=>(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05));
        Check(ratio>=4.5,$"contrast {text} / {background} = {ratio:F2}");
    }
    static void Reject(Action operation,string description) {
        try { operation(); } catch(InvalidDataException) { Check(true,description);return; }
        throw new Exception(description);
    }
    static void Layout(Window w) {
        w.UpdateLayout();
        w.Dispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
        w.UpdateLayout();
    }
    static void Open(Window w) {
        w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.ShowInTaskbar=false; w.ShowActivated=false;
        w.Left=-20000;w.Top=-20000;
        w.Show(); Layout(w);
    }
    static IEnumerable<T> Find<T>(DependencyObject obj) where T:DependencyObject {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++) {
            var c=VisualTreeHelper.GetChild(obj,i);
            if(c is T child)yield return child;
            foreach(var next in Find<T>(c))yield return next;
        }
    }
    static void Snapshot(Window w,string file) {
        Layout(w);
        var root=(FrameworkElement)w.Content;
        Check(root.ActualWidth>300 && root.ActualHeight>200,file+" laid out");
        var bad=Find<Button>(root).Where(b=>b.IsVisible && (b.ActualHeight<36 || b.ActualWidth<36 ||
            (b.Content is string && Find<TextBlock>(b).Any(t=>t.DesiredSize.Width>b.ActualWidth-2)))).ToArray();
        Check(bad.Length==0,file+" buttons visible and aligned "+string.Join(",",bad.Select(b=>b.Content)));
        if(directory==null)return;
        var image=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
        if(w.FlowDirection==FlowDirection.RightToLeft) {
            // Rendering Content alone loses the inherited transform of WPF's content presenter.
            var bounds=new Rect(0,0,root.ActualWidth,root.ActualHeight);
            var view=new DrawingVisual();
            using(var dc=view.RenderOpen()) {
                dc.PushTransform(new ScaleTransform(-1,1,root.ActualWidth/2,0));
                dc.DrawRectangle(new VisualBrush(root),null,bounds);
                dc.Pop();
            }
            image.Render(view);
        } else image.Render(root);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using var output=File.Create(Path.Combine(directory,file+".png"));png.Save(output);
    }
    static void CheckReviewAndSearch(ProfileWindow window) {
        var baseline=ProfileStore.ReadFile(Path.Combine(AppContext.BaseDirectory,"caps-navigation.json"));
        baseline.Global.Name="All keyboards";
        var before=baseline.ToJson();
        var draft=Keymap.Parse(before);
        draft.Global.Rules.Reverse();
        draft.Global.Rules.Single(b=>b.Key=="E0:38").Output="38,2a";
        draft.Global.Rules.Single(b=>b.Key=="57").ThresholdMs=300;
        Check(new ChangeSet(baseline,draft).Items.Count==0,"ignore rule order, inactive fields and scan formatting");
        draft.Global.Rules.Single(b=>b.Key=="E0:38").Output="2A+38";
        Check(new ChangeSet(baseline,draft).Count(ChangeKind.Modified)==1,"chord order changes the action");
        draft=Keymap.Parse(before);
        var dual=draft.Global.Rules.Single(b=>b.Key=="3A");
        dual.ThresholdMs=700;
        Check(new ChangeSet(baseline,draft).Items.Single().After!.Contains("700"),"threshold only change");
        dual.LongOutput="01";
        draft.Global.Rules.RemoveAll(r=>r.Key=="26");
        draft.Global.Rules.Add(new Binding {Key="3B",Mode=MappingMode.Chord,Output="1D + 2A + 1F"});
        var delta=new ChangeSet(baseline,draft);
        Check(delta.Items.Count==3 && Enum.GetValues<ChangeKind>().All(k=>delta.Count(k)==1),"all layers included, one add, edit and removal");
        Check(delta.Items.Single(c=>c.Kind==ChangeKind.Modified).After!.Contains("Esc"),"hold destination in diff");
        var chord=draft.Global.Rules.Last();
        Check(RuleSearch.Matches(chord,"F1") && !RuleSearch.Matches(draft.Global.Rules[2],"F1"),"F1 separate from F11");
        Check(RuleSearch.Matches(chord,"Ctrl+Shift+S") && RuleSearch.Matches(chord,"1d+2a+1f"),"find output shortcut by words and codes");
        Check(!RuleSearch.Matches(chord,"F1 Ctrl") && !RuleSearch.Matches(dual,"29 01"),"don't mix input and output or tap and hold");
        Check(RuleSearch.Matches(dual,"Esc") && RuleSearch.Matches(dual,"",0x29) &&
            RuleSearch.Matches(dual,"",0x3a) && RuleSearch.Matches(dual,"",1),"exact key in both actions or input");
        Check(!RuleSearch.Matches(chord,"A") && !RuleSearch.Matches(chord,"",0x11d),"no partial letter or modifier side confusion");
        Check(RuleSearch.Matches(draft.Global.Rules[2],Presentation.Layer("Navigation")),"layer name searchable");
        Check(RuleSearch.Matches(draft.Global.Rules[0],"ralt") && RuleSearch.Matches(draft.Global.Rules[0],"E0:38"),"modifier alias and extended code");
        var left=Keymap.Parse(before);
        left.Keyboards.Add(new KeyboardProfile{Name="Office",Devices=[@"HID\DEMO\2"]});
        left.Keyboards.Add(new KeyboardProfile{Name="Travel"});
        var right=Keymap.Parse(left.ToJson());
        right.Keyboards[0].Devices.Clear();
        right.Keyboards[1].Devices.Add(@"hid\demo\2");
        var move=new ChangeSet(left,right);
        Check(move.Items.Single() is {Before:"Office",After:"Travel"} && move.Unlinked.Single()=="Office","device move and unbound warning");
        right.Name="Test";right.Layers.Add("Media");
        right.Keyboards.Add(new KeyboardProfile{Name="Home",Rules=[new Binding {Key="3A"}]});
        var extra=new ChangeSet(left,right);
        Check(extra.Items.Count==5 && extra.Count(ChangeKind.Added)==3,"include set, layers, profile, link and override");
        Check(new ChangeSet(right,left).Count(ChangeKind.Removed)==3,"include removal of layer, profile and local rule");
        var labels=KeyboardNames.List([@"HID\DEMO\2",@"HID\DEMO\1",@"hid\Demo\2"],_=>"ROG OMNI RECEIVER · USB");
        Check(labels.Length==2 && labels[0].Title.EndsWith("#2") && labels[1].Title.EndsWith("#1"),"stable duplicate labels, case insensitive ID");
        Check(KeyboardNames.Describe(@"HID\DEMO\2")==Loc.T("UnknownKeyboard"),"unknown device fallback");
        Check(baseline.ToJson()==before,"comparison does not change saved document");
        window.Navigation.SelectedIndex=0;
        window.BindDocument(draft);
        window.SelectTheme(ThemeMode.Dark);
        string draftBefore=draft.ToJson();
        foreach(var code in new[]{"en","ar","zh-Hans","ru"}) {
            window.SwitchTo(code);
            window.SearchBox.Text="CapsLock";Layout(window);
            Check(window.Rules.Items.Count==1 && ((RuleRow)window.Rules.Items[0]).Rule==dual,code+" typed search");
            Click(window.FindKey);window.SearchStroke(0x1d,false,false);
            window.SearchStroke(0x1d,false,true);window.SearchStroke(0x1d,true,false);
            Check(window.Rules.Items.Count==1 && ((RuleRow)window.Rules.Items[0]).Rule==chord &&
                window.SearchBox.Text.Contains("1D"),code+" key press filters on release");
            var query=window.SearchBox.Text;
            Click(window.FindKey);Click(window.FindKey);
            window.SearchStroke(1,false,false);window.SearchStroke(1,true,false);
            Check(window.SearchBox.Text==query,code+" cancel press search");
            Click(window.FindKey);window.SearchStroke(1,false,false);window.SearchStroke(1,true,false);
            Check(window.Rules.Items.Count==1 && ((RuleRow)window.Rules.Items[0]).Rule==dual,code+" find Esc in hold output");
            Layout(window);Snapshot(window,code+"-filtered");
            window.SearchBox.Text="unmatched-zzz";Layout(window);
            Check(window.Empty.IsVisible && window.EmptyTitle.Text==Loc.T("NoBindingsFound"),code+" empty search");
            var inspect=window.PrepareReview(ReviewAction.Inspect);
            Open(inspect);
            Check(inspect.Details.Items.Count>=3 && !inspect.Confirm.IsVisible,code+" read-only comparison ignores filter");
            inspect.Close();
            var review=new ReviewWindow(new ChangeSet(baseline,draft),ReviewAction.Save);
            Open(review);
            Check(review.Details.Items.Count==3 && review.Confirm.Content.ToString()==Loc.T("Apply") &&
                  !review.Warning.IsVisible,code+" save preview and localized action");
            Snapshot(review,code+"-changes");review.Close();
            var trial=new ReviewWindow(extra,ReviewAction.Trial){Width=570,Height=410};
            Open(trial);
            Check(trial.Confirm.Content.ToString()==Loc.T("Trial") && trial.Warning.IsVisible,code+" trial warning");
            Snapshot(trial,code+"-trial");trial.Close();
            Click(window.ClearSearch);Layout(window);
            Check(window.Rules.Items.Count==4 && !window.Empty.IsVisible && draft.ToJson()==draftBefore,code+" filtering does not edit");
        }
        window.SearchBox.Text="Ctrl+Shift+S";Snapshot(window,"ru-search");
        window.Layers.SelectedIndex=1; window.Effective.IsChecked=true;
        window.Effective.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Check(window.Rules.Items.Count==1 && ((RuleRow)window.Rules.Items[0]).Origin.Length>0,"find inherited binding");
        window.SearchBox.Text="";window.Effective.IsChecked=false;
        window.BindDocument(right);window.Navigation.SelectedIndex=1;
        Check(window.Devices.IsReadOnly && !window.LinkActions.IsVisible && !window.LinkDevice.IsEnabled,
            "global device list is read-only");
        Check(right.Keyboards.All(p=>p.Devices.Count==0),"import drops external device IDs");
        right.Keyboards[1].Devices.Add(@"hid\demo\2");
        window.Profiles.SelectedIndex=1; Layout(window);
        window.KeyboardList.ItemsSource=labels;
        window.KeyboardList.SelectedIndex=1;
        Check(window.Devices.Text==labels[1].Id && window.KeyboardList.Text==labels[1].Title,"picker displays title and keeps exact original ID");
        Check(window.LinkDevice.IsEnabled && !window.UnlinkDevice.IsEnabled,"enable only link for a free keyboard");
        Snapshot(window,"ru-keyboards");
        window.KeyboardList.SelectedIndex=0;
        Check(!window.LinkDevice.IsEnabled && !window.UnlinkDevice.IsEnabled,"block keyboard already linked elsewhere");
        window.Devices.Text=@"HID\MANUAL";
        Check(window.KeyboardList.SelectedIndex==-1 && window.Devices.Text==@"HID\MANUAL","manual ID clears stale name");
        window.SwitchTo("en");Check(window.Devices.Text==@"HID\MANUAL","manual device draft survives language change");
        window.Navigation.SelectedIndex=0;
        window.SelectTheme(ThemeMode.Light);
        window.SwitchTo("ru");
        var light=new ReviewWindow(delta,ReviewAction.Save);Open(light);Snapshot(light,"ru-light-changes");light.Close();
        string activeBefore=ProfileStore.Read(out var rev).ToJson();
        foreach(bool trial in new[]{true,false}) {
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var modal=Application.Current.Windows.OfType<ReviewWindow>().Single(w=>w.IsVisible);
                Check(modal.Warning.IsVisible && modal.Confirm.Content.ToString()==Loc.T(trial?"Trial":"Apply"),
                    "confirmation before "+(trial?"temporary":"permanent")+" update");
                modal.Close();
            }));
            Check(!window.ConfirmReview(trial),"cancel blocks write");
            Check(ProfileStore.Read(out var end).ToJson()==activeBefore && rev==end,"cancel keeps saved settings");
        }
    }

    static void CheckMenus(ProfileWindow w,string file) {
        var language=Language.Open(w.SwitchLanguage,w.SwitchTo);
        CheckPopup(w,language,Loc.Languages[Loc.Code],file+"-language",4);
        var themes=w.OpenThemes();
        CheckPopup(w,themes,w.ThemeLabel.Text,file+"-themes",3);
    }
    static void CheckPopup(ProfileWindow owner,ContextMenu menu,string label,string file,int count) {
        try {
            Layout(owner);
            var items=menu.Items.OfType<MenuItem>().ToArray();
            Check(menu.IsOpen && menu.IsVisible && menu.FlowDirection==owner.FlowDirection &&
                  menu.Background==owner.FindResource("MenuFill") && menu.ActualWidth>=170 &&
                  menu.ActualHeight>=count*38 && items.Length==count,file+" themed visible popup");
            var marked=items.Single(i=>i.IsChecked);
            Check(marked.Header.ToString()==label && items.All(i=>i.ActualHeight>=36 &&
                  ((UIElement)i.Template.FindName("Check",i)).IsVisible==i.IsChecked),file+" one visible selection mark");
            Check(items.All(i=>Find<TextBlock>(i).Any(t=>t.Text==i.Header.ToString() &&
                t.ActualWidth>0 && t.ActualHeight>=14)),file+" menu item captions");
            if(directory==null)return;
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),(int)Math.Ceiling(menu.ActualHeight),
                96,96,PixelFormats.Pbgra32);
            bitmap.Render(menu);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using var output=File.Create(Path.Combine(directory,file+".png"));png.Save(output);
        } finally { menu.IsOpen=false;Layout(owner); }
    }
    static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static Button ButtonNamed(Window w,string text)=>Find<Button>(w).First(b=>b.IsVisible && b.Content as string==text);
    [STAThread]
    static void Main(string[] args) {
        using var watchdog=new System.Threading.Timer(_=> {Console.Error.WriteLine("Window timeout");Environment.Exit(2);},null,40000,Timeout.Infinite);
        if(args.Length>0){directory=args[0];Directory.CreateDirectory(directory);}
        // A plain host avoids the production startup and command-line handlers.
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var themeFile=Path.Combine(Path.GetTempPath(),"kbdralt-ui-"+Guid.NewGuid().ToString("N")+".txt");
        var localeFile=themeFile+".lang";
        Language.Initialize(localeFile);
        Check(Loc.Code=="en" && !File.Exists(localeFile) && Presentation.Names("E0:38")=="Right Alt","English default without writes");
        Check(Language.Change("ru"),"persist Russian");
        Appearance.Initialize(themeFile);
        Check(Appearance.Mode==ThemeMode.System && Appearance.Dark==Appearance.WindowsDark() &&
              !File.Exists(themeFile),"default follows Windows apps without writing a preference");
        Appearance.RefreshSystem(false);
        Check(!Appearance.Dark && !File.Exists(themeFile),"Windows light notification");
        Appearance.RefreshSystem(true);
        Check(Appearance.Dark && !File.Exists(themeFile),"Windows dark notification");
        Check(Appearance.Select(ThemeMode.Dark),"save explicit dark");
        Appearance.RefreshSystem(false);
        Check(Appearance.Dark && Appearance.ReadMode(themeFile)==ThemeMode.Dark,"explicit dark ignores Windows light");
        var palette=app.Resources.MergedDictionaries.Last().Keys.Cast<string>().Order().ToArray();
        Contrast("Ink","EditorFill");Contrast("Secondary","Selected");Contrast("ModeText","Selected");
        Contrast("OnAction","ActionFill");Contrast("DisabledText","DisabledFill");
        Contrast("Alert","KeyTop");Contrast("SoftText","SoftFill");
        var preset=ProfileStore.ReadFile(Path.Combine(AppContext.BaseDirectory,"caps-navigation.json"));
        preset.Global.Name="Общие правила"; // A user-defined name must survive language changes.
        var before=preset.Compile();
        Check(Presentation.Names("e0:38")=="Правый Alt" && Presentation.Names("38 + 2a")=="Левый Alt + Левый Shift","Alt and chord order");
        Check(Presentation.Names("1D,E0:1D")=="Левый Ctrl + Правый Ctrl","left / right ctrl");
        Check(Presentation.Names("29 24 E0:4B 4B")=="Ё / ` + J / О + ← Влево + Num 4","Russian key positions and numeric keypad");
        Check(Presentation.Names("E0:FE").Contains("E0:FE"),"unknown code fallback");
        Check(ScanCodes.All.All(k=>Presentation.Codes(k.Code)==k.Code),$"round trip {ScanCodes.All.Count()} keys");
        var picker=new KeyPicker();Open(picker);
        foreach(var term in new[]{"RAlt","правый alt","E0:38","ё","capslock","right ctrl","F12"}) {
            picker.Query.Text=term;Check(picker.Options.Items.Count>0 && picker.Choose.IsEnabled,"search "+term);
        }
        picker.Query.Text="not-a-key";Check(!picker.Choose.IsEnabled,"empty search");
        picker.Query.Text="alt";Snapshot(picker,"04-keys");picker.Close();

        var tap=preset.Global.Rules[1];
        var edit=new RuleWindow(preset.Global,"Base",preset.Layers,tap);Open(edit);
        Check(edit.Done.Content.ToString()=="Готово","edit keeps Done");
        Check(edit.Hold.IsVisible && edit.Delay.IsVisible && !edit.Target.IsVisible,"TapHold fields");
        Check(edit.Input.Resolved.Text=="Caps Lock" && edit.Output.Resolved.Text.Contains("Ё") && edit.Hold.Resolved.Text=="Caps Lock","editor labels");
        Check(Find<TextBlock>(edit.Mode).Any(t=>t.Text=="Короткое и долгое нажатие"),"selected mode uses caption");
        Snapshot(edit,"02-tap-hold");
        edit.Delay.Text="149"; Reject(()=>edit.Build(),"lower threshold rejected");
        edit.Delay.Text="1500"; Check(edit.Build().ThresholdMs==1500,"upper threshold accepted");
        edit.Delay.Text="1501";Reject(()=>edit.Build(),"upper threshold rejected");
        edit.Delay.Text="450";edit.Input.Value="E0:38";Reject(()=>edit.Build(),"duplicate source");
        edit.Input.Value="3a";
        edit.Mode.SelectedValue=MappingMode.Standard;
        Check(!edit.Output.IsVisible && !edit.Hold.IsVisible && edit.Build().Output=="" && edit.Build().LongOutput=="","Standard ignores stale fields");
        edit.Mode.SelectedValue=MappingMode.Layer;
        Check(edit.Target.IsVisible && edit.Build().TargetLayer=="Navigation" && edit.Build().LongOutput=="","Layer ignores hidden fields");
        edit.Mode.SelectedValue=MappingMode.Remap;
        edit.Output.InsertFromList("E0:4B");
        Check(edit.Build().Output=="E0:4B" && !edit.Delay.IsVisible && !edit.Switch.IsVisible,"replace one key");
        edit.Output.Value="1D+2E";Reject(()=>edit.Build(),"multiple keys rejected for remap");
        edit.Mode.SelectedValue=MappingMode.Chord;
        edit.Output.Value="";edit.Output.InsertFromList("1D");edit.Output.InsertFromList("2A");edit.Output.InsertFromList("1F");
        Check(edit.Build().Output=="1D + 2A + 1F","build chord in order");
        Click(edit.Output.Remove);Check(edit.Build().Output=="1D + 2A","remove last key");
        edit.Output.Value="01+02+03+04+05+06+07+08";edit.Output.InsertFromList("09");
        Check(Keymap.Action(edit.Build().Output).Length==8,"eight-key limit in picker");
        edit.Output.Value+=" + 09";Reject(()=>edit.Build(),"ninth manual key rejected");
        edit.Output.Value="00";Reject(()=>edit.Build(),"invalid scan code");
        edit.Close();
        Check(before.SequenceEqual(preset.Compile()),"draft cancellation preserves original bytes");
        foreach(var rule in preset.Global.Rules) {
            var dialog=new RuleWindow(preset.Global,rule.Layer,preset.Layers,rule);
            var result=dialog.Build();
            var copy=Keymap.Parse(preset.ToJson());
            copy.Global.Rules[preset.Global.Rules.IndexOf(rule)]=result;
            Check(copy.Compile().SequenceEqual(before),"edit binary round trip "+rule.Key);
        }

        // Do not call write, preview, pause, rollback, record or hardware probe.
        var window=new ProfileWindow(); Open(window);
        Snapshot(window,"default");
        window.BindDocument(preset);
        Check(window.Rules.Items.Count==3,"base rules");
        Layout(window);
        Check(Find<TextBlock>(window.Profiles).Any(t=>t.Text=="Общие правила") &&
              Find<TextBlock>(window.Layers).Any(t=>t.Text=="Основной"),"profile and layer captions");
        Snapshot(window,"01-rules");
        var ids=Loc.ReadPack("en");
        // Use the built-in profile name while checking localization. User-defined names stay verbatim.
        string customName=preset.Global.Name;
        preset.Global.Name="All keyboards";
        var sampleBefore=preset.ToJson();
        window.Rules.SelectedIndex=1;
        window.NewProfileName.Text="My draft";
        window.LayerName.Text="Work";
        window.Sequence.Text="+1E -1E";
        foreach(var code in new[]{"en","ar","zh-Hans","ru"}) {
            var pack=Loc.ReadPack(code);
            Check(ids.Keys.Order().SequenceEqual(pack.Keys.Order()) && pack.Values.All(t=>!string.IsNullOrWhiteSpace(t)),
                  code+" complete language pack "+pack.Count);
            foreach(var (id,value) in pack)
                if(System.Text.CompositeFormat.Parse(value).MinimumArgumentCount!=System.Text.CompositeFormat.Parse(ids[id]).MinimumArgumentCount)
                    throw new Exception(id+" invalid placeholders");
            var languagePicker=Language.Open(window.SwitchLanguage,window.SwitchTo);
            Layout(window);
            languagePicker.Items.OfType<MenuItem>().Single(i=>i.Header.ToString()==Loc.Languages[code])
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            languagePicker.IsOpen=false; Layout(window);
            Check(Loc.Code==code,code+" language chosen through menu");
            Check(Find<TextBlock>(window.Profiles).Any(b=>b.Text==pack["Global"]),code+" localized global caption");
            Check(window.Title==pack["Title"] && window.PageHeading.Text==pack["Bindings"] &&
                  window.LanguageLabel.Text==Loc.Languages[code] && (window.FlowDirection==FlowDirection.RightToLeft)==(code=="ar"),
                  code+" window, header and direction");
            Check(File.ReadAllText(localeFile)==code && Loc.Code==code,code+" saved language");
            Check(window.Rules.SelectedIndex==1 && preset.ToJson()==sampleBefore && window.NewProfileName.Text=="My draft" &&
                  window.LayerName.Text=="Work" && window.Sequence.Text=="+1E -1E" && before.SequenceEqual(preset.Compile()),
                  code+" draft, selection, text and driver data preserved");
            Check(Presentation.Names("E0:38")==pack["RightAlt"] && Presentation.Names("1D + 1E").Contains(pack["LeftCtrl"]) &&
                  ScanCodes.All.All(k=>Presentation.Codes(k.Code)==k.Code),code+" localized key names, stable codes");
            Check(window.ThemeLabel.Text==pack["Dark"] && window.Moon.IsVisible &&
                  !window.Monitor.IsVisible && !window.Sun.IsVisible,code+" current dark theme and glyph");
            if(!window.ApplyButton.IsEnabled) Check(window.ApplyButton.ToolTip.ToString()==pack["DriverRequired"] &&
                window.Trial.ToolTip.ToString()==pack["DriverRequired"],code+" disabled buttons explain missing driver");
            Snapshot(window,code+"-bindings");
            CheckMenus(window,code+"-dark");
            window.Width=780;window.Height=480;
            for(int i=0;i<4;i++) {
                window.Navigation.SelectedIndex=i;
                Snapshot(window,code+"-compact-"+i);
                Check(window.SwitchLanguage.IsVisible && !window.LanguageLabel.IsVisible &&
                      window.Navigation.ActualHeight>=4*48,code+" compact sidebar "+i);
            }
            window.Navigation.SelectedIndex=0;
            window.Width=1100;window.Height=704;Layout(window);
            var classic=new MainWindow();
            Open(classic);
            Check(classic.Title==pack["Classic"] && SystemState.Global=="Rules" &&
                  classic.Locale.Content.ToString()==Loc.Languages[code],code+" classic UI and registry value");
            var classicMenu=Language.Open(classic.Locale,_=>{},below:true);
            Layout(classic);
            Check(classicMenu.Background==classic.FindResource("MenuFill") && classicMenu.IsVisible &&
                classicMenu.Items.OfType<MenuItem>().Single(i=>i.IsChecked).Header.ToString()==Loc.Languages[code],
                code+" shared classic language menu");
            classicMenu.IsOpen=false;
            classic.Close();
            var diagnostic=new KbdRAlt.Config.KeyProbe.KeyProbeWindow();Open(diagnostic);
            Check(diagnostic.Title==pack["ProbeTitle"] && diagnostic.Prompt.Text==pack["ProbeStart"],code+" localized hardware test");
            diagnostic.Close();
            var m4=new KbdRAlt.Config.KeyProbe.M4ReleaseWindow();Open(m4);
            Check(m4.Title==pack["M4Title"],code+" localized M4 test");
            m4.Close();
            var fresh=new RuleWindow(preset.Global,"Base",preset.Layers,null);
            Open(fresh);
            var input=fresh.Input;
            Check(input.Listening && !input.Codes.IsVisible && input.Resolved.Text==pack["PressNow"],code+" new binding waits for a key");
            Check(fresh.Done.Content.ToString()==pack["AddBinding"] && (code!="en" || (string)fresh.Done.Content=="Add"),
                code+" Add creates a draft binding");
            Snapshot(fresh,code+"-new");
            Click(fresh.Done);
            Check(fresh.Problem.IsVisible && fresh.Problem.Text==pack["NeedSource"],code+" missing input feedback");
            fresh.Input.InsertFromList("1E");
            Check(!fresh.Problem.IsVisible,code+" changing a key via list clears stale feedback");
            fresh.Input.Value="";
            Check(!fresh.Output.Codes.IsVisible && fresh.Output.Resolved.Text==pack["StartPress"],code+" press first, list secondary");
            input.OnKey(0x11d,false,false);
            input.OnKey(0x11d,false,true);
            input.OnKey(0x11d,true,false);
            Check(!input.Listening && input.Value=="E0:1D" && input.Resolved.Text==pack["RightCtrl"] &&
                  input.Scan.Text=="E0:1D" && input.Scan.FlowDirection==FlowDirection.LeftToRight,code+" physical E0 and repeat suppression");
            input.BeginRecording();input.OnKey(1,false,false);input.OnKey(1,false,true);
            Check(input.Listening && input.Value=="E0:1D" && input.Resolved.Text=="Esc" && input.Scan.Text=="01",
                code+" Esc is previewed once without committing on key down");
            input.OnKey(1,true,false);
            Check(!input.Listening && input.Value=="01" && fresh.IsVisible,code+" Esc is a valid source");
            fresh.Output.BeginRecording();fresh.Output.OnKey(1,false,false);fresh.Output.OnKey(1,true,false);
            Check(fresh.Output.Value=="01" && fresh.Output.Resolved.Text=="Esc",code+" Esc is a valid destination");
            fresh.Output.Value="";
            input.Value="E0:1D";
            input.BeginRecording();input.OnKey(1,false,false);
            Check(input.StopRecording.IsVisible && !input.Remove.IsVisible && input.StopRecording.ToolTip.ToString()==pack["StopCapture"],
                code+" explicit cancel available during capture");
            Click(input.StopRecording);input.OnKey(1,true,false);
            Check(!input.Listening && input.Value=="E0:1D" && input.Remove.IsVisible,code+" cancel restores previous key");
            input.BeginRecording();input.OnKey(0x1e,false,false);input.CancelRecording();
            Check(input.Value=="E0:1D",code+" losing focus discards incomplete input");
            input.BeginRecording();input.OnKey(0x38,false,false);input.OnKey(0x2a,false,false);
            Check(input.Value=="E0:1D" && !input.Listening && input.Hint.Text.Contains(pack["OneOnly"]),
                code+" shortcut cannot silently become a single modifier");
            input.BeginRecording();input.OnKey(0x11d,false,false);input.OnKey(0x11d,true,false);
            Check(input.Value=="E0:1D" && !input.Hint.IsVisible,code+" retry clears the previous warning");
            fresh.Mode.SelectedValue=MappingMode.Chord;
            var dest=fresh.Output;
            dest.BeginRecording();
            dest.OnKey(0x1d,false,false);dest.OnKey(0x2a,false,false);dest.OnKey(0x1f,false,false);
            dest.OnKey(0x1f,false,true);dest.OnKey(0x1f,true,false);dest.OnKey(0x2a,true,false);
            Check(dest.Listening && dest.Value=="",code+" wait for all keys up");
            dest.OnKey(0x1d,true,false);
            Check(!dest.Listening && fresh.Build().Output=="1D + 2A + 1F" && dest.Resolved.Text.Contains(pack["LeftShift"]),
                code+" shortcut in press order");
            Snapshot(fresh,code+"-shortcut");
            dest.BeginRecording();dest.OnKey(0x2a,false,false);
            Check(dest.Scan.Text=="2A" && dest.Value=="1D + 2A + 1F",code+" preview contains only new keys");
            dest.OnKey(1,false,false);dest.OnKey(1,true,false);dest.OnKey(0x2a,true,false);
            Check(!dest.Listening && fresh.Build().Output=="2A + 01",code+" shortcut replaces previous chord with Shift + Esc");
            dest.BeginRecording();dest.OnKey(0x1e,false,false);dest.OnKey(0x1e,true,false);
            Check(dest.Value=="1E",code+" a single key replaces the entire previous chord");
            Check(dest.Pick.Content.ToString()=="+ "+pack["List"] && input.Pick.Content.ToString()==pack["List"],
                code+" only shortcut picker shows plus");
            dest.InsertFromList("01");
            Check(dest.Value=="1E + 01",code+" picker explicitly appends Esc");
            dest.BeginRecording();dest.OnKey(0x38,false,false);Click(dest.StopRecording);dest.OnKey(0x38,true,false);
            Check(dest.Value=="1E + 01" && !dest.Listening,code+" cancel restores entire chord");
            dest.Value="01+02+03+04+05+06+07+08";
            dest.BeginRecording();dest.OnKey(1,false,false);dest.OnKey(1,true,false);
            Check(dest.Value=="01",code+" replace a full chord without appending");
            dest.BeginRecording();
            for(int sc=1;sc<=9;sc++)dest.OnKey(sc,false,false);
            Check(!dest.Listening && dest.Value=="01" && dest.Hint.Text==pack["EightMax"],
                code+" ninth recorded key preserves old value");
            fresh.Mode.SelectedValue=MappingMode.TapHold;
            fresh.Hold.Value="2A + 20";
            fresh.Hold.BeginRecording();fresh.Hold.OnKey(1,false,false);fresh.Hold.OnKey(1,true,false);
            dest.BeginRecording();dest.OnKey(0x1e,false,false);dest.OnKey(0x1e,true,false);
            Check(fresh.Build().Output=="1E" && fresh.Build().LongOutput=="01",code+" independent tap and hold replacements");
            fresh.Mode.SelectedValue=MappingMode.Chord;
            Click(dest.EditCode);dest.Codes.Text="38 + 2A";Layout(fresh);
            Check(dest.Codes.IsVisible && dest.Resolved.Text==Presentation.Names("38 + 2A") && fresh.Build().Output=="38 + 2A",
                code+" advanced input updates names");
            Click(dest.EditCode);Check(!dest.Codes.IsVisible,code+" manual entry hidden again");
            fresh.Close();
            var choose=new KeyPicker();Open(choose);choose.Query.Text=pack["RightAlt"];
            Check(choose.Options.Items.Count>0 && choose.Choose.IsEnabled,code+" localized lookup");
            choose.Close();
        }
        preset.Global.Name=customName;
        window.BindDocument(preset);
        window.NewProfileName.Clear();window.LayerName.Clear();
        Language.Initialize(localeFile);
        Check(Loc.Code=="ru","load language on next startup");

        window.Profiles.IsDropDownOpen=true; Layout(window);
        var first=(ComboBoxItem)window.Profiles.ItemContainerGenerator.ContainerFromIndex(0);
        Check(first!=null && Find<TextBlock>(first).Any(b=>b.Text=="Общие правила"),"profile popup uses caption");
        Check(first!.Foreground is SolidColorBrush fg && fg.Color==Color.FromRgb(0xe3,0xea,0xf4),"dark popup caption");
        window.Profiles.IsDropDownOpen=false;
        Check(window.SwitchTheme.IsVisible && window.ThemeLabel.Text=="Тёмная тема","theme button identifies current theme");
        Check(window.PageHeading.Foreground is SolidColorBrush ink && ink.Color==Color.FromRgb(0xe3,0xea,0xf4) &&
              window.Subtitle.Foreground is SolidColorBrush muted && muted.Color==Color.FromRgb(0xa6,0xb7,0xca),"Cohavero text palette");
        string draft=preset.ToJson();
        var rowBefore=window.Rules.Items[1];
        window.Rules.SelectedItem=rowBefore;
        var choices=window.OpenThemes();
        Layout(window);
        var lightItem=choices.Items.OfType<MenuItem>().Single(i=>i.Header.ToString()=="Светлая тема");
        lightItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        choices.IsOpen=false;Layout(window);
        Appearance.RefreshSystem(true);
        Check(!Appearance.Dark && Appearance.ReadMode(themeFile)==ThemeMode.Light && window.Sun.IsVisible,
            "light theme from menu persists and ignores Windows dark");
        var lightPalette=app.Resources.MergedDictionaries.Last().Keys.Cast<string>().Order().ToArray();
        Check(palette.SequenceEqual(lightPalette),"theme resource parity");
        Appearance.Initialize(themeFile);
        Check(!Appearance.Dark && window.ThemeLabel.Text=="Светлая тема","reload stored light theme");
        Contrast("Ink","EditorFill");Contrast("Secondary","Selected");Contrast("ModeText","Selected");
        Contrast("OnAction","ActionFill");Contrast("DisabledText","DisabledFill");
        Check(window.PageHeading.Foreground is SolidColorBrush inkLight && inkLight.Color==Color.FromRgb(0x18,0x22,0x3b),"instant light text");
        Check(window.Rules.SelectedItem==rowBefore,"same row after theme");Check(draft==preset.ToJson(),"same JSON after theme");Check(window.SavedState.Text.Contains("черновике"),"dirty draft after theme "+window.SavedState.Text);
        Snapshot(window,"05-light");
        var day=new RuleWindow(preset.Global,"Base",preset.Layers,tap);Open(day);
        Check(day.Input.Resolved.Foreground is SolidColorBrush accent && accent.Color==Color.FromRgb(0x4d,0x45,0xce),"new light dialog");
        Snapshot(day,"light-edit");day.Close();
        CheckMenus(window,"ru-light");
        Contrast("Ink","MenuFill");Contrast("SelectedText","Selected");Contrast("Ink","Highlight");
        window.SelectTheme(ThemeMode.System);Layout(window);
        Check(window.ThemeLabel.Text=="Как в системе" && window.Monitor.IsVisible &&
            Appearance.Mode==ThemeMode.System && Appearance.Dark==Appearance.WindowsDark() &&
            Appearance.ReadMode(themeFile)==ThemeMode.System,"return to Windows mode");
        Appearance.RefreshSystem(false);Layout(window);
        Check(window.PageHeading.Foreground is SolidColorBrush dayInk && dayInk.Color==Color.FromRgb(0x18,0x22,0x3b) &&
            window.Rules.SelectedItem==rowBefore && draft==preset.ToJson(),"live system light preserves draft and selection");
        Appearance.RefreshSystem(true);Layout(window);
        Check(window.Monitor.IsVisible && window.PageHeading.Foreground is SolidColorBrush nightInk && nightInk.Color==Color.FromRgb(0xe3,0xea,0xf4),
            "live system dark updates loaded controls");
        Contrast("Ink","MenuFill");Contrast("SelectedText","Selected");Contrast("Ink","Highlight");
        Snapshot(window,"ru-system");
        CheckMenus(window,"ru-system");
        // DesiredSize includes the margins. Measure the untrimmed text with the same font.
        var caption=window.ThemeLabel;
        var natural=new TextBlock {Text=caption.Text,FontFamily=caption.FontFamily,
            FontWeight=caption.FontWeight,FontSize=caption.FontSize,Language=caption.Language};
        TextOptions.SetTextFormattingMode(natural,TextOptions.GetTextFormattingMode(caption));
        natural.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        Check(caption.ActualWidth>=natural.DesiredSize.Width && window.Monitor.IsVisible,
            $"system caption fits the sidebar ({natural.DesiredSize.Width} of {caption.ActualWidth}, with margins {caption.DesiredSize.Width})");
        Appearance.RefreshSystem(!Appearance.WindowsDark());
        SendMessage(new WindowInteropHelper(window).Handle,0x001a,IntPtr.Zero,IntPtr.Zero);
        Layout(window);
        Check(Appearance.Dark==Appearance.WindowsDark() && Appearance.Mode==ThemeMode.System &&
              Appearance.ReadMode(themeFile)==ThemeMode.System,"WM_SETTINGCHANGE reads the actual Windows app preference");
        window.SelectTheme(ThemeMode.Dark);Layout(window);
        Check(Appearance.Dark && Appearance.ReadMode(themeFile)==ThemeMode.Dark && window.Moon.IsVisible,"remember dark theme");
        Check(window.SavedState.Foreground is SolidColorBrush current && current.Color==Color.FromRgb(0x90,0xb8,0xe9),"updated draft color");
        Check(window.Rules.SelectedItem==rowBefore && before.SequenceEqual(preset.Compile()),"switching back preserves profile bytes");
        window.Rules.SelectedIndex=-1;
        var probe=new KbdRAlt.Config.KeyProbe.KeyProbeWindow();Open(probe);
        Snapshot(probe,"06-probe");probe.Close();
        var release=new KbdRAlt.Config.KeyProbe.M4ReleaseWindow();Open(release);
        Snapshot(release,"07-m4");release.Close();
        using var classicKeys=new KeyCapture();
        Check(!classicKeys.IsCancelShortcut(0x1b,0,true) && !classicKeys.IsCancelShortcut(0x73,0,true) &&
              classicKeys.IsCancelShortcut(0x73,0x20,true),"classic capture accepts Esc and F4, Alt+F4 cancels");
        classicKeys.IsCancelShortcut(0xa4,0,true);
        Check(classicKeys.IsCancelShortcut(0x73,0,true),"classic cancel after intercepted Alt down");
        classicKeys.IsCancelShortcut(0xa4,0,false);
        Check(!classicKeys.IsCancelShortcut(0x73,0,true),"classic F4 after Alt release");
        var capture=new CaptureWindow();
        Check(capture.Result.Foreground is SolidColorBrush captureInk && captureInk.Color==Color.FromRgb(0x90,0xb8,0xe9),"capture theme without starting capture");
        window.Layers.SelectedValue="Navigation";
        Check(window.Rules.Items.Count==4,"navigation rules");
        window.Effective.IsChecked=true;
        window.Effective.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Check(window.Rules.Items.Count==7,"inherit base rows");
        foreach(RuleRow row in window.Rules.Items)
            Check(row.Rule==preset.Find(preset.Global,"Navigation",Keymap.Code(row.Code)),"inherited row "+row.Code);
        window.Layers.SelectedValue="Base";
        window.Navigation.SelectedIndex=1;Layout(window);Snapshot(window,"profiles");
        window.LayerName.Text="Игра";
        window.NewProfileName.Text="Внешняя";Click(ButtonNamed(window,"Создать профиль"));
        Check(window.LayerName.Text=="Игра" && window.NewProfileName.Text=="","adding a profile keeps typed layer name");
        Check(preset.Keyboards.Count==1 && window.Bindings.IsVisible,"create keyboard profile");
        window.Devices.Text="HID\\TEST-ONLY";Click(ButtonNamed(window,"Привязать"));
        Check(preset.Keyboards[0].Devices.Single()=="HID\\TEST-ONLY","draft device association");
        Click(ButtonNamed(window,"Отвязать"));Check(preset.Keyboards[0].Devices.Count==0,"draft device unbind");
        window.NewProfileName.Text="Следующая";
        window.LayerName.Text="Игра";Click(ButtonNamed(window,"Создать слой"));
        Check(window.NewProfileName.Text=="Следующая" && window.LayerName.Text=="","adding a layer keeps typed profile name");
        Check(preset.Layers.Last()=="Игра","add layer");
        window.Layers.SelectedValue="Navigation";window.LayerName.Text="Курсор";
        Click(window.Rename);Check(preset.Global.Rules[2].TargetLayer=="Курсор" && preset.Global.Rules[3].Layer=="Курсор","layer rename and references");
        window.Profiles.SelectedIndex=0;
        window.Navigation.SelectedIndex=2;Layout(window);
        window.Example.SelectedIndex=2;Click(window.SimTap);
        Check(window.Simulation.Text.Contains("↑ Вверх"),"quick layer example");
        window.Example.SelectedIndex=1;Click(window.SimTap);
        Check(window.Simulation.Text.Contains("Ё /") && !window.Simulation.Text.Contains("450"),"quick tap example");
        Click(window.SimHold);
        Check(window.Sequence.Text=="+3A 450 -3A" && window.Simulation.Text.Contains("+Caps Lock (3A)"),"quick hold example");
        window.Sequence.Text="+3A 450 -3A";
        Click(ButtonNamed(window,"Проверить"));
        Check(window.Simulation.Text.Contains("Caps Lock (3A)") && window.Simulation.Text.Contains("450"),"simulation displays key names");
        Snapshot(window,"03-check");
        window.Navigation.SelectedIndex=3;Snapshot(window,"sets");
        window.Width=780;window.Height=480;
        for(int i=0;i<4;i++){window.Navigation.SelectedIndex=i;Snapshot(window,"small-"+i);}
        Check(window.SwitchTheme.IsVisible && !window.ThemeLabel.IsVisible,"compact theme icon");
        window.Width=1100;window.Height=704;
        window.Navigation.SelectedIndex=0;
        window.Layers.SelectedIndex=0;window.Effective.IsChecked=false;
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            var modal=app.Windows.OfType<RuleWindow>().Single(w=>w.IsVisible);
            modal.Left=-20000;
            var target=new WindowInteropHelper(modal).Handle;
            bool Message(int code, bool up=false,bool sys=false,bool repeat=false) {
                var msg=new MSG {
                    hwnd=target, message=(sys?0x104:0x100)+(up?1:0),
                    wParam=(IntPtr)(code==1?0x1b:0x11), lParam=(IntPtr)((code<<16)|1|(repeat||up?1<<30:0)|(up?1<<31:0))
                };
                return ComponentDispatcher.RaiseThreadMessage(ref msg);
            }
            Check(modal.IsActive && modal.Input.Record.IsKeyboardFocused && modal.Input.Listening,"new modal has key focus");
            Check(Message(1) && Message(1,repeat:true) && Message(1,up:true) &&
                  modal.Input.Value=="01" && modal.Input.Resolved.Text=="Esc" && modal.IsVisible,
                  "Esc reaches the focused input instead of the default dialog cancel action");
            modal.Mode.SelectedValue=MappingMode.Chord;
            modal.Output.Value="1D + 2A + 1F";
            Click(modal.Output.Record);
            Check(Message(0x2a) && Message(1) && Message(1,up:true) && Message(0x2a,up:true)
                && modal.Build().Output=="2A + 01","modal replaces a shortcut with Shift + Esc");
            Click(modal.Output.Record);Message(0x1d);modal.Mode.Focus();
            Check(!modal.Output.Listening && modal.Output.Value=="2A + 01","focus loss cancels shortcut replacement");
            modal.Mode.SelectedValue=MappingMode.Remap;
            modal.Input.BeginRecording();
            Check(Message(0x11d) && Message(0x11d,repeat:true) && Message(0x11d,up:true) &&
                  modal.Input.Value=="E0:1D" && !modal.Input.Listening,"Windows key messages reach the focused field only");
            modal.Input.BeginRecording();
            Check(Message(0x38,sys:true) && Message(0x38,sys:true,up:true) && modal.Input.Value=="38","system key messages");
            modal.Input.BeginRecording();Message(0x1e);
            modal.Mode.Focus();
            Check(!modal.Input.Listening && modal.Input.Value=="38","moving focus cancels pending capture");
            modal.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var list=app.Windows.OfType<KeyPicker>().Single(w=>w.IsVisible);
                list.Left=-20000;
                list.Query.Text="A";Click(list.Choose);
            }));
            Click(modal.Input.Pick);
            Check(modal.Input.Value=="1E","modal picker selects letter over incidental text match");
            modal.Output.InsertFromList("E0:1D");Click(modal.Done);
        }));
        Click(window.NewRule);Layout(window);
        Check(window.Rules.SelectedItem is RuleRow addedRow && addedRow.Rule.Key=="1E","added row selected after closing editor");
        Check(window.Example.SelectedValue==preset.Global.Rules.Last() && window.Sequence.Text=="+1E -1E",
              "saved base binding preselected for simulation");
        Check(window.Rules.Items.Count==4 && preset.Global.Rules.Last().Key=="1E" &&
            preset.Global.Rules.Last().Output=="E0:1D","new rule dialog commits to draft only");
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            var modal=app.Windows.OfType<RuleWindow>().Single(w=>w.IsVisible);
            modal.Left=-20000;
            modal.Output.InsertFromList("2A");modal.DialogResult=false;
        }));
        var button=Find<Button>(window.Rules).First(b=>b.DataContext is RuleRow row && row.Rule.Key=="1E");
        Click(button);
        Check(preset.Global.Rules.Last().Output=="E0:1D","cancel modal edit");
        var saved=new Keymap();
        saved.Global.Rules.Add(new Binding {Key="01",Mode=MappingMode.Chord,Output="1D + 2A + 1F"});
        var revise=new RuleWindow(saved.Global,"Base",saved.Layers,saved.Global.Rules.Single());
        Open(revise);
        Check(!revise.Input.Listening && revise.Input.Resolved.Text=="Esc","editing an existing Esc binding");
        Click(revise.Output.Record);
        revise.Output.OnKey(0x2a,false,false);revise.Output.OnKey(1,false,false);
        revise.Output.OnKey(1,true,false);revise.Output.OnKey(0x2a,true,false);
        saved.Global.Rules[0]=revise.Build();
        revise.Close();
        var restored=Keymap.Parse(saved.ToJson());
        var reopened=new RuleWindow(restored.Global,"Base",restored.Layers,restored.Global.Rules.Single());
        Open(reopened);
        Check(reopened.Input.Value=="01" && reopened.Output.Value=="2A + 01" &&
            reopened.Output.Resolved.Text==Presentation.Names("2A + 01") && restored.Compile().SequenceEqual(saved.Compile()),
            "reopened Esc rule retains only Shift + Esc through JSON and compilation");
        Snapshot(reopened,"ru-esc-replaced");
        reopened.Close();
        var localCopy=new RuleWindow(preset.Global,"Курсор",preset.Layers,null,tap);
        Open(localCopy);
        Check(localCopy.Heading.Text==Loc.T("OverrideBinding") && localCopy.Done.Content.ToString()==Loc.T("AddBinding")
            && !localCopy.Delete.IsVisible,"inherited row creates an override");
        localCopy.Close();
        // A built-in display name keeps multilingual examples separate from user-entered names.
        preset.Global.Name="All keyboards";
        window.BindDocument(preset);
        window.SelectTheme(ThemeMode.Light); Layout(window);
        foreach(var code in new[]{"en","ar","zh-Hans","ru"}) {
            window.SwitchTo(code); Layout(window);
            if(code!="ru")CheckMenus(window,code+"-light");
            Snapshot(window,code+"-light-bindings");
            var editor=new RuleWindow(preset.Global,"Base",preset.Layers,null);
            Open(editor);Snapshot(editor,code+"-light-new");editor.Close();
            window.Width=780;window.Height=480;
            for(int page=0;page<4;page++) {
                window.Navigation.SelectedIndex=page;
                Snapshot(window,code+"-light-compact-"+page);
            }
            window.Navigation.SelectedIndex=0;
            window.Width=1100;window.Height=704;Layout(window);
        }
        CheckReviewAndSearch(window);
        var empty=new Keymap();window.BindDocument(empty); Layout(window);
        Check(window.Empty.IsVisible && window.Rules.Items.Count==0,"empty state");
        window.Hide();
        File.WriteAllText(themeFile,"unknown");
        Check(Appearance.ReadMode(themeFile)==ThemeMode.System,"unknown preference falls back to Windows");
        File.WriteAllText(themeFile,new string('d',40));
        Check(Appearance.ReadMode(themeFile)==ThemeMode.System,"oversized theme preference safely ignored");
        File.WriteAllText(localeFile,"unknown");
        Language.Initialize(localeFile);
        Check(Loc.Code=="en","unknown preference falls back to English");
        File.Delete(localeFile);
        File.Delete(themeFile);
        Console.WriteLine($"{count} editor checks passed");
    }
}
