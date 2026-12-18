using KbdRAlt.Config.Profiles;
using System.Text;

int checks=0;
void Check(bool ok,string name) {
    if(!ok) throw new Exception(name);Console.WriteLine("PASS "+name);checks++;
}
var map=new Keymap{Layers=["Base","Navigation","Media"]};
map.Global.Rules=[
    new(){Key="3A",Mode=MappingMode.TapHold,Output="29",LongOutput="3A"},
    new(){Key="E0:38",Mode=MappingMode.Chord,Output="38+2A"},
    new(){Key="57",Mode=MappingMode.Layer,TargetLayer="Navigation"},
    new(){Key="58",Mode=MappingMode.Layer,TargetLayer="Media"},
    new(){Key="24",Layer="Navigation",Mode=MappingMode.Remap,Output="E0:4B"},
    new(){Key="24",Layer="Media",Mode=MappingMode.Remap,Output="E0:4D"},
    new(){Key="41",Mode=MappingMode.TapHold,Output="1D+2E",LongOutput="1D+2F",ThresholdMs=150},
    new(){Key="42",Mode=MappingMode.Remap,Output="1D"},
    new(){Key="3B",Layer="Navigation",Mode=MappingMode.Remap,Output="3A"}
];
var local=new KeyboardProfile{Name="External",Devices=["HID\\TEST-ONLY"],Rules=[new(){Key="3A",Mode=MappingMode.Standard}]};
map.Keyboards.Add(local);
var bytes=map.Compile();
Check(BitConverter.ToInt32(bytes)==2 && BitConverter.ToInt32(bytes,4)==2 && BitConverter.ToInt32(bytes,8)==3,"v2 binary header");
Check(Keymap.Parse(map.ToJson()).Compile().SequenceEqual(bytes),"JSON round trip equals complete binary");
Check(map.Find(local,"Navigation",0x3a)?.Mode==MappingMode.Standard,"local Standard overrides global TapHold");
string[] Output(string s,KeyboardProfile? k=null)=>Simulator.Run(map,k??map.Global,s).Split(Environment.NewLine)
    .Where(l=>!l.Contains(" · ")).Select(l=>l.Split(KbdRAlt.Config.Loc.T("Ms"))[1].Trim()).ToArray();
void Expect(string events,params string[] expected)=>Check(Output(events).SequenceEqual(expected),events);
Expect("+3A 449 -3A","+29","−29");Expect("+3A 450","+3A","−3A");Expect("+3A 451 -3A","+3A","−3A");
Expect("+3A 100 +24 -3A -24","+29","−29","+24","−24");Expect("+2A +3A 30 -3A -2A","+2A","+29","−29","−2A");
Expect("+57 +24 -57 +24 -24","+E0:4B","+E0:4B","−E0:4B");
Expect("+57 +58 -57 +24 -24 -58","+E0:4D","−E0:4D");
Expect("+57 +58 -58 +24 -24 -57","+E0:4B","−E0:4B");
Expect("+E0:38","+38","+2A","−2A","−38");
Expect("+E0:38 +E0:38 -E0:38","+38","+2A","−2A","−38");
Expect("+E0:38 50 +1E 20 -1E 30 -E0:38","+38","+2A","−2A","−38","+1E","−1E");
Expect("-E0:38 +E0:38 -E0:38 +E0:38 -E0:38","+38","+2A","−2A","−38","+38","+2A","−2A","−38");
Expect("+2A +E0:38 -E0:38 -2A","+2A","+38","−38","−2A");
Expect("+41 149"); // TapHold still waits for the threshold or an early release.
Expect("+41 149 -41","+1D","+2E","−2E","−1D");Expect("+41 150 -41","+1D","+2F","−2F","−1D");
Expect("+1D +42 -42 -1D","+1D","−1D");
foreach (var tap in new[]{"29","1D+2E"}) foreach(var hold in new[]{"3A","1D+2F"}) {
    map.Global.Rules.Add(new(){Key="44",Mode=MappingMode.TapHold,Output=tap,LongOutput=hold});
    Check(map.Compile().Length>0 && Output("+44 -44").Length==2*Keymap.Action(tap).Length &&
        Output("+44 450 -44").Length==2*Keymap.Action(hold).Length,"tap "+tap+" / hold "+hold);
    map.Global.Rules.RemoveAt(map.Global.Rules.Count-1);
}
var large=new Keymap();for(int i=1;i<=110;i++)large.Global.Rules.Add(new(){Key=i.ToString("X2")});
Check(large.Compile().Length==20+44*110,"110 independent input positions");
void Reject(Action act,string name){try{act();}catch(InvalidDataException){Check(true,name);return;}throw new Exception(name);}
large.Global.Rules.Add(new(){Key="01"}); Reject(()=>large.Compile(),"duplicate rejected");
var bad=Keymap.Parse(map.ToJson());bad.Global.Rules[0].ThresholdMs=149;Reject(()=>bad.Compile(),"out-of-range threshold rejected");
bad=Keymap.Parse(map.ToJson());bad.Global.Rules[2].TargetLayer="Absent";Reject(()=>bad.Compile(),"unknown layer rejected");
Check(Output("+3A 900 -3A",local).SequenceEqual(new[]{"+3A","−3A"}),"keyboard-specific native rule");
var preset=Keymap.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"caps-navigation.json")));
Check(preset.Compile().Length>0 && preset.Global.Rules.Count==7 && preset.Keyboards.Count==0,"portable example compiles");
Check(Simulator.Run(preset,preset.Global,"+57 +17 -17 -57").Contains("+E0:48"),"example F11+I produces Up");
if(args.Length==1) {
    Directory.CreateDirectory(args[0]);File.WriteAllText(Path.Combine(args[0],"fixture.json"),map.ToJson(),new UTF8Encoding(false));
    File.WriteAllBytes(Path.Combine(args[0],"fixture.bin"),bytes);
}
Console.WriteLine($"{checks} profile checks passed");
