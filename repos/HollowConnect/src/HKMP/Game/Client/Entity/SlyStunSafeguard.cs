using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Entity;

/// <summary>
/// Repairs vanilla Great Nailsage Sly (<c>GG_Sly</c>) PlayMakerFSM bugs where
/// <c>Control</c> sends <c>STUN CONTROL STOP</c> / <c>STUN CONTROL START</c> with
/// <see cref="FsmEventTarget.EventTarget.Self"/> instead of
/// <see cref="FsmEventTarget.EventTarget.GameObject"/>, preventing the sibling
/// <c>Stun Control</c> FSM from pausing during stagger. Also guards authority
/// <c>Stun Reset</c> / <c>Stun Launch</c> transitions so Sly can never launch
/// colliderless or invisible if stagger is re-entered.
/// </summary>
internal static class SlyStunSafeguard {
    internal const string ControlFsmName = "Control";
    internal const string StunControlFsmName = "Stun Control";
    internal const string StunResetStateName = "Stun Reset";
    internal const string StunLaunchStateName = "Stun Launch";
    internal const string StunControlStopEvent = "STUN CONTROL STOP";
    internal const string StunControlStartEvent = "STUN CONTROL START";
    internal const string StunControlStopStateName = "Stop";

    internal static bool IsStunControlEvent(string eventName) =>
        eventName == StunControlStopEvent || eventName == StunControlStartEvent;

    internal static bool TryRepairStunControlAction(SendEventByName action) {
        if (action == null || !action.Enabled || action.sendEvent == null || !IsStunControlEvent(action.sendEvent.Value)) {
            return false;
        }

        if (action.eventTarget == null) {
            action.eventTarget = new FsmEventTarget {
                target = FsmEventTarget.EventTarget.GameObject,
                gameObject = new FsmOwnerDefault { OwnerOption = OwnerDefaultOption.UseOwner },
                sendToChildren = new FsmBool { Value = false },
                excludeSelf = new FsmBool { Value = false }
            };
            return true;
        }

        if (action.eventTarget.target != FsmEventTarget.EventTarget.Self) {
            return false;
        }

        action.eventTarget.target = FsmEventTarget.EventTarget.GameObject;
        if (action.eventTarget.gameObject == null) {
            action.eventTarget.gameObject = new FsmOwnerDefault { OwnerOption = OwnerDefaultOption.UseOwner };
        } else {
            action.eventTarget.gameObject.OwnerOption = OwnerDefaultOption.UseOwner;
        }

        if (action.eventTarget.sendToChildren == null) {
            action.eventTarget.sendToChildren = new FsmBool { Value = false };
        } else {
            action.eventTarget.sendToChildren.Value = false;
        }

        if (action.eventTarget.excludeSelf == null) {
            action.eventTarget.excludeSelf = new FsmBool { Value = false };
        } else {
            action.eventTarget.excludeSelf.Value = false;
        }

        return true;
    }

    internal static int RepairActions(FsmStateAction[] actions) {
        if (actions == null) return 0;
        var repaired = 0;
        for (var i = 0; i < actions.Length; i++) {
            if (actions[i] is SendEventByName send && TryRepairStunControlAction(send)) {
                repaired++;
            }
        }

        return repaired;
    }

    internal static int RepairControlFsmStates(FsmState[] states) {
        if (states == null) return 0;
        var repaired = 0;
        for (var i = 0; i < states.Length; i++) {
            repaired += RepairActions(states[i]?.Actions);
        }

        return repaired;
    }

    internal static bool ShouldRestoreStunResetComponents(
        EntityType type,
        string fsmName,
        string stateName,
        bool isDead
    ) => type == EntityType.Sly && !isDead && fsmName == ControlFsmName && stateName == StunResetStateName;

    internal static bool ShouldForceStopStunControl(
        EntityType type,
        string fsmName,
        string stateName,
        bool isDead,
        string stunControlActiveState
    ) => type == EntityType.Sly && !isDead && fsmName == ControlFsmName && stateName == StunLaunchStateName &&
         stunControlActiveState != StunControlStopStateName;

    internal static void Repair(EntityType type, IList<PlayMakerFSM> hostFsms) {
        if (type != EntityType.Sly || hostFsms == null) return;
        for (var i = 0; i < hostFsms.Count; i++) {
            var fsm = hostFsms[i];
            if (fsm == null || fsm.FsmName != ControlFsmName) continue;
            var repaired = RepairControlFsmStates(fsm.FsmStates);
            if (repaired > 0) {
                Logger.Debug($"Repaired {repaired} Sly Control stun-control event target(s) on '{fsm.gameObject.name}'");
            }
        }
    }

    internal static void StateEntered(Entity entity, FsmState state, IList<PlayMakerFSM> hostFsms) {
        if (entity == null || entity.Type != EntityType.Sly || state?.Fsm == null || entity.Object.Host == null) {
            return;
        }

        var fsmName = state.Fsm.Name;
        var stateName = state.Name;
        if (fsmName != ControlFsmName || (stateName != StunResetStateName && stateName != StunLaunchStateName)) {
            return;
        }

        var host = entity.Object.Host;
        var hm = host.GetComponent<HealthManager>();
        var isDead = hm != null && hm.isDead;

        if (ShouldRestoreStunResetComponents(entity.Type, fsmName, stateName, isDead)) {
            var box = host.GetComponent<BoxCollider2D>();
            if (box != null && !box.enabled) {
                Logger.Debug($"Restoring disabled BoxCollider2D on '{host.name}' during Sly {StunResetStateName}");
                box.enabled = true;
            }

            var mesh = host.GetComponent<MeshRenderer>();
            if (mesh != null && !mesh.enabled) {
                Logger.Debug($"Restoring disabled MeshRenderer on '{host.name}' during Sly {StunResetStateName}");
                mesh.enabled = true;
            }
        }

        if (hostFsms == null) return;
        PlayMakerFSM stunControl = null;
        for (var i = 0; i < hostFsms.Count; i++) {
            var fsm = hostFsms[i];
            if (fsm != null && fsm.FsmName == StunControlFsmName) {
                stunControl = fsm;
                break;
            }
        }

        if (stunControl != null &&
            ShouldForceStopStunControl(entity.Type, fsmName, stateName, isDead, stunControl.ActiveStateName)) {
            Logger.Debug($"Forcing '{host.name}' {StunControlFsmName} into {StunControlStopStateName} from '{stunControl.ActiveStateName}' on {stateName}");
            stunControl.SendEvent(StunControlStopEvent);
        }
    }
}
