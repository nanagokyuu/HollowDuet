using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Modding;
using UnityEngine;

namespace Hkmp.Game.Client.Entity;

// ROAR ENTER/EXIT are ordered state, even though ordinary reliable FSM
// actions may arrive out of order. Carry the current value in the existing
// revision-filtered bool snapshots instead of replaying those two impulses.
internal sealed class BossRoarLock {
    private const string Variable = "HollowConnect Roar Active";
    private const string FinishedVariable = "HollowConnect Roar Finished";
    private readonly Entity entity;
    private readonly uint visit;
    private readonly List<Binding> bindings = new();
    private readonly Action<int, FsmBool> publish;
    private PlayMakerFSM lockedHero;
    private bool applied;
    private bool releasedAfterFinish;
    private sealed class Binding {
        internal int Index;
        internal PlayMakerFSM Host, Client;
        internal FsmBool Native, Replica;
        internal FsmBool FinishedNative, FinishedReplica;
        internal FsmGameObject Emitter;
        internal GameObject EndedEmitter;
        internal GameObject Bow;
        internal HashSet<string> RoarStates;
        internal readonly Dictionary<FsmStateAction, bool> Cues = new();
    }

    internal BossRoarLock(Entity entity, IList<PlayMakerFSM> host, IList<PlayMakerFSM> client, Action<int, FsmBool> publish) {
        this.entity = entity; this.publish = publish; visit = CoopContext.LocalVisit;
        if (!BossDefeatSignals.IsBoss(entity.Type)) return;
        for (var i = 0; i < host.Count && i < client.Count; i++) {
            if (host[i] == null || client[i] == null) continue;
            var cues = new Dictionary<FsmStateAction, bool>();
            var roarStates = new HashSet<string>();
            foreach (var state in host[i].FsmStates)
                foreach (var action in state.Actions)
                    if (TryGetCue(action, out var active)) {
                        cues[action] = active;
                        roarStates.Add(state.Name);
                    }
            if (!cues.Values.Any(active => active) || !cues.Values.Any(active => !active) ||
                host[i].FsmVariables.BoolVariables.Length >= byte.MaxValue - 2 ||
                client[i].FsmVariables.BoolVariables.Length >= byte.MaxValue - 2) continue;
            FsmBool Append(PlayMakerFSM fsm, string name = Variable) {
                var value = fsm.FsmVariables.FindFsmBool(name);
                if (value != null) return value;
                value = new FsmBool { Name = name };
                fsm.FsmVariables.BoolVariables = fsm.FsmVariables.BoolVariables.Concat(new[] { value }).ToArray();
                return value;
            }
            // Append in the same order on both layouts so snapshot indices stay aligned.
            var native = Append(host[i]);
            var finishedNative = Append(host[i], FinishedVariable);
            var replica = Append(client[i]);
            var finishedReplica = Append(client[i], FinishedVariable);
            var binding = new Binding {
                Index = i, Host = host[i], Client = client[i], Native = native, Replica = replica,
                FinishedNative = finishedNative, FinishedReplica = finishedReplica, RoarStates = roarStates
            };
            // Grimm's wave emitter is a separate scene object, outside both
            // entity subtrees. Its END impulse can precede CreateObject (or
            // reach a state without an END transition), leaving the waves at
            // the bow position. Retain a completed receipt in the existing
            // ordered bool snapshots so late creation can still be cleaned up.
            if (entity.Type == EntityType.Grimm) {
                binding.Emitter = client[i].FsmStates.Where(s => s.Name == "Roar").SelectMany(s => s.Actions).OfType<CreateObject>()
                    .FirstOrDefault(a => a.gameObject.Value != null && a.gameObject.Value.name == "Roar Wave Emitter")?.storeObject;
                var hideBow = client[i].FsmStates.Where(s => s.Name == "GG Cancel Bow").SelectMany(s => s.Actions).OfType<ActivateGameObject>()
                    .FirstOrDefault(a => !a.activate.Value && client[i].Fsm.GetOwnerDefaultTarget(a.gameObject)?.name == "Grimm Bow");
                if (hideBow != null) binding.Bow = client[i].Fsm.GetOwnerDefaultTarget(hideBow.gameObject);
            }
            foreach (var cue in cues) binding.Cues[cue.Key] = cue.Value;
            bindings.Add(binding);
        }
    }

    private static bool TryGetCue(FsmStateAction action, out bool active) {
        active = false;
        if (action == null || !action.Enabled) return false;
        FsmEventTarget target;
        string signal;
        float delay;
        switch (action) {
            case SendEventByName send:
                target = send.eventTarget; signal = send.sendEvent.Value; delay = send.delay.Value; break;
            case SendEventByNameV2 send:
                target = send.eventTarget; signal = send.sendEvent.Value; delay = send.delay.Value; break;
            default: return false;
        }
        if (delay >= .001f || target == null || signal != "ROAR ENTER" && signal != "ROAR EXIT" ||
            target.target != FsmEventTarget.EventTarget.GameObject &&
            target.target != FsmEventTarget.EventTarget.GameObjectFSM &&
            target.target != FsmEventTarget.EventTarget.BroadcastAll) return false;
        active = signal == "ROAR ENTER";
        return true;
    }

    internal bool Handles(HutongGames.PlayMaker.Fsm sender, string signal, FsmState state = null) =>
        bindings.Any(b => ReferenceEquals(b.Client.Fsm, sender) && (signal == "ROAR ENTER" || signal == "ROAR EXIT" ||
            signal == "END" && state?.Name == "Roar End" && b.Emitter != null));

    internal void ActionEntered(FsmStateAction action) {
        foreach (var binding in bindings) {
            if (!binding.Cues.TryGetValue(action, out var active)) continue;
            Set(binding, active);
            // Native actions already affected the authority's own hero. Keep
            // ownership only when this roar actually acquired its native FSM.
            if (active) { applied = true; RememberLock(); }
            else Release();
        }
    }
    internal void StateEntered(FsmState state) {
        foreach (var binding in bindings) {
            if (!binding.Native.Value || !ReferenceEquals(state.Fsm, binding.Host.Fsm)) continue;
            if (binding.RoarStates.Contains(state.Name) || entity.Type == EntityType.TheCollector && state.Name == "Music") continue;
            // Death or another native interruption can skip the roar exit cue.
            Set(binding, false); Release();
        }
    }
    private void Set(Binding binding, bool active) {
        if (binding.Native.Value == active) return;
        binding.FinishedNative.Value = !active;
        publish(binding.Index, binding.FinishedNative);
        binding.Native.Value = active; publish(binding.Index, binding.Native);
    }
    private static void FinishEmitter(Binding binding) {
        var emitter = binding.Emitter?.Value;
        if (emitter == null || emitter == binding.EndedEmitter || !emitter.activeInHierarchy) return;
        var fsm = emitter.LocateMyFSM("emitter");
        if (fsm == null || !fsm.Fsm.Started) return;
        if (fsm.ActiveStateName == "End" || fsm.ActiveStateName == "Destroy") { binding.EndedEmitter = emitter; return; }
        // Finish Lines has no END transition. Wait for its native completion
        // rather than losing the event or forcing a gameplay/FSM state.
        if (fsm.Fsm.ActiveState == null || !fsm.Fsm.ActiveState.Transitions.Any(t => t.EventName == "END")) return;
        fsm.SendEvent("END");
        if (fsm.ActiveStateName == "End" || fsm.ActiveStateName == "Destroy") binding.EndedEmitter = emitter;
    }
    internal void Tick() {
        if (bindings.Count == 0 || CoopContext.LocalVisit != visit) return;
        foreach (var binding in bindings)
            if (!binding.Replica.Value && binding.FinishedReplica?.Value == true) FinishEmitter(binding);
        if (entity.IsNativeAuthority) {
            if (entity.Object.Host != null && entity.Object.Host.activeInHierarchy) return;
            foreach (var binding in bindings) Set(binding, false);
            if (applied) Release();
            return;
        }
        // Godhome uses a separate Mecanim bow model, also outside the entity
        // subtree. Early damage can skip its transient hide action on the
        // replica; a running or completed roar proves the bow is already over.
        foreach (var binding in bindings)
            if ((binding.Replica.Value || binding.FinishedReplica?.Value == true) && binding.Bow != null && binding.Bow.activeSelf)
                binding.Bow.SetActive(false);
        var active = entity.Object.Client != null && entity.Object.Client.activeInHierarchy && bindings.Any(b => b.Replica.Value);
        if (!active) {
            var finished = bindings.Any(b => b.FinishedReplica?.Value == true);
            if (applied || finished && !releasedAfterFinish) {
                releasedAfterFinish = finished;
                Release();
            }
            return;
        }
        releasedAfterFinish = false;
        if (applied) return;
        if (CoopContext.IsHornetActive?.Invoke() == true) {
            if (CoopContext.SendLocalHeroRoarEvent == null) return;
            CoopContext.SendLocalHeroRoarEvent.Invoke(true);
            applied = true;
            return;
        }
        var hero = HeroController.instance;
        if (hero == null || !hero.isHeroInPosition) return;
        var roar = hero.gameObject.LocateMyFSM("Roar Lock");
        if (roar == null) return;
        roar.SendEvent("ROAR ENTER");
        applied = true;
        RememberLock();
    }
    private void RememberLock() {
        var roar = HeroController.instance?.gameObject.LocateMyFSM("Roar Lock");
        if (roar != null && (roar.ActiveStateName == "Lock Grounded" || roar.ActiveStateName == "Lock Air")) lockedHero = roar;
    }
    internal void Release() {
        applied = false;
        var roar = lockedHero; lockedHero = null;
        if (CoopContext.LocalVisit != visit) return;
        var hero = HeroController.instance;
        if (hero != null) {
            if (roar == null || roar.gameObject != hero.gameObject) roar = hero.gameObject.LocateMyFSM("Roar Lock");
            if (roar != null && (roar.ActiveStateName == "Lock Grounded" || roar.ActiveStateName == "Lock Air"))
                roar.SendEvent("ROAR EXIT");
        }
        CoopContext.SendLocalHeroRoarEvent?.Invoke(false);
    }
}
