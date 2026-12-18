// SPDX-License-Identifier: AGPL-3.0-or-later
using KbdRAlt.Config.KeyProbe;

internal static class M4Tests
{
    internal static void Run(Action<string, bool> check)
    {
        static M4ReleaseTrial Series(Action<M4ReleaseTrial, M4Round> onPress, Action<M4ReleaseTrial, M4Round> onRelease,
            Action<M4ReleaseTrial>? baseline = null)
        {
            var trial = new M4ReleaseTrial();
            baseline?.Invoke(trial);
            trial.Advance(trial.DueMs);
            while (trial.Phase != M4Phase.Done)
            {
                var round = trial.Rounds[^1];
                onPress(trial, round);
                trial.Advance(trial.DueMs);
                onRelease(trial, round);
                trial.Advance(trial.DueMs);
            }
            return trial;
        }
        static void Press(M4ReleaseTrial t, M4Round r) => t.Receive(r.PressCueMs + 160, new byte[] { 0x5a, 56 }, 2);
        static void Release(M4ReleaseTrial t, M4Round r) => t.Receive(r.ReleaseCueMs!.Value + 170, new byte[] { 0x5a, 0 }, 2);
        var clean = Series(Press, Release);
        var good = clean.Evaluate();
        check("M4 positive: release tracks the short and long cues", good is { Status: "release-candidate", PressCodeAtEveryPress: true } &&
            good.Candidates.Contains("report 5A00"));
        check("four complete rounds and a baseline", clean.Rounds.Select(r => r.RequestedMs).SequenceEqual(new[]{1000,3000,3000,1000}) &&
            clean.Rounds.All(r => r.EndMs > r.ReleaseCueMs && r.ReleaseCueMs-r.PressCueMs==r.RequestedMs) && clean.FinishedMs == 17000);
        var contact = Series(Press, (t,r) => {Release(t,r);t.MarkRelease(r.ReleaseCueMs!.Value+180);t.MarkRelease(r.ReleaseCueMs.Value+620);});
        check("single independent mouse mark per round", contact.Evaluate().Status=="release-candidate" &&
            contact.Rounds.All(r=>r.MouseMarkerMs-r.ReleaseCueMs==180));
        var notifyOnly = Series(Press, (_,_)=>{});
        check("notification alone never supplies a release", notifyOnly.Evaluate() is { Status:"no-repeatable-release", PressCodeAtEveryPress:true });
        var reset = Series((t,r)=>{Press(t,r); t.Receive(r.PressCueMs+190,new byte[]{0x5a,0},2);}, (_,_)=>{});
        check("immediate neutral while held is not a release",reset.Evaluate().Status=="no-repeatable-release");
        var releaseOnly = Series((_,_)=>{},(t,r)=>t.Receive(r.ReleaseCueMs!.Value+180,new byte[]{0x5a,56},2));
        check("a first code on release doesn't imply physical down", releaseOnly.Evaluate() is {Status:"release-candidate",PressCodeAtEveryPress:false});
        var noCode = Series((_,_)=>{},Release);
        check("missing M4 anchor per trial",noCode.Evaluate().Status=="missing-m4");
        var missingOne = Series(Press,(t,r)=>{if(r.Number!=3)Release(t,r);});
        check("three of four releases are insufficient", missingOne.Evaluate().Status=="no-repeatable-release");
        var otherId=Series(Press,(t,r)=>t.Receive(r.ReleaseCueMs!.Value+200,new byte[]{0x61,0x34},2));
        check("alternate report ID is preserved",otherId.Evaluate().Candidates.Contains("report 6134"));
        var changing=Series((t,r)=>t.Receive(r.PressCueMs+130,new byte[]{0x5a,56,1,(byte)r.Number},4),
            (t,r)=>t.Receive(r.ReleaseCueMs!.Value+150,new byte[]{0x5a,56,0,(byte)(r.Number+10)},4));
        check("a release bit survives a changing unrelated counter",changing.Evaluate().Candidates.Contains("report 0x5A, byte 2, bit 0 -> 0"));
        var idle=Series(Press,(t,r)=>t.Receive(r.ReleaseCueMs!.Value+200,new byte[]{0x61,4},2),
            t=>t.Receive(60,new byte[]{0x61,4},2));
        check("periodic packet also present at idle is excluded",idle.Evaluate().Status=="no-repeatable-release");
        var late=Series(Press,(t,r)=>{Release(t,r);t.MarkRelease(r.ReleaseCueMs!.Value+800);});
        check("mouse mark rejects a transition far from the physical gesture",late.Evaluate().Status=="no-repeatable-release");
        var off=Series((t,r)=>{Press(t,r);t.MarkRelease(r.PressCueMs+100);},Release);
        check("off-cue gesture is inconclusive",off.Evaluate().Status=="marker-off-cue");
        var batches=new M4ReleaseTrial();
        batches.Receive(10,new byte[]{0x5a,0,0x5a,236,0x5a,56},2);
        check("RAWHID grouping and untouched bytes",batches.Frames.Select(f=>f.Hex).SequenceEqual(new[]{"5A00","5AEC","5A38"}) &&
            batches.Frames.Select(f=>f.Index).SequenceEqual(new[]{0,1,2}) && batches.Frames.All(f=>f.Ms==10&&f.Batch==1));
        batches.Stop("focus-lost",11);batches.Receive(12,new byte[]{0x5a,0},2);
        check("loss of focus freezes partial capture",batches.Evaluate().Status=="focus-lost"&&batches.Frames.Count==3);
        var skew=new M4ReleaseTrial();skew.Advance(3200);
        check("late prompt invalidates timings",skew.Evaluate().Status=="timing-gap");
        var limit=new M4ReleaseTrial();limit.Receive(30,new byte[4100],2);
        check("capture overflow is explicit and batch stays atomic",limit.Evaluate().Status=="capture-limit"&&limit.Frames.Count==0);
        var malformed=new M4ReleaseTrial();malformed.Receive(1,new byte[3],2);
        check("malformed capture cannot give a verdict",malformed.Evaluate().Status=="read-error");
    }
}
