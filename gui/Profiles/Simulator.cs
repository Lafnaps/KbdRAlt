// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO;

namespace KbdRAlt.Config.Profiles;

internal static class Simulator
{
    private sealed record Press(ushort Key, Binding Rule, long Start, long Order) {
        public bool Pending { get; set; } = Rule.Mode==MappingMode.TapHold;
    }
    public static string Run(Keymap map,KeyboardProfile profile,string sequence,
        Func<ushort,string>? label=null,Func<MappingMode,string>? modeName=null,Func<string,string>? layerName=null)
    {
        var lines=new List<string>();
        var down=new Dictionary<ushort,Press>();
        var owners=new Dictionary<ushort,int>();
        long now=0, order=0;
        void Key(ushort code,bool up,bool repeat=false) {
            int current=owners.GetValueOrDefault(code);
            if(up) { if(current>0) owners[code]=current-1; if(current>1)return; }
            else if(!repeat) {owners[code]=current+1;if(current!=0)return;}
            lines.Add($"{now,5} {Loc.T("Ms")}   {(up?"−":"+")}{label?.Invoke(code)??Keymap.DisplayCode(code)}");
        }
        void Pulse(string action) {
            var keys=Keymap.Action(action);
            foreach(var k in keys) Key(k,false);
            foreach(var k in keys.Reverse()) Key(k,true);
        }
        void Resolve(Press p,bool longPress) {
            p.Pending=false;Pulse(longPress?p.Rule.LongOutput:p.Rule.Output);
        }
        void Advance(long until) {
            foreach(var p in down.Values.Where(p=>p.Pending && p.Start+p.Rule.ThresholdMs<=until)
                .OrderBy(p=>p.Start+p.Rule.ThresholdMs).ThenBy(p=>p.Order).ToArray()) {
                now=p.Start+p.Rule.ThresholdMs; Resolve(p,true);
            }
            now=until;
        }
        foreach(var token in sequence.Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)) {
            if(token[0]!='+' && token[0]!='-') {
                if(!int.TryParse(token,out var wait)||wait<0) throw new InvalidDataException(Loc.F("BadDuration",token));
                Advance(now+wait); continue;
            }
            ushort key=Keymap.Code(token[1..]); bool up=token[0]=='-';
            bool held=down.TryGetValue(key,out var p);
            if(!held) {
                if(!up && key is not (0x2a or 0x36 or 0x1d or 0x11d or 0x38 or 0x138 or 0x15b or 0x15c))
                    foreach(var previous in down.Values.Where(x=>x.Pending).OrderBy(x=>x.Order).ToArray()) Resolve(previous,false);
                string layer=down.Values.Where(x=>x.Rule.Mode==MappingMode.Layer)
                    .MaxBy(x=>x.Order)?.Rule.TargetLayer ?? "Base";
                var rule=map.Find(profile,up?"Base":layer,key) ?? new Binding{Key=Keymap.DisplayCode(key)};
                p=new Press(key,rule,now,++order);
                var source=profile.Rules.Contains(rule)?profile.Name:map.Global.Rules.Contains(rule)?map.Global.Name:"Windows";
                if(source=="All keyboards")source=Loc.T("Global");
                lines.Add($"{now,5} {Loc.T("Ms")}   {label?.Invoke(key)??rule.Key} · {source} / {layerName?.Invoke(rule.Layer)??rule.Layer} · {modeName?.Invoke(rule.Mode)??rule.Mode.ToString()}");
                if(up) {
                    if(rule.Mode is MappingMode.Standard or MappingMode.Remap) {
                        var output=rule.Mode==MappingMode.Standard?key:Keymap.Action(rule.Output)[0];
                        if(owners.GetValueOrDefault(output)==0)Key(output,true);
                    }
                    continue;
                }
                down.Add(key,p);
            }
            var r=p!.Rule;
            if(r.Mode is MappingMode.Standard or MappingMode.Remap)
                Key(r.Mode==MappingMode.Standard?key:Keymap.Action(r.Output)[0],up,held&&!up);
            else if(r.Mode==MappingMode.Chord && !up && !held) Pulse(r.Output);
            else if(r.Mode==MappingMode.TapHold && up && p.Pending) Resolve(p,false);
            if(up) down.Remove(key);
        }
        return string.Join(Environment.NewLine,lines);
    }
}
