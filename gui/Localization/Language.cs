// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace KbdRAlt.Config;

internal static class Language
{
    private static string preference="";
    private static ResourceDictionary? resources;

    internal static void Initialize(string? path=null) {
        preference=path ?? Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"KbdRAlt","language.txt");
        var code="en";
        try {
            if(File.Exists(preference) && new FileInfo(preference).Length<=32)
                code=File.ReadAllText(preference).Trim();
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        Apply(code);
    }

    private static void Apply(string code) {
        Loc.Select(code);
        var next=new ResourceDictionary {
            ["UiFlow"]=Loc.Code=="ar"?FlowDirection.RightToLeft:FlowDirection.LeftToRight,
            ["UiLanguage"]=XmlLanguage.GetLanguage(Loc.Code)
        };
        foreach(var (id,value) in Loc.Strings) next["Ui."+id]=value;
        var list=Application.Current.Resources.MergedDictionaries;
        if(resources==null) list.Insert(0,next);
        else list[list.IndexOf(resources)]=next;
        resources=next;
    }
    internal static bool Change(string code) {
        Apply(code);
        try {
            if(!Path.IsPathFullyQualified(preference))return false;
            Directory.CreateDirectory(Path.GetDirectoryName(preference)!);
            File.WriteAllText(preference,Loc.Code);
            return true;
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static ContextMenu Open(Button anchor,Action<string> select,bool below=false) =>
        ChoiceMenu.Open(anchor,Loc.Languages,Loc.Code,select,below);
}

// Use the same popup for both sidebar settings and the classic language button.
internal static class ChoiceMenu
{
    internal static ContextMenu Open<T>(Button anchor,IEnumerable<KeyValuePair<T,string>> values,
                                         T current,Action<T> select,bool below=false)
    {
        var menu=new ContextMenu {
            PlacementTarget=anchor, FlowDirection=anchor.FlowDirection, Language=anchor.Language,
            Placement=below?System.Windows.Controls.Primitives.PlacementMode.Bottom:
                System.Windows.Controls.Primitives.PlacementMode.Top,
            VerticalOffset=below?5:-5, MinWidth=Math.Max(174,anchor.ActualWidth),
            Style=(Style)anchor.FindResource("ChoiceMenu")
        };
        foreach(var (value,label) in values) {
            var item=new MenuItem {
                Header=label, IsCheckable=true, IsChecked=EqualityComparer<T>.Default.Equals(value,current),
                Style=(Style)anchor.FindResource("ChoiceItem")
            };
            item.Click+=(_,_)=>select(value);
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
        return menu;
    }
}
