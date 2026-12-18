// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

namespace KbdRAlt.Config;

/// <summary>Set 1 physical positions. Physical legends are hints, not generated text.</summary>
public static class ScanCodes
{
    private static string language="";
    private static Dictionary<int,string> names = new();
    private static Dictionary<int,string> Names {
        get {
            if(language!=Loc.Code) { names=Build(); language=Loc.Code; }
            return names;
        }
    }

    private static Dictionary<int,string> Build() {
        var labels = new Dictionary<int,string>
        {
            [0x138]=Loc.T("RightAlt"), [0x38]=Loc.T("LeftAlt"), [0x2A]=Loc.T("LeftShift"), [0x36]=Loc.T("RightShift"),
            [0x1D]=Loc.T("LeftCtrl"), [0x11D]=Loc.T("RightCtrl"), [0x15B]=Loc.T("LeftWin"), [0x15C]=Loc.T("RightWin"),
            [0x3A]="Caps Lock", [0x29]=Loc.T("Grave"), [0x39]=Loc.T("Space"), [0x01]="Esc", [0x0F]="Tab",
            [0x0E]="Backspace", [0x1C]="Enter", [0x15D]=Loc.T("Menu"), [0x137]="Print Screen",
            [0x46]="Scroll Lock", [0x152]="Insert", [0x153]="Delete", [0x147]="Home", [0x14F]="End",
            [0x149]="Page Up", [0x151]="Page Down", [0x148]=Loc.T("Up"), [0x150]=Loc.T("Down"),
            [0x14B]=Loc.T("Left"), [0x14D]=Loc.T("Right"), [0x0C]=Loc.T("Minus"), [0x0D]=Loc.T("Equals"),
            [0x1A]=Loc.T("BracketLeft"), [0x1B]=Loc.T("BracketRight"), [0x27]=Loc.T("Semicolon"), [0x28]=Loc.T("Quote"), [0x2B]="\\",
            [0x33]=Loc.T("Comma"), [0x34]=Loc.T("Period"), [0x35]=Loc.T("Slash"), [0x56]="ISO 102",
            [0x45]="Num Lock", [0x11C]="Num Enter", [0x135]="Num /", [0x37]="Num *", [0x4A]="Num −",
            [0x4E]="Num +", [0x53]="Num .", [0x120]=Loc.T("Mute"), [0x12E]=Loc.T("Quieter"), [0x130]=Loc.T("Louder"),
            [0x122]=Loc.T("Play"), [0x124]=Loc.T("Stop"), [0x110]=Loc.T("Prev"), [0x119]=Loc.T("Next"),
            [0x121]=Loc.T("Calculator"), [0x16B]=Loc.T("Computer"), [0x16C]=Loc.T("Mail")
        };

        void Row(int first, string latin, string ru, string[] ar) {
            for (int i=0; i<latin.Length; i++)
                labels[first+i]=Loc.Code switch {
                    "ru"=>$"{latin[i]} / {ru[i]}", "ar"=>$"{latin[i]} / {ar[i]}",
                    _=>latin[i].ToString()
                };
        }
        Row(0x10,"QWERTYUIOP","ЙЦУКЕНГШЩЗ",["ض","ص","ث","ق","ف","غ","ع","ه","خ","ح"]);
        Row(0x1E,"ASDFGHJKL","ФЫВАПРОЛД",["ش","س","ي","ب","ل","ا","ت","ن","م"]);
        Row(0x2C,"ZXCVBNM","ЯЧСМИТЬ",["ئ","ء","ؤ","ر","لا","ى","ة"]);
        int[] pad = [0x52,0x4F,0x50,0x51,0x4B,0x4C,0x4D,0x47,0x48,0x49];
        for (int i=0; i<10; i++) {
            labels[2+i]=((i+1)%10).ToString();
            labels[pad[i]]=$"Num {i}";
            labels[0x3B+i]=$"F{i+1}";
        }
        labels[0x57]="F11"; labels[0x58]="F12";
        for (int i=0; i<11; i++) labels[0x64+i]=$"F{i+13}";
        labels[0x76]="F24";
        return labels;
    }

    public static string? NameOf(ushort scan, bool extended)
        => Names.GetValueOrDefault(scan + (extended ? 256 : 0));

    internal static IEnumerable<KeyRef> All => Names.Keys.Select(k => new KeyRef((ushort)(k & 255),k>=256));

    // Common choices in the legacy editor.
    public static IEnumerable<KeyRef> CommonOutputs()
    {
        yield return new KeyRef(0x38, false);  // Left Alt
        yield return new KeyRef(0x2A, false);  // Left Shift
        yield return new KeyRef(0x1D, false);  // Left Ctrl
        yield return new KeyRef(0x5B, true);   // Left Win
        yield return new KeyRef(0x29, false);  // key left of 1
        yield return new KeyRef(0x3A, false);  // CapsLock
        yield return new KeyRef(0x01, false);  // Esc
        yield return new KeyRef(0x0F, false);  // Tab
    }
}
