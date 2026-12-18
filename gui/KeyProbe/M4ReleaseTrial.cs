// SPDX-License-Identifier: AGPL-3.0-or-later
namespace KbdRAlt.Config.KeyProbe;

internal enum M4Phase { Baseline, Hold, Release, Done }
internal sealed record M4Frame(long Ms, int Batch, int Index, int Round, M4Phase Phase, byte ReportId, string Hex);
internal sealed record M4Round(int Number, int RequestedMs, long PressCueMs)
{
    public long? ReleaseCueMs { get; set; }
    public long? MouseMarkerMs { get; set; }
    public long? EndMs { get; set; }
}
internal sealed record M4Result(string Status, bool PressCodeAtEveryPress, IReadOnlyList<string> Candidates);

internal sealed class M4ReleaseTrial
{
    private static readonly int[] Holds = [1000, 3000, 3000, 1000];
    private const int BaselineMs = 2200, AfterReleaseMs = 1700;
    private const int MaxReports = 2048, MaxBytes = 256 * 1024;
    public M4Phase Phase { get; private set; } = M4Phase.Baseline;
    public long DueMs { get; private set; } = BaselineMs;
    public long? FinishedMs { get; private set; }
    public string? StopReason { get; private set; }
    public List<M4Frame> Frames { get; } = new();
    public List<M4Round> Rounds { get; } = new();
    private int batch, byteCount;

    // Cues are issued by the foreground UI, independently of any observed ASUS code.
    // This also permits a device which emits its only event on release.
    public void Advance(long ms)
    {
        if (Phase == M4Phase.Done || ms < DueMs) return;
        if (ms > DueMs + 400) { Stop("timing-gap", ms); return; }
        if (Phase == M4Phase.Hold)
        {
            Rounds[^1].ReleaseCueMs = ms;
            Phase = M4Phase.Release;
            DueMs = ms + AfterReleaseMs;
            return;
        }
        if (Phase == M4Phase.Release)
        {
            Rounds[^1].EndMs = ms;
            if (Rounds.Count == Holds.Length) { Stop("complete", ms); return; }
        }
        int hold = Holds[Rounds.Count];
        Rounds.Add(new M4Round(Rounds.Count + 1, hold, ms));
        Phase = M4Phase.Hold;
        DueMs = ms + hold;
    }

    public void MarkRelease(long ms)
    {
        if (Phase is M4Phase.Hold or M4Phase.Release) Rounds[^1].MouseMarkerMs ??= ms;
    }

    public void Stop(string reason, long ms)
    {
        if (Phase == M4Phase.Done) return;
        StopReason = reason;
        FinishedMs = ms;
        Phase = M4Phase.Done;
    }

    public void Receive(long ms, ReadOnlyMemory<byte> bytes, int width)
    {
        if (Phase == M4Phase.Done) return;
        if (ms > DueMs + 400) { Stop("timing-gap", ms); return; }
        if (width <= 0 || bytes.Length == 0 || bytes.Length % width != 0) { Stop("read-error", ms); return; }
        int count = bytes.Length / width;
        if (count > MaxReports - Frames.Count || bytes.Length > MaxBytes - byteCount)
        { Stop("capture-limit", ms); return; }
        byteCount += bytes.Length;
        batch++;
        for (int i = 0; i < count; i++)
        {
            var report = bytes.Span.Slice(i * width, width);
            Frames.Add(new M4Frame(ms, batch, i, Rounds.Count, Phase, report[0], Convert.ToHexString(report)));
        }
    }

    // An exact packet covers a one-shot event even with no earlier state for its
    // report ID. Directional bit changes cover releases with an unrelated counter.
    private readonly record struct Feature(string? Packet, byte Id, int Offset, int Bit, bool Set)
    {
        public string Label() => Packet != null ? $"report {Packet}" :
            $"report 0x{Id:X2}, byte {Offset}, bit {Bit} -> {(Set ? 1 : 0)}";
    }
    private IEnumerable<(M4Frame Frame, Feature Feature)> Features()
    {
        var last = new Dictionary<byte, byte[]>();
        foreach (var frame in Frames)
        {
            yield return (frame, new Feature(frame.Hex, frame.ReportId, 0, 0, false));
            var current = Convert.FromHexString(frame.Hex);
            if (last.TryGetValue(frame.ReportId, out var prior) && prior.Length == current.Length)
            {
                for (int i = 1; i < current.Length; i++)
                {
                    int changed = current[i] ^ prior[i];
                    if (changed == 0) continue;
                    for (int bit = 0; bit < 8; bit++)
                        if ((changed & (1 << bit)) != 0)
                            yield return (frame, new Feature(null, frame.ReportId, i, bit, (current[i] & (1 << bit)) != 0));
                }
            }
            last[frame.ReportId] = current;
        }
    }

    private bool NearRelease(M4Frame f)
    {
        if (f.Round == 0) return false;
        var round = Rounds[f.Round - 1];
        long dt = f.Ms - round.ReleaseCueMs!.Value;
        return dt is >= -100 and <= 850 &&
            (round.MouseMarkerMs is not long mark || Math.Abs(f.Ms - mark) <= 300);
    }

    public M4Result Evaluate()
    {
        if (StopReason != "complete") return new(StopReason ?? "in-progress", false, []);
        var presses = Frames.Where(f => f.Round > 0 && f.Hex.StartsWith("5A38", StringComparison.Ordinal)).ToArray();
        bool pressAligned = Rounds.All(r => presses.Any(f => f.Round == r.Number && f.Ms - r.PressCueMs is >= 0 and <= 700));
        if (Rounds.Any(r => r.MouseMarkerMs is long m && Math.Abs(m - r.ReleaseCueMs!.Value) > 850))
            return new("marker-off-cue", pressAligned, []);
        if (Rounds.Any(r => !presses.Any(f => f.Round == r.Number))) return new("missing-m4", pressAligned, []);

        // A release candidate must occur once in every release window, and never
        // in the baseline, during the rest of a hold or in the inter-trial pauses.
        var counts = new Dictionary<Feature, int>();
        foreach (var (frame, feature) in Features())
            if (frame.Round == 1 && NearRelease(frame)) counts.TryAdd(feature, 0);
        foreach (var (frame, feature) in Features())
        {
            if (!counts.TryGetValue(feature, out int mask)) continue;
            int bit = frame.Round > 0 ? 1 << (frame.Round - 1) : 0;
            if (!NearRelease(frame) || (mask & bit) != 0) counts.Remove(feature);
            else counts[feature] = mask | bit;
        }
        int all = (1 << Rounds.Count) - 1;
        var candidates = counts.Where(kv => kv.Value == all).Take(8).Select(kv => kv.Key.Label()).ToArray();
        return new(candidates.Length > 0 ? "release-candidate" : "no-repeatable-release", pressAligned, candidates);
    }
}
