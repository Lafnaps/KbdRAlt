// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace KbdRAlt.Config.Profiles;

public partial class KeyPicker : Window
{
    private sealed record Choice(string Name,string Code);
    public string? Result { get; private set; }

    public KeyPicker() {
        InitializeComponent();
        Refresh();
        Loaded+=(_,_)=>Query.Focus();
    }
    private void Refresh() {
        string query=Query.Text.Trim();
        var options=ScanCodes.All.Where(k=>Presentation.Matches(k,query))
            .OrderByDescending(k=>string.Equals(query,k.Code,StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(k=>Presentation.Name(Keymap.Code(k.Code)).Split(" / ").Contains(query,StringComparer.OrdinalIgnoreCase))
            .Select(k=>new Choice(Presentation.Name(Keymap.Code(k.Code)),k.Code)).ToArray();
        Options.ItemsSource=options;
        Options.SelectedIndex=options.Length>0?0:-1;
        if(options.Length>0) Options.ScrollIntoView(options[0]);
        Empty.Visibility=options.Length>0?Visibility.Collapsed:Visibility.Visible;
        Choose.IsEnabled=options.Length>0;
    }
    private void Filter(object s, TextChangedEventArgs e) { if(IsInitialized)Refresh(); }
    private void Selected(object s,SelectionChangedEventArgs e)=>Choose.IsEnabled=Options.SelectedItem!=null;
    private void QueryKey(object s,KeyEventArgs e) {
        if(e.Key!=Key.Down || Options.Items.Count==0)return;
        (Options.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
        e.Handled=true;
    }
    private void ListKey(object s,KeyEventArgs e) { if(e.Key==Key.Enter) Accept(s,e); }
    private void DoubleClick(object s,MouseButtonEventArgs e) {
        if(ItemsControl.ContainerFromElement(Options,e.OriginalSource as DependencyObject) is ListBoxItem)Accept(s,e);
    }
    private void Accept(object s,RoutedEventArgs e) {
        if(Options.SelectedItem is Choice choice) { Result=choice.Code; DialogResult=true; }
    }
}
