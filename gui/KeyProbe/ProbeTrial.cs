// SPDX-License-Identifier: AGPL-3.0-or-later
namespace KbdRAlt.Config.KeyProbe;

internal sealed record ProbeSource(string Id, string Family, string? Collection = null);
internal sealed record Signal(ProbeSource Source, string Channel, string Code);
internal enum Edge { Down, Up, Notification }

internal sealed class Sample
{
    public required Signal Signal { get; init; }
    public int Presses { get; private set; }
    public int Repeats { get; private set; }
    public int Releases { get; private set; }
    public int Pairs { get; private set; }
    public int Notifications { get; private set; }
    public long LongestHoldMs { get; private set; }
    public bool StillDown => downAt.HasValue;
    private long? downAt;

    public void Observe(Edge edge, long ms)
    {
        switch (edge)
        {
            case Edge.Down when downAt.HasValue:
                Repeats++;
                break;
            case Edge.Down:
                Presses++;
                downAt = ms;
                break;
            case Edge.Up:
                Releases++;
                if (downAt is long start)
                {
                    Pairs++;
                    LongestHoldMs = Math.Max(LongestHoldMs, ms - start);
                    downAt = null;
                }
                break;
            default:
                Notifications++;
                break;
        }
    }
}

internal sealed class ProbeTrial
{
    private readonly Dictionary<Signal, Sample> samples = new();
    public IReadOnlyCollection<Sample> Samples => samples.Values;
    public bool Overflow { get; private set; }
    public ProbeSource? Reference { get; set; }

    public void Observe(Signal signal, Edge edge, long ms)
    {
        if (!samples.TryGetValue(signal, out var sample))
        {
            if (samples.Count >= 12) { Overflow = true; return; }
            sample = new Sample { Signal = signal };
            samples.Add(signal, sample);
        }
        sample.Observe(edge, ms);
    }

    public string SourceMatch(ProbeSource source) =>
        Reference is null || source.Id == "unknown" || source.Id == "ghelper" ? "unknown" :
        source.Id == Reference.Id ? "same" : "different";

    // Only a single attributable scan code with a complete, sustained edge pair
    // is a possible held-layer input. Raw Input alone cannot prove suppression.
    public string Verdict(bool interrupted)
    {
        if (interrupted) return "interrupted";
        if (Overflow) return "multiple-signals";
        if (Samples.Count == 0) return "not-observed";
        var keys = Samples.Where(s => s.Signal.Channel == "keyboard").ToArray();
        if (keys.Length > 1) return "multiple-signals";
        if (keys.Length == 0) return "hid-or-notification";
        var key = keys[0];
        var code = key.Signal.Code;
        var hex = code.StartsWith("E0:", StringComparison.Ordinal) ? code[3..] : code;
        if (key.Signal.Source.Id == "unknown" || hex.Length != 2 ||
            !byte.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var make) || make is 0 or 0xff)
            return "unsupported-scan";
        if (key.Pairs != 1 || key.Presses != 1 || key.Releases != 1 || key.StillDown)
            return "incomplete-or-repeated";
        if (Samples.Count > 1) return "multiple-signals";
        if (key.LongestHoldMs < 400) return "short-pair";
        return SourceMatch(key.Signal.Source) switch {
            "same" => "same-keyboard-candidate",
            "different" => "other-collection",
            _ => "scan-pair-candidate"
        };
    }
}
