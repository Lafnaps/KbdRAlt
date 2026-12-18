// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace KbdRAlt.Config.Profiles;

internal static class RuleSearch
{
    internal static bool Matches(Binding rule,string query,ushort? exact=null) {
        var input=Keymap.Code(rule.Key);
        var tap=Keymap.Action(rule.Output);
        var hold=Keymap.Action(rule.LongOutput);
        if(exact is ushort code)return input==code || tap.Contains(code) || hold.Contains(code);
        var parts=query.Split([' ','+'],StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if(parts.Length==0)return !query.Contains('+') || input==0x4e || tap.Contains((ushort)0x4e) || hold.Contains((ushort)0x4e);
        static bool MatchKey(ushort key,string token) {
            var name=Presentation.Name(key);
            if(name.Equals(token,StringComparison.OrdinalIgnoreCase))return true;
            if(token.Length==1)return name.Split(" / ").Contains(token,StringComparer.OrdinalIgnoreCase);
            if(token[0] is 'f' or 'F' && int.TryParse(token.AsSpan(1),out var n) && n is >=1 and <=24)
                return false; // F1 is a key name, distinct from F11.
            if(token.Equals("E0",StringComparison.OrdinalIgnoreCase))return key>=256;
            if((token.Length==2 && token.All(Uri.IsHexDigit)) || token.StartsWith("E0:",StringComparison.OrdinalIgnoreCase))
                return Keymap.DisplayCode(key).Equals(token,StringComparison.OrdinalIgnoreCase);
            return Presentation.Matches(new KeyRef((ushort)(key&255),key>255),token);
        }
        // A chord must belong to one output. Don't combine an input and a different action.
        bool ActionMatches(ushort[] action)=>parts.All(t=>action.Any(k=>MatchKey(k,t)));
        return ActionMatches([input]) || ActionMatches(tap) || ActionMatches(hold) ||
            (query.Trim().Length>1 && rule.Mode==MappingMode.Layer && Presentation.Layer(rule.TargetLayer).Contains(query.Trim(),StringComparison.OrdinalIgnoreCase));
    }
}

public partial class ProfileWindow
{
    private RuleRow[] visibleScope=[];
    private ushort? exactKey;
    private bool finding;
    private readonly HashSet<int> held=[];
    private int? candidate;

    private void FilterRules() {
        var query=SearchBox.Text.Trim();
        var was=(Rules.SelectedItem as RuleRow)?.Rule;
        bool filtered=query.Length>0;
        var rows=filtered?visibleScope.Where(r=>RuleSearch.Matches(r.Rule,query,exactKey)).ToArray():visibleScope;
        Rules.SelectedItem=null;
        Rules.ItemsSource=rows;
        if(was!=null)Rules.SelectedItem=rows.FirstOrDefault(r=>r.Rule==was);
        Empty.Visibility=ShowIf(rows.Length==0);
        EmptyTitle.Text=Loc.T(filtered?"NoBindingsFound":"Empty");
        EmptyHint.Text=Loc.T(filtered?"TrySearch":"EmptyHelp")+
            (Effective.IsEnabled && Effective.IsChecked!=true?Loc.T("InheritedHelp"):"");
        SearchPrompt.Visibility=ShowIf(!finding && SearchBox.Text.Length==0);
        ClearSearch.Visibility=ShowIf(!finding && SearchBox.Text.Length>0);
    }
    private void SearchChanged(object sender,TextChangedEventArgs e) {
        exactKey=null;
        if(Rules!=null)FilterRules();
    }
    private void ClearSearch_Click(object sender,RoutedEventArgs e) {
        SearchBox.Clear();
        SearchBox.Focus();
    }
    private void SearchShortcut(object sender,KeyEventArgs e) {
        if(Navigation.SelectedIndex!=0 || finding)return;
        if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) {
            SearchBox.Focus();SearchBox.SelectAll();e.Handled=true;
        } else if(SearchBox.IsKeyboardFocused && e.Key==Key.Escape) {
            SearchBox.Clear();e.Handled=true;
        } else if(SearchBox.IsKeyboardFocused && e.Key==Key.Enter && Rules.Items.Count>0) {
            Rules.SelectedIndex=0;
            Rules.ScrollIntoView(Rules.SelectedItem);
            Rules.Focus();e.Handled=true;
        }
    }

    private void FindKey_Click(object sender,RoutedEventArgs e) {
        if(finding){StopSearchCapture();return;}
        FindKey.Focus();
        finding=true;
        SearchBox.Visibility=ClearSearch.Visibility=SearchPrompt.Visibility=Visibility.Collapsed;
        ListeningHint.Visibility=StopIcon.Visibility=Visibility.Visible;
        KeyboardIcon.Visibility=Visibility.Collapsed;
        FindKey.ToolTip=Loc.T("StopCapture");
        System.Windows.Automation.AutomationProperties.SetName(FindKey,Loc.T("StopCapture"));
        ComponentDispatcher.ThreadFilterMessage+=FilterSearchKey;
    }
    private void SearchFocusLost(object sender,KeyboardFocusChangedEventArgs e)=>StopSearchCapture();
    private void StopSearchCapture() {
        if(!finding)return;
        ComponentDispatcher.ThreadFilterMessage-=FilterSearchKey;
        finding=false;
        held.Clear();candidate=null;
        SearchBox.Visibility=KeyboardIcon.Visibility=Visibility.Visible;
        ListeningHint.Visibility=StopIcon.Visibility=Visibility.Collapsed;
        FindKey.ToolTip=Loc.T("FindByPress");
        System.Windows.Automation.AutomationProperties.SetName(FindKey,Loc.T("FindByPress"));
        FilterRules();
    }
    private void FilterSearchKey(ref MSG message,ref bool handled) {
        if(handled || !finding || !IsActive || !FindKey.IsKeyboardFocused || !FindKey.IsVisible ||
           message.hwnd!=new WindowInteropHelper(this).Handle ||
           message.message is not (0x100 or 0x101 or 0x104 or 0x105))return;
        handled=true;
        long flags=message.lParam.ToInt64();
        SearchStroke((int)((flags>>16)&0x1ff),message.message is 0x101 or 0x105,(flags&(1L<<30))!=0);
    }
    internal void SearchStroke(int code,bool up,bool repeat) {
        if(!finding)return;
        if((code&255) is 0 or 255) {
            StopSearchCapture();Status.Text=Loc.T("NotSupported");return;
        }
        if(!up) {
            if(!repeat && held.Add(code))candidate=candidate==null?code:-1;
            return;
        }
        if(!held.Remove(code) || held.Count!=0 || candidate==null)return;
        int captured=candidate.Value;
        StopSearchCapture();
        if(captured<0){Status.Text=Loc.T("OneOnly")+" "+Loc.T("TrySearch");return;}
        ShowKeySearch((ushort)captured);
    }
    private void ShowKeySearch(ushort code) {
        SearchBox.Text=Presentation.Name(code)+"  ·  "+Keymap.DisplayCode(code);
        SearchBox.SelectAll();
        exactKey=code;
        FilterRules();
    }
}
