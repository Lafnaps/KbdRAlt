// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace KbdRAlt.Config.Profiles;

internal enum ThemeMode { System, Light, Dark }

internal static class Appearance
{
    private static ResourceDictionary? palette;
    private static string preference = "";
    internal static bool Dark { get; private set; }

    internal static ThemeMode Mode { get; private set; }

    internal static void Initialize(string? preferencePath=null)
    {
        preference=preferencePath ?? Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"KbdRAlt","theme.txt");
        if(palette==null)
            EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender,_)=>Attach((Window)sender)));
        Mode=ReadMode(preference);
        ApplyMode();
    }

    internal static ThemeMode ReadMode(string file)
    {
        try {
            if(File.Exists(file) && new FileInfo(file).Length<=32)
                return File.ReadAllText(file).Trim().ToLowerInvariant() switch {
                    "light"=>ThemeMode.Light, "dark"=>ThemeMode.Dark, _=>ThemeMode.System
                };
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        return ThemeMode.System;
    }

    internal static bool WindowsDark()
    {
        try {
            using var key=Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) {
            return false;
        }
    }

    private static void Attach(Window window)
    {
        UpdateCaption(window);
        if(HwndSource.FromHwnd(new WindowInteropHelper(window).Handle) is not { } source)return;
        source.AddHook(ThemeMessage);
        window.Unloaded+=Detach;
    }

    private static void Detach(object sender,RoutedEventArgs args)
    {
        var window=(Window)sender;
        window.Unloaded-=Detach;
        if(PresentationSource.FromVisual(window) is HwndSource source)source.RemoveHook(ThemeMessage);
    }

    private static IntPtr ThemeMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled)
    {
        const int SettingChange=0x001A, ThemeChanged=0x031A;
        if(Mode==ThemeMode.System && message is SettingChange or ThemeChanged)
            RefreshSystem(WindowsDark());
        return IntPtr.Zero;
    }

    private static void ApplyMode()=>Apply(Mode==ThemeMode.Dark || (Mode==ThemeMode.System && WindowsDark()));

    internal static void RefreshSystem(bool dark)
    {
        if(Mode==ThemeMode.System && dark!=Dark)Apply(dark);
    }

    internal static bool Select(ThemeMode mode)
    {
        Mode=mode;
        ApplyMode();
        try {
            if(!Path.IsPathFullyQualified(preference))return false;
            Directory.CreateDirectory(Path.GetDirectoryName(preference)!);
            File.WriteAllText(preference,mode.ToString().ToLowerInvariant());
            return true;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // Only brushes move. Windows, controls and in-progress edits keep their identity.
    private static void Apply(bool dark)
    {
        if(palette!=null && dark==Dark)return;
        var name=dark?"Cohavero":"Light";
        var next=new ResourceDictionary {
            Source=new Uri($"/KbdRAltConfig;component/Profiles/{name}.xaml",UriKind.Relative)
        };
        var dictionaries=Application.Current.Resources.MergedDictionaries;
        if(palette==null)dictionaries.Add(next);
        else dictionaries[dictionaries.IndexOf(palette)]=next;
        palette=next;
        Dark=dark;
        foreach(Window w in Application.Current.Windows) UpdateCaption(w);
    }

    private static void UpdateCaption(Window window)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        var handle=new WindowInteropHelper(window).Handle;
        if(handle==IntPtr.Zero)return;
        const int ImmersiveDarkMode=20;
        int value=Dark?1:0;
        _=DwmSetWindowAttribute(handle,ImmersiveDarkMode,ref value,sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
}
