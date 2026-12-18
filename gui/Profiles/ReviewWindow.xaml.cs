// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps
using System.Windows;

namespace KbdRAlt.Config.Profiles;

internal enum ReviewAction { Inspect, Save, Trial }

public partial class ReviewWindow : Window
{
    internal ReviewWindow(ChangeSet changes,ReviewAction action) {
        InitializeComponent();
        Width=Math.Clamp(SystemParameters.WorkArea.Width-24,MinWidth,Width);
        Height=Math.Clamp(SystemParameters.WorkArea.Height-24,MinHeight,Height);
        Heading.Text=Loc.T("ReviewChanges");
        Hint.Text=Loc.T(action switch {
            ReviewAction.Save=>"DiffSaveHelp", ReviewAction.Trial=>"TrialHelp",_=>"DiffInspectHelp"
        });
        Summary.Text=Loc.F("DiffSummary",changes.Count(ChangeKind.Added),changes.Count(ChangeKind.Modified),
                           changes.Count(ChangeKind.Removed));
        Warning.Visibility=changes.Unlinked.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(changes.Unlinked.Length>0)Warning.Text=Loc.F("DiffUnlinked",string.Join(", ",changes.Unlinked));
        Details.ItemsSource=changes.Items;
        None.Visibility=changes.Items.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(action==ReviewAction.Inspect) {
            Confirm.Visibility=Visibility.Collapsed;
            Back.Content=Loc.T("DiffBack");
        } else Confirm.Content=Loc.T(action==ReviewAction.Trial?"Trial":"Apply");
    }
    private void Confirm_Click(object sender,RoutedEventArgs e)=>DialogResult=true;
}
