// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps
namespace KbdRAlt.Config.Profiles;

internal enum ChangeKind { Added, Modified, Removed }
internal sealed record Change(string Scope,string Title,string? Before,string? After)
{
    public ChangeKind Kind=>Before==null?ChangeKind.Added:After==null?ChangeKind.Removed:ChangeKind.Modified;
    public string Label=>Loc.T(Kind switch { ChangeKind.Added=>"DiffAdd",ChangeKind.Removed=>"DiffRemove",_=>"DiffEdit" });
}

// Compare the saved document with the entire draft, independently of the visible rules or a 15 s trial.
internal sealed class ChangeSet
{
    internal List<Change> Items { get; }=[];
    internal string[] Unlinked { get; }
    internal int Count(ChangeKind kind)=>Items.Count(item=>item.Kind==kind);

    private static string Describe(Binding r) {
        var row=new RuleRow(r);
        return string.Join(Environment.NewLine,new[]{row.Mode,row.Output,row.Long,row.Detail}.Where(s=>s.Length>0));
    }
    private static bool Same(Binding a,Binding b)=>
        a.Mode==b.Mode && Keymap.Action(a.Output).SequenceEqual(Keymap.Action(b.Output)) &&
        (a.Mode!=MappingMode.Layer || a.TargetLayer==b.TargetLayer) &&
        (a.Mode!=MappingMode.TapHold || (a.ThresholdMs==b.ThresholdMs &&
            Keymap.Action(a.LongOutput).SequenceEqual(Keymap.Action(b.LongOutput))));

    internal ChangeSet(Keymap before,Keymap draft) {
        Unlinked=draft.Keyboards.Where(p=>p.Devices.Count==0).Select(Presentation.Profile).ToArray();
        var set=Loc.T("Sets");
        if(before.Name!=draft.Name)Items.Add(new(set,Loc.T("SetName"),before.Name,draft.Name));
        foreach(var layer in before.Layers.Except(draft.Layers))
            Items.Add(new(set,Loc.T("Layer"),Presentation.Layer(layer),null));
        foreach(var layer in draft.Layers.Except(before.Layers))
            Items.Add(new(set,Loc.T("Layer"),null,Presentation.Layer(layer)));

        var left=before.Keyboards.ToDictionary(p=>p.Name,StringComparer.OrdinalIgnoreCase);
        var right=draft.Keyboards.ToDictionary(p=>p.Name,StringComparer.OrdinalIgnoreCase);
        CompareProfile(before.Global,draft.Global);
        foreach(var name in left.Keys.Union(right.Keys,StringComparer.OrdinalIgnoreCase))
            CompareProfile(left.GetValueOrDefault(name),right.GetValueOrDefault(name));

        // A keyboard reassigned from one profile to another is one change.
        static Dictionary<string,string> Links(Keymap map)=>map.Keyboards
            .SelectMany(p=>p.Devices.Select(id=>(id,p.Name)))
            .ToDictionary(pair=>pair.id,pair=>pair.Name,StringComparer.OrdinalIgnoreCase);
        var from=Links(before); var to=Links(draft);
        var moved=from.Keys.Union(to.Keys,StringComparer.OrdinalIgnoreCase)
            .Where(id=>from.GetValueOrDefault(id)!=to.GetValueOrDefault(id));
        foreach(var k in KeyboardNames.List(moved))
            Items.Add(new(Loc.T("WindowsDevice"),k.Title+" · "+k.Id,from.GetValueOrDefault(k.Id),to.GetValueOrDefault(k.Id)));
    }

    private void CompareProfile(KeyboardProfile? old,KeyboardProfile? next) {
        var profile=Presentation.Profile((next??old)!);
        if(old?.Name!=next?.Name)Items.Add(new(Loc.T("Profiles"),Loc.T("Profile"),old?.Name,next?.Name));
        static Dictionary<(string Layer,ushort Code),Binding> Index(KeyboardProfile? p)=>
            (p?.Rules??[]).ToDictionary(b=>(b.Layer,Keymap.Code(b.Key)));
        var from=Index(old);var to=Index(next);
        foreach(var key in from.Keys.Union(to.Keys)) {
            var a=from.GetValueOrDefault(key);
            var b=to.GetValueOrDefault(key);
            if(a!=null && b!=null && Same(a,b))continue;
            Items.Add(new(profile+" / "+Presentation.Layer(key.Layer),
                Presentation.Name(key.Code)+"  ·  "+Keymap.DisplayCode(key.Code),
                a==null?null:Describe(a),b==null?null:Describe(b)));
        }
    }
}
