using System;
using Hkmp.Game.Client.Entity;
using Hkmp.Game.Client.Entity.Action;
using HollowConnect;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;

internal static class SlyStunSafeguardTests {
    private static void Check(bool ok, string message) {
        if (!ok) throw new Exception(message);
    }

    private static SendEventByName MakeSendEvent(
        string eventName,
        FsmEventTarget.EventTarget target,
        bool enabled = true,
        bool sendToChildren = false,
        OwnerDefaultOption ownerOption = OwnerDefaultOption.UseOwner
    ) => new() {
        Enabled = enabled,
        sendEvent = new FsmString { Value = eventName },
        eventTarget = new FsmEventTarget {
            target = target,
            gameObject = new FsmOwnerDefault { OwnerOption = ownerOption },
            sendToChildren = new FsmBool { Value = sendToChildren },
            excludeSelf = new FsmBool { Value = false }
        }
    };

    internal static void Register(Action<string, Action> test) {
        test("SlyStunSafeguard repairs Self stun-control events to GameObject and is idempotent", () => {
            var stunResetStop = MakeSendEvent(SlyStunSafeguard.StunControlStopEvent, FsmEventTarget.EventTarget.Self);
            var stunFallStart = MakeSendEvent(SlyStunSafeguard.StunControlStartEvent, FsmEventTarget.EventTarget.Self);
            var naChoiceStop = MakeSendEvent(SlyStunSafeguard.StunControlStopEvent, FsmEventTarget.EventTarget.GameObject);
            var unrelatedSelf = MakeSendEvent("INTERNAL EVENT", FsmEventTarget.EventTarget.Self);
            var disabledStop = MakeSendEvent(SlyStunSafeguard.StunControlStopEvent, FsmEventTarget.EventTarget.Self, enabled: false);

            var actions = new FsmStateAction[] {
                stunResetStop,
                stunFallStart,
                naChoiceStop,
                unrelatedSelf,
                disabledStop
            };

            var repaired = SlyStunSafeguard.RepairActions(actions);
            Check(repaired == 2, "Expected exactly 2 repaired actions, got " + repaired);
            Check(stunResetStop.eventTarget.target == FsmEventTarget.EventTarget.GameObject, "Stun Reset target must be GameObject");
            Check(stunResetStop.eventTarget.gameObject.OwnerOption == OwnerDefaultOption.UseOwner, "Stun Reset must target UseOwner");
            Check(!stunResetStop.eventTarget.sendToChildren.Value && !stunResetStop.eventTarget.excludeSelf.Value, "Stun Reset flags mismatch");
            Check(stunFallStart.eventTarget.target == FsmEventTarget.EventTarget.GameObject, "Stun Fall target must be GameObject");
            Check(naChoiceStop.eventTarget.target == FsmEventTarget.EventTarget.GameObject, "NA Choice target should remain GameObject");
            Check(unrelatedSelf.eventTarget.target == FsmEventTarget.EventTarget.Self, "Unrelated Self action must stay untouched");
            Check(disabledStop.eventTarget.target == FsmEventTarget.EventTarget.Self, "Disabled action must stay untouched");

            var secondPass = SlyStunSafeguard.RepairActions(actions);
            Check(secondPass == 0, "Repair must be idempotent, got " + secondPass);
        });

        test("SlyStunSafeguard predicates gate authority collider restore and Stun Control stop", () => {
            Check(SlyStunSafeguard.ShouldRestoreStunResetComponents(EntityType.Sly, "Control", "Stun Reset", false),
                "Live Sly Control :: Stun Reset must restore components");
            Check(!SlyStunSafeguard.ShouldRestoreStunResetComponents(EntityType.Sly, "Control", "Stun Reset", true),
                "Dead Sly must not restore components");
            Check(!SlyStunSafeguard.ShouldRestoreStunResetComponents(EntityType.Grimm, "Control", "Stun Reset", false),
                "Non-Sly entity must not restore components");
            Check(!SlyStunSafeguard.ShouldRestoreStunResetComponents(EntityType.Sly, "Stun Control", "Stun Reset", false),
                "Wrong FSM must not restore components");
            Check(!SlyStunSafeguard.ShouldRestoreStunResetComponents(EntityType.Sly, "Control", "Stun Launch", false),
                "Non-Stun Reset state must not restore components");

            Check(SlyStunSafeguard.ShouldForceStopStunControl(EntityType.Sly, "Control", "Stun Launch", false, "Idle"),
                "Sly Stun Launch with Stun Control in Idle must force stop");
            Check(SlyStunSafeguard.ShouldForceStopStunControl(EntityType.Sly, "Control", "Stun Launch", false, "Stun"),
                "Sly Stun Launch with Stun Control in Stun must force stop");
            Check(!SlyStunSafeguard.ShouldForceStopStunControl(EntityType.Sly, "Control", "Stun Launch", false, "Stop"),
                "Sly Stun Launch with Stun Control already in Stop should not re-send");
            Check(!SlyStunSafeguard.ShouldForceStopStunControl(EntityType.Sly, "Control", "Stun Launch", true, "Idle"),
                "Dead Sly must not force stop");
            Check(!SlyStunSafeguard.ShouldForceStopStunControl(EntityType.Sly, "Control", "Stun Reset", false, "Idle"),
                "Stun Reset lets repaired action run before Stun Launch checks Stop");
        });

        test("EntityFsmActions filters owner-only SendEventByName targets without suppressing child or external events", () => {
            var selfTarget = new FsmEventTarget { target = FsmEventTarget.EventTarget.Self };
            Check(SendEventTargetPolicy.TargetsOwnGameObjectOnly(selfTarget, false, true),
                "EventTarget.Self should stay local");

            var ownerGo = new FsmEventTarget {
                target = FsmEventTarget.EventTarget.GameObject,
                sendToChildren = new FsmBool { Value = false }
            };
            Check(SendEventTargetPolicy.TargetsOwnGameObjectOnly(ownerGo, false, true),
                "Owner-only GameObject event without children should stay local");
            Check(!SendEventTargetPolicy.TargetsOwnGameObjectOnly(ownerGo, false, false),
                "External GameObject event (e.g. Stun Nail GRAB) must replicate");

            var ownerWithChildren = new FsmEventTarget {
                target = FsmEventTarget.EventTarget.GameObject,
                sendToChildren = new FsmBool { Value = true }
            };
            Check(!SendEventTargetPolicy.TargetsOwnGameObjectOnly(ownerWithChildren, false, true),
                "GameObject event with sendToChildren=true must replicate");

            var broadcast = new FsmEventTarget { target = FsmEventTarget.EventTarget.BroadcastAll };
            Check(!SendEventTargetPolicy.TargetsOwnGameObjectOnly(broadcast, false, false),
                "BroadcastAll event must replicate");

            Check(SendEventTargetPolicy.TargetsOwnGameObjectOnly(ownerWithChildren, true, true),
                "Explicit owner GameObject match preserves legacy suppression");
        });

        test("ReceiveRemoteEntityHit collider eligibility rejects disabled root hurtboxes while preserving child hurtboxes", () => {
            Check(CoopRuntime.CanAcceptRemoteEntityHit(hasOwnColliders: true, hasEnabledOwnCollider: true, hasEnabledEnemyChildCollider: false),
                "Enabled root collider must accept hit");
            Check(!CoopRuntime.CanAcceptRemoteEntityHit(hasOwnColliders: true, hasEnabledOwnCollider: false, hasEnabledEnemyChildCollider: false),
                "Disabled root collider(s) with no active enemy child hurtbox must reject delayed remote hit");
            Check(CoopRuntime.CanAcceptRemoteEntityHit(hasOwnColliders: false, hasEnabledOwnCollider: false, hasEnabledEnemyChildCollider: false),
                "HealthManager with no own colliders (child-only hurtbox boss) must still accept hit");
            Check(CoopRuntime.CanAcceptRemoteEntityHit(hasOwnColliders: true, hasEnabledOwnCollider: false, hasEnabledEnemyChildCollider: true),
                "Disabled root collider with active enemy-layer child hurtbox must still accept hit");
        });
    }
}
