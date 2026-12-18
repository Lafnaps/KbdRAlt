// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace KbdRAlt.Config.KeyProbe;

// Optional corroboration for ASUS models where the vendor collection is owned
// by G-Helper. Its notifications are never reported as physical key edges.
internal sealed class GHelperTail : IDisposable
{
    public static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GHelper", "log.txt");
    private static readonly Regex EventLine = new(@"(?:^|: )(?<kind>Key: |WMI event )(?<id>\d{1,5})\s*$",
        RegexOptions.CultureInvariant);
    private readonly FileStream stream;
    private string remainder = "";
    private bool skipPartial;

    public GHelperTail(string path)
    {
        stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 0)
        {
            stream.Seek(-1, SeekOrigin.End);
            skipPartial = stream.ReadByte() != '\n';
        }
        stream.Seek(0, SeekOrigin.End);
    }

    public void Poll(Action<Signal, Edge> observe)
    {
        long available = stream.Length - stream.Position;
        if (available < 0 || available > 16384)
            throw new IOException("G-Helper log rotated or advanced too fast.");
        if (available == 0) return;
        var bytes = new byte[available];
        int read = stream.Read(bytes, 0, bytes.Length);
        var parts = (remainder + Encoding.ASCII.GetString(bytes, 0, read)).Split('\n');
        remainder = parts[^1];
        if (remainder.Length > 4096) throw new IOException("Incomplete G-Helper log line.");
        foreach (string line in parts[..^1])
        {
            if (skipPartial) { skipPartial = false; continue; }
            var match = EventLine.Match(line);
            if (!match.Success || !ushort.TryParse(match.Groups["id"].Value, CultureInfo.InvariantCulture, out var id) || id == 0) continue;
            var channel = match.Groups["kind"].Value.StartsWith("WMI") ? "ghelper-wmi" : "ghelper-hid";
            observe(new Signal(new ProbeSource("ghelper", "ASUS"), channel, $"0x{id:X2}"), Edge.Notification);
        }
    }

    public void Dispose() => stream.Dispose();
}
