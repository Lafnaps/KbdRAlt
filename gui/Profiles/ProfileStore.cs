// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace KbdRAlt.Config.Profiles;

internal static class ProfileStore
{
    private const string Parameters = @"SYSTEM\CurrentControlSet\Services\kbdralt\Parameters";
    private const string Documents = "ProfileDocuments";
    public static Guid Active {
        get { using var key = Registry.LocalMachine.OpenSubKey(Parameters); return Pair(key).current; }
    }

    private static (Guid current, Guid previous) Pair(RegistryKey? key) => key?.GetValue("ActiveGeneration") switch {
        null => (Guid.Empty, Guid.Empty),
        byte[] { Length: 32 } b => (new Guid(b.AsSpan(0,16)), new Guid(b.AsSpan(16,16))),
        _ => throw new InvalidDataException(Loc.T("BadRevision"))
    };
    public static long? Boot {
        get { using var rt = Registry.LocalMachine.OpenSubKey(Parameters + @"\Runtime");
            return rt?.GetValue(":Engine") is byte[] { Length: 16 } b && BitConverter.ToInt64(b) == 2
                && ServiceQuery.StateOf("kbdralt") == "Running" ? BitConverter.ToInt64(b,8) : null; }
    }
    public static bool HasHistory {
        get { using var key = Registry.LocalMachine.OpenSubKey(Parameters); return Pair(key)!=(Guid.Empty,Guid.Empty); }
    }
    public static string Status() {
        using var rt = Registry.LocalMachine.OpenSubKey(Parameters + @"\Runtime");
        if (Boot == null || rt?.GetValue(":Generation") is not byte[] { Length: 28 } b)
            return Loc.T("OfflineHelp");
        var id = new Guid(b.AsSpan(0,16));
        var error = BitConverter.ToInt32(b,24);
        return (SystemState.IsBypassed() ? Loc.T("PausedPrefix") : "") +
            (error != 0 ? Loc.F("ErrorPrefix",error) : "") +
            (BitConverter.ToUInt32(b,20) != 0 ? Loc.T("ReleaseKeys") : "") +
            (BitConverter.ToUInt32(b,16) != 0 ? Loc.T("TrialPrefix") : "") +
            (id == Guid.Empty ? Loc.T("Upgrade") : Loc.T("ActiveSet")+id.ToString("N")[..8]);
    }
    public static Keymap Read(out Guid revision)
    {
        using var key = Registry.LocalMachine.OpenSubKey(Parameters);
        revision = Pair(key).current;
        if (revision != Guid.Empty) {
            using var docs = key!.OpenSubKey(Documents);
            if (docs?.GetValue(revision.ToString("B")) is not string json)
                throw new InvalidDataException(Loc.T("MissingDoc"));
            var map = Keymap.Parse(json); map.Compile(); return map;
        }
        var model = new Keymap();
        static void Migrate(KeyboardProfile p, byte[] blob) {
            var rules = BlobSerializer.TryParse(blob, out var error) ?? throw new InvalidDataException(error);
            p.Rules.AddRange(rules.Select(r => new Binding {
                Key = r.Input.Code, Mode = (MappingMode)(int)r.Mode,
                Output = string.Join(" + ", r.Output.Select(k => k.Code)) }));
        }
        if (key?.GetValue(SystemState.Global) is byte[] b) Migrate(model.Global,b);
        else model.Global.Rules.Add(new Binding { Key="E0:38", Mode=MappingMode.Chord, Output="38 + 2A" });
        foreach (var value in key?.GetValueNames() ?? []) {
            if (!value.StartsWith("Device:", StringComparison.OrdinalIgnoreCase)) continue;
            var p = new KeyboardProfile { Name=value[7..], Devices=[value[7..]] };
            if (key!.GetValue(value) is byte[] device) Migrate(p,device);
            model.Keyboards.Add(p);
        }
        return model;
    }

    public static Keymap ReadFile(string path) {
        using var f = File.OpenRead(path);
        if (f.Length > 4 * 1024 * 1024) throw new InvalidDataException(Loc.T("BigProfile"));
        using var reader = new StreamReader(f);
        var set = Keymap.Parse(reader.ReadToEnd());
        set.Compile();
        return set;
    }

    public static void Write(string op, Guid expected, Keymap? map)
    {
        if (Boot == null) throw new InvalidOperationException(Loc.T("NeedDriver"));
        if (SystemState.IsElevated()) { Apply(op, expected, map); return; }
        string file = Path.GetTempFileName();
        try {
            if (map != null) File.WriteAllText(file, map.ToJson());
            var start = new ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=true, Verb="runas"};
            foreach (var a in new[] {"--generation",op,expected.ToString(),file}) start.ArgumentList.Add(a);
            using var child = Process.Start(start) ?? throw new InvalidOperationException(Loc.T("Elevation"));
            child.WaitForExit();
            if (child.ExitCode != 0) throw new InvalidOperationException(Loc.T("UpdateFailed"));
        } finally { File.Delete(file); }
    }

    public static void Apply(string op, Guid expected, Keymap? map)
    {
        if (Boot is not long boot) throw new InvalidOperationException(Loc.T("DriverStopped"));
        using var mutex = new Mutex(false, @"Global\KbdRAltProfileWriter");
        bool taken;
        try { taken=mutex.WaitOne(TimeSpan.FromSeconds(5)); } catch (AbandonedMutexException) { taken=true; }
        if (!taken) throw new IOException(Loc.T("Busy"));
        try {
            using var key = Registry.LocalMachine.OpenSubKey(Parameters,true) ?? throw new IOException(Loc.T("MissingParams"));
            var pair = Pair(key);
            if (pair.current != expected) throw new IOException(Loc.T("Conflict"));
            if (op == "rollback") {
                if (pair.previous == Guid.Empty && pair.current == Guid.Empty) throw new InvalidOperationException(Loc.T("NoRevision"));
                key.SetValue("ActiveGeneration",pair.previous.ToByteArray().Concat(pair.current.ToByteArray()).ToArray());
            } else if (op is "save" or "preview") {
                ArgumentNullException.ThrowIfNull(map);
                var data = map.Compile();
                Guid id = Guid.NewGuid();
                using var docs = key.CreateSubKey(Documents);
                docs.SetValue(id.ToString("B"),map.ToJson());
                key.SetValue("Blob:"+id.ToString("B"),data);
                if (op == "preview") {
                    byte[] descriptor = BitConverter.GetBytes(boot)
                        .Concat(BitConverter.GetBytes(DateTime.UtcNow.AddSeconds(15).ToFileTimeUtc()))
                        .Concat(id.ToByteArray()).ToArray();
                    key.SetValue("TrialGeneration", descriptor);
                } else key.SetValue("ActiveGeneration",id.ToByteArray().Concat(pair.current.ToByteArray()).ToArray());
            } else throw new ArgumentException(Loc.T("BadOperation"));
            if (op != "preview") key.DeleteValue("TrialGeneration",false);
            // Keep both confirmed revisions and the live trial. Interrupted staging is reclaimed on the next write.
            var keep = Pair(key);
            var trial = key.GetValue("TrialGeneration") as byte[];
            var trialId = trial is { Length:32 } ? new Guid(trial.AsSpan(16)) : Guid.Empty;
            using var archive = key.OpenSubKey(Documents,true);
            foreach (var value in key.GetValueNames()) {
                if (!value.StartsWith("Blob:",StringComparison.OrdinalIgnoreCase) || !Guid.TryParse(value[5..],out var id) ||
                    id == keep.current || id == keep.previous || id == trialId) continue;
                key.DeleteValue(value,false); archive?.DeleteValue(id.ToString("B"),false);
            }
        } finally { mutex.ReleaseMutex(); }
    }
}
