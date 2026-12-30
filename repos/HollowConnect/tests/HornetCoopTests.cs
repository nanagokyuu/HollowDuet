using System;
using System.Reflection;
using Hkmp;
using Hkmp.Networking.Packet;
using HollowConnect;
using UnityEngine;

internal static class HornetCoopTests {
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static Message Roundtrip(Message source) {
        var packet = new Packet();
        source.WriteData(packet);
        var decoded = new Message();
        decoded.ReadData(new Packet(packet.ToArray()));
        return decoded;
    }

    private static void ExpectInvalid(Message source, string caseName) {
        var packet = new Packet();
        source.WriteData(packet);
        var threw = false;
        try {
            new Message().ReadData(new Packet(packet.ToArray()));
        } catch (FormatException) {
            threw = true;
        }
        Check(threw, "Expected FormatException for invalid RemoteEntityHit: " + caseName);
    }

    internal static void Register(Action<string, Action> test) {
        test("Wire RemoteEntityHit roundtrips all fields and keeps other packet sizes unchanged", () => {
            var hit = new Message {
                Kind = Kind.RemoteEntityHit,
                Id = 3,
                Round = 7,
                Aux = 12,
                Session = "sess-1",
                Scene = "GG_Hornet_2",
                Value = 21,
                EntityId = 0x8000000000123455UL,
                AttackType = 0,
                Direction = 180f,
                Multiplier = 1.5f,
                MagnitudeMultiplier = 0.75f,
                IsExtraDamage = false
            };
            Check(hit.IsReliable, "RemoteEntityHit must be reliable");
            var decoded = Roundtrip(hit);
            Check(decoded.Kind == Kind.RemoteEntityHit, "Kind mismatch");
            Check(decoded.Id == 3 && decoded.Round == 7 && decoded.Aux == 12, "Header mismatch");
            Check(decoded.Session == "sess-1" && decoded.Scene == "GG_Hornet_2", "Scope mismatch");
            Check(decoded.Value == 21 && decoded.EntityId == 0x8000000000123455UL, "Damage/EntityId mismatch");
            Check(decoded.AttackType == 0 && Math.Abs(decoded.Direction - 180f) < 0.0001f, "AttackType/Direction mismatch");
            Check(Math.Abs(decoded.Multiplier - 1.5f) < 0.0001f && Math.Abs(decoded.MagnitudeMultiplier - 0.75f) < 0.0001f, "Multiplier mismatch");
            Check(!decoded.IsExtraDamage, "IsExtraDamage should be false");

            var extra = new Message {
                Kind = Kind.RemoteEntityHit,
                Scene = "GG_Radiance",
                Key = "e:1/Body#0/SubHitbox#0",
                Value = 5,
                EntityId = 1UL,
                AttackType = 2,
                Direction = 0f,
                Multiplier = 1f,
                MagnitudeMultiplier = 0f,
                IsExtraDamage = true
            };
            var decodedExtra = Roundtrip(extra);
            Check(decodedExtra.IsExtraDamage && decodedExtra.Value == 5 && decodedExtra.EntityId == 1UL &&
                decodedExtra.Key == "e:1/Body#0/SubHitbox#0", "Extra damage and part key roundtrip mismatch");

            // Ensure non-RemoteEntityHit packets do not serialize RemoteEntityHit fields.
            var down = new Message { Kind = Kind.Down, Scene = "GG_Hornet_2", Value = 1, EntityId = 999UL, AttackType = 7 };
            var decodedDown = Roundtrip(down);
            Check(decodedDown.EntityId == 0 && decodedDown.AttackType == 0, "Non-RemoteEntityHit must not carry RemoteEntityHit payload");
        });

        test("Wire RemoteEntityHit enforces strict bounds on read", () => {
            Message Valid() => new() {
                Kind = Kind.RemoteEntityHit,
                Scene = "GG_Radiance",
                Value = 20,
                EntityId = 17UL,
                AttackType = 0,
                Direction = 90f,
                Multiplier = 1f,
                MagnitudeMultiplier = 1f,
                IsExtraDamage = false
            };

            var m = Valid(); m.EntityId = 0; ExpectInvalid(m, "EntityId=0");
            m = Valid(); m.Value = 0; ExpectInvalid(m, "Value=0");
            m = Valid(); m.Value = -5; ExpectInvalid(m, "Value=-5");
            m = Valid(); m.Value = 1001; ExpectInvalid(m, "Value=1001");
            m = Valid(); m.AttackType = -1; ExpectInvalid(m, "AttackType=-1");
            m = Valid(); m.AttackType = 33; ExpectInvalid(m, "AttackType=33");
            m = Valid(); m.Direction = float.NaN; ExpectInvalid(m, "Direction=NaN");
            m = Valid(); m.Direction = float.PositiveInfinity; ExpectInvalid(m, "Direction=Inf");
            m = Valid(); m.Multiplier = -0.01f; ExpectInvalid(m, "Multiplier<0");
            m = Valid(); m.Multiplier = 20.01f; ExpectInvalid(m, "Multiplier>20");
            m = Valid(); m.Multiplier = float.NaN; ExpectInvalid(m, "Multiplier=NaN");
            m = Valid(); m.MagnitudeMultiplier = -0.01f; ExpectInvalid(m, "MagnitudeMultiplier<0");
            m = Valid(); m.MagnitudeMultiplier = 10.01f; ExpectInvalid(m, "MagnitudeMultiplier>10");
            m = Valid(); m.MagnitudeMultiplier = float.NegativeInfinity; ExpectInvalid(m, "MagnitudeMultiplier=-Inf");

            // Boundary values must pass.
            var minEdge = Valid(); minEdge.Value = 1; minEdge.AttackType = 0; minEdge.Multiplier = 0f; minEdge.MagnitudeMultiplier = 0f;
            Check(Roundtrip(minEdge).Value == 1, "Min boundary should pass");
            var maxEdge = Valid(); maxEdge.Value = 1000; maxEdge.AttackType = 32; maxEdge.Multiplier = 20f; maxEdge.MagnitudeMultiplier = 10f;
            Check(Roundtrip(maxEdge).Value == 1000, "Max boundary should pass");
        });

        test("CoopContext exposes exact Hornet reflection contract signatures", () => {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            var type = typeof(CoopContext);
            void ExpectField(string name, Type expected) {
                var field = type.GetField(name, flags);
                Check(field != null, "Missing CoopContext." + name);
                Check(field.FieldType == expected, "CoopContext." + name + " type mismatch: " + field.FieldType + " != " + expected);
            }
            ExpectField("ActiveLocalHero", typeof(Func<GameObject>));
            ExpectField("IsHornetActive", typeof(Func<bool>));
            ExpectField("IsHornetDead", typeof(Func<bool>));
            ExpectField("IsLocalHornetAttack", typeof(Func<GameObject, bool>));
            ExpectField("IsLocalHornetNailHit", typeof(Func<GameObject, bool>));
            ExpectField("TryInterceptLocalHeroDeath", typeof(Func<Vector3, Action, bool>));
            ExpectField("OnLocalHeroRevived", typeof(Action<Vector3>));
            ExpectField("SetLocalHeroHidden", typeof(Action<bool>));
            ExpectField("SetRemoteHeroHidden", typeof(Action<ushort, bool>));
            ExpectField("OnLocalHeroWarped", typeof(Action<Vector3>));
            ExpectField("TryForwardClientEntityHit", typeof(Func<GameObject, int, int, float, float, float, bool, bool>));
            ExpectField("IsHornetStateReady", typeof(Func<bool>));
            ExpectField("IsHornetHazardRespawning", typeof(Func<bool>));
            ExpectField("IsHornetControlReady", typeof(Func<bool>));
            ExpectField("IsHornetOnGround", typeof(Func<bool>));
            ExpectField("SetLocalHeroControlLocked", typeof(Action<bool>));
            ExpectField("IsCoopHeroSwitchBlocked", typeof(Func<bool>));
            ExpectField("TryApplyLocalExtraDamage", typeof(Func<GameObject, int, bool>));
            ExpectField("ActiveLocalHeroGroundPosition", typeof(Func<Vector3?>));
        });

        test("Hornet-active readiness ignores stale inert-Knight transition and hazard flags", () => {
            // Hornet active & ready: even if inert hidden Knight is stuck in DROPPING_DOWN / transitioning / hazardRespawning,
            // local hero readiness must trust Hornet and return true.
            Check(CoopRuntime.IsLocalHeroStateReady(
                hornetActive: true,
                hornetStateReady: true,
                hornetControlReady: true,
                hornetDead: false,
                requireControl: true,
                knightPresent: true,
                knightAcceptingInput: false,
                knightControlRelinquished: true,
                knightDead: true,
                knightHazardDeath: true,
                knightHazardRespawning: true,
                knightTransitioning: true,
                knightTransitionState: GlobalEnums.HeroTransitionState.DROPPING_DOWN),
                "Active ready Hornet must not be blocked by inert Knight transition/hazard state");

            // Hornet active on bench / paused / observing: stateReady=true, controlReady=false.
            // Blocks when requireControl=true, passes when requireControl=false (even with stale inert Knight flags).
            Check(!CoopRuntime.IsLocalHeroStateReady(
                hornetActive: true,
                hornetStateReady: true,
                hornetControlReady: false,
                hornetDead: false,
                requireControl: true,
                knightPresent: true,
                knightAcceptingInput: true,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION),
                "Active Hornet without control must block control-required checks even if inert Knight looks ready");

            Check(CoopRuntime.IsLocalHeroStateReady(
                hornetActive: true,
                hornetStateReady: true,
                hornetControlReady: false,
                hornetDead: false,
                requireControl: false,
                knightPresent: true,
                knightAcceptingInput: false,
                knightControlRelinquished: true,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: true,
                knightTransitioning: true,
                knightTransitionState: GlobalEnums.HeroTransitionState.DROPPING_DOWN),
                "Active bench/paused/observing Hornet with stateReady=true must pass non-control readiness even with stale inert Knight flags");

            // Hornet active but transitioning / hazard-respawning / unspawned: stateReady=false must fail even when requireControl=false!
            Check(!CoopRuntime.IsLocalHeroStateReady(
                hornetActive: true,
                hornetStateReady: false,
                hornetControlReady: false,
                hornetDead: false,
                requireControl: false,
                knightPresent: true,
                knightAcceptingInput: true,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION),
                "Transitioning, hazard-respawning, or unspawned Hornet must fail even when requireControl=false");

            // Hornet active & dead: always blocks.
            Check(!CoopRuntime.IsLocalHeroStateReady(
                hornetActive: true,
                hornetStateReady: true,
                hornetControlReady: true,
                hornetDead: true,
                requireControl: false,
                knightPresent: true,
                knightAcceptingInput: true,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION),
                "Dead Hornet must always fail readiness");

            // Knight active: Knight's own transition/hazard/control states still gate readiness as before.
            Check(CoopRuntime.IsLocalHeroStateReady(
                hornetActive: false,
                hornetStateReady: false,
                hornetControlReady: false,
                hornetDead: true,
                requireControl: true,
                knightPresent: true,
                knightAcceptingInput: true,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION),
                "Ready active Knight must pass readiness");

            Check(!CoopRuntime.IsLocalHeroStateReady(
                hornetActive: false,
                hornetStateReady: true,
                hornetControlReady: true,
                hornetDead: false,
                requireControl: true,
                knightPresent: true,
                knightAcceptingInput: true,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: true,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION),
                "Transitioning active Knight must fail readiness");

            Check(!CoopRuntime.IsLocalHeroStateReady(
                hornetActive: false,
                hornetStateReady: true,
                hornetControlReady: true,
                hornetDead: false,
                requireControl: true,
                knightPresent: true,
                knightAcceptingInput: true,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.DROPPING_DOWN),
                "DROPPING_DOWN active Knight must fail readiness");

            Check(!CoopRuntime.IsLocalHeroStateReady(
                hornetActive: false,
                hornetStateReady: true,
                hornetControlReady: true,
                hornetDead: false,
                requireControl: true,
                knightPresent: true,
                knightAcceptingInput: true,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: true,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION),
                "Hazard-respawning active Knight must fail readiness");

            Check(!CoopRuntime.IsLocalHeroStateReady(
                hornetActive: false,
                hornetStateReady: true,
                hornetControlReady: true,
                hornetDead: false,
                requireControl: true,
                knightPresent: true,
                knightAcceptingInput: false,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION),
                "Active Knight without input must fail control-required readiness");

            Check(CoopRuntime.IsLocalHeroStateReady(
                hornetActive: false,
                hornetStateReady: false,
                hornetControlReady: false,
                hornetDead: false,
                requireControl: false,
                knightPresent: true,
                knightAcceptingInput: false,
                knightControlRelinquished: true,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION),
                "Paused/bench active Knight must pass non-control readiness when not transitioning");

            // Dead/hazard helper respects active hero, including Hornet hazardRespawning and unspawned Hornet.
            Check(!CoopRuntime.IsLocalHeroDeadOrHazard(true, true, false, false, true, true, true, true),
                "Spawned alive active Hornet must not read inert Knight hazard/death flags");
            Check(CoopRuntime.IsLocalHeroDeadOrHazard(true, true, true, false, true, false, false, false),
                "Dead active Hornet must report dead/hazard");
            Check(CoopRuntime.IsLocalHeroDeadOrHazard(true, true, false, true, true, false, false, false),
                "Hazard-respawning active Hornet must report dead/hazard");
            Check(CoopRuntime.IsLocalHeroDeadOrHazard(true, false, false, false, true, false, false, false),
                "Unspawned active Hornet must report dead/hazard");
            Check(CoopRuntime.IsLocalHeroDeadOrHazard(false, false, false, false, true, false, false, true),
                "Hazard-respawning active Knight must report dead/hazard");
            Check(!CoopRuntime.IsLocalHeroDeadOrHazard(false, false, true, true, true, false, false, false),
                "Healthy active Knight must not report dead/hazard");

            // CoopContext delegate integration path for HeroController overloads.
            var prevActive = CoopContext.IsHornetActive;
            var prevStateReady = CoopContext.IsHornetStateReady;
            var prevHazardRespawning = CoopContext.IsHornetHazardRespawning;
            var prevReady = CoopContext.IsHornetControlReady;
            var prevDead = CoopContext.IsHornetDead;
            var prevHero = CoopContext.ActiveLocalHero;
            try {
                CoopContext.IsHornetActive = () => true;
                CoopContext.IsHornetStateReady = () => true;
                CoopContext.IsHornetControlReady = () => true;
                CoopContext.IsHornetDead = () => false;
                CoopContext.IsHornetHazardRespawning = () => false;
                CoopContext.ActiveLocalHero = () => null;
                Check(CoopRuntime.IsLocalHeroStateReady(null, requireControl: true),
                    "Delegate path should trust Hornet state+control readiness when Hornet is active");

                // Bench/paused/observing Hornet: stateReady=true, controlReady=false.
                CoopContext.IsHornetControlReady = () => false;
                Check(!CoopRuntime.IsLocalHeroStateReady(null, requireControl: true),
                    "Delegate path should reject when Hornet control is not ready");
                Check(CoopRuntime.IsLocalHeroStateReady(null, requireControl: false),
                    "Delegate path should allow non-control check when Hornet stateReady is true");

                // Transitioning / hazard-respawning / unspawned Hornet: stateReady=false blocks even requireControl=false.
                CoopContext.IsHornetStateReady = () => false;
                Check(!CoopRuntime.IsLocalHeroStateReady(null, requireControl: false),
                    "Delegate path should reject non-control check when Hornet stateReady is false");

                // Fallback path when older Hornet DLL does not bind IsHornetStateReady: unspawned Hornet (ActiveLocalHero == null) must fail.
                CoopContext.IsHornetStateReady = null;
                Check(!CoopRuntime.IsLocalHeroStateReady(null, requireControl: false),
                    "Fallback path without IsHornetStateReady must reject unspawned Hornet");
                Check(CoopRuntime.IsLocalHeroDeadOrHazard(null),
                    "IsLocalHeroDeadOrHazard must return true when active Hornet is unspawned (ActiveLocalHero == null)");

                // Dead Hornet always rejected.
                CoopContext.IsHornetStateReady = () => true;
                CoopContext.IsHornetDead = () => true;
                Check(!CoopRuntime.IsLocalHeroStateReady(null, requireControl: false),
                    "Delegate path should reject when Hornet is dead");
                Check(CoopRuntime.IsLocalHeroDeadOrHazard(null),
                    "IsLocalHeroDeadOrHazard must return true when Hornet is dead");

                // Hazard-respawning Hornet reported by IsLocalHeroDeadOrHazard.
                CoopContext.IsHornetDead = () => false;
                CoopContext.IsHornetHazardRespawning = () => true;
                Check(CoopRuntime.IsLocalHeroDeadOrHazard(null),
                    "IsLocalHeroDeadOrHazard must return true when Hornet is hazard-respawning");

                CoopContext.IsHornetActive = () => false;
                Check(!CoopRuntime.IsLocalHeroStateReady(null, requireControl: true),
                    "Delegate path should reject null Knight when Knight is active");
                Check(CoopRuntime.IsLocalHeroDeadOrHazard(null),
                    "IsLocalHeroDeadOrHazard should return true for null Knight when Knight is active");
            } finally {
                CoopContext.IsHornetActive = prevActive;
                CoopContext.IsHornetStateReady = prevStateReady;
                CoopContext.IsHornetHazardRespawning = prevHazardRespawning;
                CoopContext.IsHornetControlReady = prevReady;
                CoopContext.IsHornetDead = prevDead;
                CoopContext.ActiveLocalHero = prevHero;
            }
        });

        test("F3 random teammate warp precheck reports visible notices when connected and blocked", () => {
            var offline = CoopRuntime.RandomTeammateWarpPrecheckMessage(false, false, false, false, out var showOffline);
            Check(offline == "请先加入联机房间" && !showOffline, "Offline precheck should not show warp notice");

            var disabled = CoopRuntime.RandomTeammateWarpPrecheckMessage(true, false, true, false, out var showDisabled);
            Check(disabled == "房主未开启队友传送" && showDisabled, "Disabled warp must show notice");

            var busy = CoopRuntime.RandomTeammateWarpPrecheckMessage(true, true, false, false, out var showBusy);
            Check(busy == "当前无法传送，请等待操作或复位完成" && showBusy, "Busy requester must show notice");

            var pending = CoopRuntime.RandomTeammateWarpPrecheckMessage(true, true, true, true, out var showPending);
            Check(pending == "正在等待上一次传送，请稍后再按 F3" && showPending, "Pending warp must show notice");

            var ready = CoopRuntime.RandomTeammateWarpPrecheckMessage(true, true, true, false, out var showReady);
            Check(ready == null && !showReady, "Ready requester must pass precheck");
        });
    }
}
