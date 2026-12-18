// SPDX-License-Identifier: AGPL-3.0-or-later
using KbdRAlt.Config.KeyProbe;

int checks = 0;
void Check(string name, bool passed)
{
    if (!passed) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
    checks++;
}
var a = new ProbeSource("device-1", "keyboard");
var b = new ProbeSource("device-2", "keyboard");
var key = new Signal(a, "keyboard", "E0:20");
ProbeTrial Hold(Signal signal, long duration = 1000, ProbeSource? reference = null)
{
    var trial = new ProbeTrial { Reference = reference };
    trial.Observe(signal, Edge.Down, 0);
    trial.Observe(signal, Edge.Up, duration);
    return trial;
}

Check("no observation", new ProbeTrial().Verdict(false) == "not-observed");
var same = Hold(key, reference: a);
Check("matched keyboard", same.Verdict(false) == "same-keyboard-candidate");
Check("interrupted overrides evidence", same.Verdict(true) == "interrupted");
Check("other keyboard with same model", Hold(key, reference: b).Verdict(false) == "other-collection");
Check("no reference", Hold(key).Verdict(false) == "scan-pair-candidate");
Check("short pulse", Hold(key, 12, a).Verdict(false) == "short-pair");
foreach (var invalid in new[] { "00", "E0:00", "FF", "E0:FF", "100", "E1:45" })
    Check("unsupported scan " + invalid, Hold(key with { Code = invalid }).Verdict(false) == "unsupported-scan");
Check("unknown input device", Hold(key with { Source = new("unknown","unknown") }).Verdict(false) == "unsupported-scan");
var repeats = new ProbeTrial();
repeats.Observe(key, Edge.Down, 20);
repeats.Observe(key, Edge.Down, 500);
Check("held without release", repeats.Verdict(false) == "incomplete-or-repeated");
repeats.Observe(key, Edge.Up, 1020);
var metrics = repeats.Samples.Single();
Check("typematic is not a second press", metrics.Presses == 1 && metrics.Repeats == 1 && metrics.Pairs == 1 && metrics.LongestHoldMs == 1000 && !metrics.StillDown);
repeats.Observe(key, Edge.Down, 1200);
repeats.Observe(key, Edge.Up, 1800);
Check("two taps are inconclusive", repeats.Verdict(false) == "incomplete-or-repeated");
var hid = new Signal(b, "hid-usage", "000C:00EA");
var consumer = Hold(hid, reference: a);
Check("consumer edges are not keyboard scan codes", consumer.Verdict(false) == "hid-or-notification" && consumer.Samples.Single().Pairs == 1);
same.Observe(hid, Edge.Down, 20);
Check("parallel HID and keyboard signals", same.Verdict(false) == "multiple-signals");
var many = new ProbeTrial();
for (int i = 0; i < 13; i++) many.Observe(key with { Code = i.ToString("X2") }, Edge.Down, i);
Check("bounded samples", many.Samples.Count == 12 && many.Overflow && many.Verdict(false) == "multiple-signals");
Check("device family removes instance", RawProbe.Family(@"\\?\HID#VID_0B05&PID_1234&COL01#private-serial#{guid}") == @"HID\VID_0B05&PID_1234&COL01");
Check("unknown path stays private", RawProbe.Family(@"C:\Users\secret") == "unidentified");

string path = Path.GetTempFileName();
Check("Shift make and break", RawProbe.KeyboardEdge([0x2a,0,0,0,0,0,0x10,0]) == ("2A",Edge.Down) &&
    RawProbe.KeyboardEdge([0x2a,0,1,0,0,0,0x10,0]) == ("2A",Edge.Up));
Check("extended media release", RawProbe.KeyboardEdge([0x20,0,3,0,0,0,0xad,0]) == ("E0:20",Edge.Up));
Check("E1 is kept distinct", RawProbe.KeyboardEdge([0x45,0,4,0,0,0,0x13,0]) == ("E1:45",Edge.Down));
Check("truncated, overrun and fake keyboard reports", RawProbe.KeyboardEdge([1,0]) == null &&
    RawProbe.KeyboardEdge([0xff,0,0,0,0,0,0x10,0]) == null && RawProbe.KeyboardEdge([0x2a,0,0,0,0,0,0xff,0]) == null);
Check("ASUS button notifications", RawProbe.AsusButton([0x5a,56,0]) == 56 && RawProbe.AsusButton([0x5a,124]) == 124);
Check("ASUS idle and unrelated reports skipped", RawProbe.AsusButton([0x5a,0]) == null &&
    RawProbe.AsusButton([0x5a,236]) == null && RawProbe.AsusButton([0x5b,56]) == null && RawProbe.AsusButton([]) == null);
try
{
    File.WriteAllText(path, "history: Key: 90\nold partial: Ke");
    using var tail = new GHelperTail(path);
    var log = new ProbeTrial();
    void Feed() => tail.Poll((s, e) => log.Observe(s, e, 0));
    File.AppendAllText(path, "y: 91\nnoise\nnow: Key: 124\nnow: WMI ");
    Feed();
    Check("ignores history, noise and unfinished lines", log.Samples.Single().Signal is { Channel: "ghelper-hid", Code: "0x7C" });
    File.AppendAllText(path, "event 56\r\n");
    Feed();
    Check("notification only and partial WMI line decoded", log.Verdict(false) == "hid-or-notification" && log.Samples.Any(s =>
        s.Signal is { Channel: "ghelper-wmi", Code: "0x38" } && s.Notifications == 1 && s.Pairs == 0));
}
finally { File.Delete(path); }
M4Tests.Run(Check);
Console.WriteLine($"{checks} checks passed.");
