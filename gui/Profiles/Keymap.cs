// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KbdRAlt.Config.Profiles;

public enum MappingMode { Chord, Remap, Standard, Layer, TapHold }

public sealed class Binding
{
    public string Layer { get; set; } = "Base";
    public string Key { get; set; } = "";
    public MappingMode Mode { get; set; } = MappingMode.Standard;
    public string Output { get; set; } = "";
    public string LongOutput { get; set; } = "";
    public int ThresholdMs { get; set; } = 450;
    public string TargetLayer { get; set; } = "";
    [JsonIgnore] public string Label => $"{Layer} · {Key} → {Mode} {Mode switch {
        MappingMode.Layer => TargetLayer, MappingMode.TapHold => $"{Output} / {LongOutput} ({ThresholdMs} ms)", _ => Output }}";
}

public sealed class KeyboardProfile
{
    public string Name { get; set; } = "";
    public List<string> Devices { get; set; } = [];
    public List<Binding> Rules { get; set; } = [];
    public override string ToString() => Name;
}

public sealed class Keymap
{
    public int Version { get; set; } = 2;
    public string Name { get; set; } = "My keyboards";
    public List<string> Layers { get; set; } = ["Base", "Navigation"];
    public KeyboardProfile Global { get; set; } = new() { Name = "All keyboards" };
    public List<KeyboardProfile> Keyboards { get; set; } = [];

    public static readonly JsonSerializerOptions Json = new() {
        WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<MappingMode>(allowIntegerValues: false) }
    };
    public static Keymap Parse(string json) => JsonSerializer.Deserialize<Keymap>(json, Json)
        ?? throw new InvalidDataException(Loc.T("NoProfile"));
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static ushort Code(string text)
    {
        var s = text.Trim();
        var ext = s.StartsWith("E0:", StringComparison.OrdinalIgnoreCase);
        if (ext) s = s[3..];
        if (s.Length is < 1 or > 2 || !byte.TryParse(s, System.Globalization.NumberStyles.AllowHexSpecifier,
            System.Globalization.CultureInfo.InvariantCulture, out var scan) || scan is 0 or 255)
            throw new InvalidDataException(Loc.F("InvalidCode",text));
        return (ushort)(scan + (ext ? 256 : 0));
    }
    public static string DisplayCode(int code) => (code >= 256 ? "E0:" : "") + (code & 255).ToString("X2");

    public static ushort[] Action(string value) => value.Split(new[] { ' ', '+', ',' },
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Code).ToArray();

    private byte[] Rules(KeyboardProfile profile)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        var entries = profile.Rules.Select(r => (rule: r, layer: Layers.IndexOf(r.Layer), key: Code(r.Key)))
            .OrderBy(x => x.layer).ThenBy(x => x.key).ToArray();
        if (entries.Length > 512 * Layers.Count) throw new InvalidDataException(Loc.T("TooMany"));
        int previous = -1;
        foreach (var (r, layer, key) in entries) {
            var index = layer * 512 + key;
            if (layer < 0 || previous == index) throw new InvalidDataException(Loc.F("BadLayer",r.Layer,r.Key));
            previous = index;
            var tap = Action(r.Output);
            var hold = Action(r.LongOutput);
            var target = r.Mode == MappingMode.Layer ? Layers.IndexOf(r.TargetLayer) : 0;
            var valid = r.Mode switch {
                MappingMode.Standard => tap.Length == 0,
                MappingMode.Remap => tap.Length == 1,
                MappingMode.Chord => tap.Length is >= 1 and <= 8,
                MappingMode.Layer => tap.Length == 0 && target > 0,
                MappingMode.TapHold => tap.Length is >= 1 and <= 8 && hold.Length is >= 1 and <= 8
                    && r.ThresholdMs is >= 150 and <= 1500,
                _ => false
            };
            if (!valid || (r.Mode != MappingMode.TapHold && hold.Length != 0))
                throw new InvalidDataException(Loc.F("BadAction",profile.Name,r.Layer,r.Key,r.Mode));
            w.Write(key); w.Write((byte)layer); w.Write((byte)r.Mode); w.Write((byte)target);
            w.Write((byte)tap.Length); w.Write((byte)hold.Length); w.Write((byte)0);
            w.Write((ushort)(r.Mode == MappingMode.TapHold ? r.ThresholdMs : 0)); w.Write((ushort)0);
            foreach (var action in new[] { tap, hold })
                for (int i = 0; i < 8; i++) w.Write(i < action.Length ? action[i] : (ushort)0);
        }
        return stream.ToArray();
    }

    public byte[] Compile()
    {
        if (Version != 2 || string.IsNullOrWhiteSpace(Name) || Layers.Count is < 1 or > 16 ||
            Layers[0] != "Base" || Layers.Any(string.IsNullOrWhiteSpace) ||
            Layers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Layers.Count)
            throw new InvalidDataException(Loc.T("MissingName"));
        if (Global.Devices.Count != 0) throw new InvalidDataException(Loc.T("GlobalDevices"));
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        int count = 1 + Keyboards.Sum(k => k.Devices.Count);
        if (count > 64) throw new InvalidDataException(Loc.T("DeviceCount"));
        w.Write(2); w.Write(count); w.Write(Layers.Count);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in new[] { Global }.Concat(Keyboards)) {
            if (string.IsNullOrWhiteSpace(profile.Name) || !names.Add(profile.Name))
                throw new InvalidDataException(Loc.T("Distinct"));
            byte[] rules = Rules(profile);
            foreach (var id in ReferenceEquals(profile, Global) ? new[] { "" }.AsEnumerable() : profile.Devices) {
                if ((!ReferenceEquals(profile, Global) && string.IsNullOrWhiteSpace(id)) ||
                    id.Length > 200 || id.Any(char.IsControl) || !ids.Add(id))
                    throw new InvalidDataException(Loc.F("InvalidInstance",id));
                w.Write(id.Length); w.Write(profile.Rules.Count); w.Write(Encoding.Unicode.GetBytes(id));
                if ((id.Length & 1) != 0) w.Write((ushort)0);
                w.Write(rules);
                if (stream.Length > 1024 * 1024) throw new InvalidDataException(Loc.T("TooLarge"));
            }
        }
        return stream.ToArray();
    }

    public Binding? Find(KeyboardProfile profile, string layer, ushort input)
    {
        Binding? Local(KeyboardProfile p, string l) =>
            p.Rules.FirstOrDefault(r => r.Layer == l && Code(r.Key) == input);
        return Local(profile, layer) ?? Local(Global, layer) ??
            (layer == "Base" ? null : Local(profile, "Base") ?? Local(Global, "Base"));
    }
}
