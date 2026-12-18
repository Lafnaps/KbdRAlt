// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps
using System.Runtime.InteropServices;
using System.Text;

namespace KbdRAlt.Config.Profiles;

// A label is presentation only. The driver always gets the original instance ID.
internal sealed record KeyboardChoice(string Id,string Title)
{
    public override string ToString()=>Title;
}

internal static class KeyboardNames
{
    // devpkey.h. Query only the keyboard and its immediate transport, never a hub or host controller.
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format,uint id) {
        public readonly Guid Format=format;
        public readonly uint Id=id;
    }
    private static readonly Guid Device=new("a45c254e-df1c-4efd-8020-67d146a850e0");
    private static readonly PropertyKey Friendly=new(Device,14), Description=new(Device,2),
        BusName=new(new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"),4);

    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern uint CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32.dll",ExactSpelling=true)]
    private static extern uint CM_Get_Parent(out uint parent,uint node,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern uint CM_Get_Device_IDW(uint node,StringBuilder id,uint chars,uint flags);
    [DllImport("cfgmgr32.dll",ExactSpelling=true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node,in PropertyKey key,out uint type,
        [Out] byte[] value,ref uint bytes,uint flags);

    private static string? Read(uint node,PropertyKey key) {
        byte[] buffer=new byte[1024];
        uint size=(uint)buffer.Length;
        if(CM_Get_DevNode_PropertyW(node,in key,out var type,buffer,ref size,0)!=0 ||
           type!=0x12 || size<4 || size>buffer.Length)return null; // DEVPROP_TYPE_STRING
        var name=Encoding.Unicode.GetString(buffer,0,(int)size).TrimEnd('\0').Trim();
        return name.Length>0 && !name.Any(char.IsControl)?name:null;
    }

    private static string? Transport(string id) {
        if(id.StartsWith("USB\\VID_",StringComparison.OrdinalIgnoreCase))return "USB";
        if(id.StartsWith("BTH",StringComparison.OrdinalIgnoreCase) ||
           id.StartsWith(@"HID\{00001812-",StringComparison.OrdinalIgnoreCase))return "Bluetooth";
        return null;
    }
    internal static string Describe(string id) {
        var connection=Transport(id);
        string? name=null;
        if(id.Length is >0 and <200 && !id.Any(char.IsControl) && CM_Locate_DevNodeW(out uint node,id,0)==0) {
            name=Read(node,Friendly)??Read(node,BusName);
            if(id.StartsWith("HID\\",StringComparison.OrdinalIgnoreCase) && CM_Get_Parent(out var parent,node,0)==0) {
                var parentId=new StringBuilder(201);
                if(CM_Get_Device_IDW(parent,parentId,201,0)==0 && Transport(parentId.ToString()) is string bus) {
                    connection=bus;
                    name??=Read(parent,BusName)??Read(parent,Friendly);
                }
            }
            name??=Read(node,Description);
        }
        if(name==null)return Loc.T("UnknownKeyboard");
        return connection==null ? name : name+" · "+connection;
    }

    internal static KeyboardChoice[] List(IEnumerable<string> ids,Func<string,string>? describe=null) {
        describe??=Describe;
        var choices=ids.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id=>new KeyboardChoice(id,describe(id))).ToArray();
        // Keep numbering stable when a linked keyboard moves to the start of the list.
        var numbers=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach(var group in choices.GroupBy(c=>c.Title,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1)) {
            int number=0;
            foreach(var item in group.OrderBy(c=>c.Id,StringComparer.OrdinalIgnoreCase))numbers[item.Id]=++number;
        }
        return choices.Select(c=>numbers.TryGetValue(c.Id,out int n)?c with {Title=c.Title+" · #"+n}:c).ToArray();
    }
}
