using System;
using System.Linq;
using Hkmp.Networking.Packet;
using HollowConnect;

internal static class TeammateWarpSequenceTests {
    internal static void Register(Action<string, Action> test) {
        void Check(bool value) { if (!value) throw new Exception("teammate warp sequence invariant"); }
        test("F3 sequence targets the only teammate in a two-player room", () => {
            var sequence = new TeammateWarpSequence(new Random(7));
            sequence.Prepare(new ushort[] { 42 });
            Check(sequence.Count == 1 && sequence.CurrentTarget == 42);
            Check(!sequence.Complete(41) && sequence.Count == 1);
            Check(sequence.Complete(42) && sequence.Count == 0);
            sequence.Prepare(new ushort[] { 42 });
            Check(sequence.Count == 1 && sequence.CurrentTarget == 42);
        });
        test("F3 sequence visits each teammate once and appends arrivals", () => {
            var sequence = new TeammateWarpSequence(new Random(11));
            sequence.Prepare(new ushort[] { 2, 3 });
            var round = sequence.Targets.ToArray();
            Check(round.Length == 2 && round.Distinct().Count() == 2 && round.Contains((ushort)2) && round.Contains((ushort)3));
            Check(sequence.Complete(round[0]));
            sequence.Prepare(new ushort[] { 3, 2, 4 });
            Check(sequence.Targets.SequenceEqual(new[] { round[1], (ushort)4 }));
            Check(sequence.Complete(round[1]) && sequence.Complete(4) && sequence.Count == 0);
            sequence.Prepare(new ushort[] { 2, 3, 4 });
            Check(sequence.Count == 3 && sequence.Targets.Distinct().Count() == 3);
        });
        test("F3 sequence removes departed teammates without skipping remaining targets", () => {
            var sequence = new TeammateWarpSequence(new Random(13));
            sequence.Prepare(new ushort[] { 2, 3, 4 });
            Check(sequence.Complete(sequence.CurrentTarget));
            var remaining = sequence.Targets.ToArray();
            var departed = remaining[0];
            sequence.Prepare(remaining.Skip(1));
            Check(sequence.Targets.SequenceEqual(remaining.Skip(1)) && !sequence.Targets.Contains(departed));
        });
        test("F3 explicit selection targets an available teammate", () => {
            var selected = CoopRuntime.TrySelectExplicitWarpTarget(3, true, new ushort[] { 2, 3, 4 }, out var target);
            Check(selected && target == 3);
        });
        test("F3 explicit selection requires an explicit choice", () => {
            var selected = CoopRuntime.TrySelectExplicitWarpTarget(3, false, new ushort[] { 2, 3, 4 }, out var target);
            Check(!selected && target == 0);
        });
        test("F3 explicit selection rejects an offline teammate", () => {
            var selected = CoopRuntime.TrySelectExplicitWarpTarget(9, true, new ushort[] { 2, 3, 4 }, out var target);
            Check(!selected && target == 0);
        });
        test("boss invite wire round-trip preserves reliable invite data", () => {
            var source = new Message {
                Kind = Kind.BossInvite, Id = 42, Name = "Watcher", Scene = "GG_Watcher", Key = "invite-key",
                BossSequence = "Boss Sequence Tier 3", BossLevel = 2, BossBindings = 15,
                BossStatueKey = "statueStateWatcher", Aux = 77, Serial = 1234
            };
            var packet = new Packet(); source.WriteData(packet);
            var target = new Message(); target.ReadData(new Packet(packet.ToArray()));
            Check(target.Kind == Kind.BossInvite && target.Id == source.Id && target.Name == source.Name &&
                target.Scene == source.Scene && target.Key == source.Key && target.BossSequence == source.BossSequence &&
                target.BossLevel == source.BossLevel && target.BossBindings == source.BossBindings &&
                target.BossStatueKey == source.BossStatueKey && target.Aux == source.Aux && target.Serial == source.Serial &&
                target.IsReliable);
        });
    }
}