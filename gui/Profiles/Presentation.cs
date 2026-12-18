// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.IO;

namespace KbdRAlt.Config.Profiles;

// All localized labels stay outside the serialized document and the driver ABI.
internal static class Presentation
{
    internal static Dictionary<MappingMode,string> Modes => new() {
        [MappingMode.Standard]=Loc.T("Normal"), [MappingMode.Remap]=Loc.T("Single"),
        [MappingMode.Chord]=Loc.T("Shortcut"), [MappingMode.Layer]=Loc.T("Layer"),
        [MappingMode.TapHold]=Loc.T("Dual")
    };
    public static string Layer(string s) => s switch {
        "Base" => Loc.T("Base"), "Navigation" => Loc.T("Navigation"), _ => s
    };
    public static string Profile(KeyboardProfile p) => p.Name=="All keyboards" ? Loc.T("Global") : p.Name;
    public static string Name(ushort k) => ScanCodes.NameOf((ushort)(k&255), k>=256) ?? Loc.T("Key")+Keymap.DisplayCode(k);
    public static string Names(string keys) => string.Join(" + ",Keymap.Action(keys).Select(Name));
    public static string Codes(string keys) => string.Join(" + ",Keymap.Action(keys).Select(k=>Keymap.DisplayCode(k)));

    public static bool Matches(KeyRef key,string text) {
        string alias=key.Code switch {
            "38"=>"lalt left alt", "E0:38"=>"ralt right alt altgr", "1D"=>"lctrl left ctrl control",
            "E0:1D"=>"rctrl right ctrl control", "2A"=>"lshift left shift","36"=>"rshift right shift",
            "E0:5B"=>"lwin left win", "E0:5C"=>"rwin right win", "39"=>"space", "01"=>"escape", _=>""
        };
        string value=key.Display+" "+key.Display.Replace(" ","")+" "+alias;
        return text.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(t=>value.Contains(t,StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed record RuleRow(Binding Rule, string Origin = "")
{
    public string Input => Presentation.Name(Keymap.Code(Rule.Key));
    public string Code => Keymap.DisplayCode(Keymap.Code(Rule.Key));
    public string Mode => Presentation.Modes[Rule.Mode];
    public string Detail => Rule.Mode==MappingMode.TapHold ? Loc.F("After",Rule.ThresholdMs) :
        Rule.Mode==MappingMode.Layer ? Loc.T("WhenHeld") : "";
    public string Output => Rule.Mode switch {
        MappingMode.Standard => Input,
        MappingMode.Layer => Presentation.Layer(Rule.TargetLayer),
        MappingMode.TapHold => Loc.T("TapPrefix")+Presentation.Names(Rule.Output),
        _ => Presentation.Names(Rule.Output)
    };
    public string OutputCode => Rule.Mode switch {
        MappingMode.Standard => Code, MappingMode.Layer => Loc.T("UntilUp"),
        _ => Presentation.Codes(Rule.Output)
    };
    public string Long => Rule.Mode==MappingMode.TapHold ? Loc.T("HoldPrefix")+Presentation.Names(Rule.LongOutput) : "";
    public string LongCode => Rule.Mode==MappingMode.TapHold ? Presentation.Codes(Rule.LongOutput) : "";
    public IEnumerable<string> Details => new[]{Detail,Origin}.Where(s=>s.Length>0);
    public string EditHint => Origin.Length>0 ? Loc.T("LocalEdit") : Loc.T("EditBinding");
}

internal static class Draft
{
    public static Binding Create(string input,MappingMode mode,string output,string hold,string delay,
                                 string layer,string? target,IEnumerable<Binding> others) {
        if(string.IsNullOrWhiteSpace(input))throw new InvalidDataException(Loc.T("NeedSource"));
        var code=Keymap.Code(input);
        if(others.Any(b=>b.Layer==layer && Keymap.Code(b.Key)==code))
            throw new InvalidDataException(Loc.F("Duplicate",Presentation.Name(code)));
        var rule=new Binding {Key=Keymap.DisplayCode(code), Layer=layer, Mode=mode};
        // Hidden controls keep their draft when toggling modes but must never leak into a rule.
        if(mode is MappingMode.Chord or MappingMode.Remap or MappingMode.TapHold) {
            var n=Keymap.Action(output).Length;
            if(mode==MappingMode.Remap && n!=1) throw new InvalidDataException(Loc.T("SelectSingle"));
            if(n is <1 or >8) throw new InvalidDataException(Loc.T("SelectAction"));
            rule.Output=Presentation.Codes(output);
        }
        if(mode==MappingMode.TapHold) {
            if(Keymap.Action(hold).Length is <1 or >8) throw new InvalidDataException(Loc.T("SelectHold"));
            if(!int.TryParse(delay,out var ms) || ms is <150 or >1500) throw new InvalidDataException(Loc.T("DelayError"));
            rule.LongOutput=Presentation.Codes(hold);
            rule.ThresholdMs=ms;
        }
        if(mode==MappingMode.Layer) {
            if(string.IsNullOrEmpty(target) || target=="Base") throw new InvalidDataException(Loc.T("SelectLayer"));
            rule.TargetLayer=target;
        }
        return rule;
    }
}
