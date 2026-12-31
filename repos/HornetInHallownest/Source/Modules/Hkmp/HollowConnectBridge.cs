extern alias Silksong;
extern alias SilksongPM;
using System;
using System.Collections.Generic;
using System.Reflection;
using HornetInHallownest.Util;
using UnityEngine;
using SAttackTypes = Silksong::AttackTypes;

namespace HornetInHallownest.Modules.Hkmp;

// Reflection bridge to HollowConnect's Hkmp.CoopContext hooks inside a modified HKMP assembly.
// Remains inert when running vanilla HKMP or without HKMP installed; no hard dependency on HollowConnect.dll.
internal static class HollowConnectBridge {
    private const string CoopContextTypeName = "Hkmp.CoopContext";
    private const BindingFlags StaticPublic = BindingFlags.Public | BindingFlags.Static;

    private static readonly Dictionary<Renderer, bool> savedLocalRenderingOff = new();
    private static readonly List<(FieldInfo field, Delegate bound)> boundFields = [];

    private static bool localHeroHidden;
    private static Action<ushort, bool>? remoteHeroHiddenHandler;
    private static FieldInfo? tryForwardClientEntityHitField;
    private static FieldInfo? tryInterceptLocalHeroDeathField;
    private static FieldInfo? isCoopHeroSwitchBlockedField;
    private static FieldInfo? tryApplyLocalExtraDamageField;

    internal static event Action<Vector3>? LocalHeroRevived;

    internal static void Bind(Assembly hkmpAssembly, Action<ushort, bool>? setRemoteHeroHidden) {
        Unbind();

        var coopContext = hkmpAssembly.GetType(CoopContextTypeName, false);
        if (coopContext == null) return;

        remoteHeroHiddenHandler = setRemoteHeroHidden;
        tryForwardClientEntityHitField = coopContext.GetField("TryForwardClientEntityHit", StaticPublic);
        tryInterceptLocalHeroDeathField = coopContext.GetField("TryInterceptLocalHeroDeath", StaticPublic);
        isCoopHeroSwitchBlockedField = coopContext.GetField("IsCoopHeroSwitchBlocked", StaticPublic);
        tryApplyLocalExtraDamageField = coopContext.GetField("TryApplyLocalExtraDamage", StaticPublic);

        BindField<Func<GameObject?>>(coopContext, "ActiveLocalHero", GetActiveLocalHero);
        BindField<Func<bool>>(coopContext, "IsHornetActive", GetIsHornetActive);
        BindField<Func<bool>>(coopContext, "IsHornetDead", GetIsHornetDead);
        BindField<Func<bool>>(coopContext, "IsHornetStateReady", GetIsHornetStateReady);
        BindField<Func<bool>>(coopContext, "IsHornetHazardRespawning", GetIsHornetHazardRespawning);
        BindField<Func<bool>>(coopContext, "IsHornetControlReady", GetIsHornetControlReady);
        BindField<Func<bool>>(coopContext, "IsHornetOnGround", GetIsHornetOnGround);
        BindField<Func<GameObject?, bool>>(coopContext, "IsLocalHornetAttack", CheckIsLocalHornetAttack);
        BindField<Func<GameObject?, bool>>(coopContext, "IsLocalHornetNailHit", CheckIsLocalHornetNailHit);
        BindField<Action<Vector3>>(coopContext, "OnLocalHeroRevived", HandleLocalHeroRevived);
        BindField<Action<bool>>(coopContext, "SetLocalHeroHidden", SetLocalHeroHidden);
        BindField<Action<bool>>(coopContext, "SetLocalHeroControlLocked", HandleSetLocalHeroControlLocked);
        BindField<Action<bool>>(coopContext, "SendLocalHeroRoarEvent", HandleLocalHeroRoarEvent);
        BindField<Action<ushort, bool>>(coopContext, "SetRemoteHeroHidden", HandleSetRemoteHeroHidden);
        BindField<Action<Vector3>>(coopContext, "OnLocalHeroWarped", HandleLocalHeroWarped);
        BindField<Func<Vector3?>>(coopContext, "ActiveLocalHeroGroundPosition", GetActiveLocalHeroGroundPosition);
        BindField<Func<int>>(coopContext, "ActiveLocalHeroHealth", GetActiveLocalHeroHealth);
        BindField<Func<int>>(coopContext, "ActiveLocalHeroHealthBlue", GetActiveLocalHeroHealthBlue);
    }

    internal static void Unbind() {
        SetLocalHeroHidden(false);

        foreach (var (field, bound) in boundFields) {
            if (Equals(field.GetValue(null), bound))
                field.SetValue(null, null);
        }

        boundFields.Clear();
        remoteHeroHiddenHandler = null;
        tryForwardClientEntityHitField = null;
        tryInterceptLocalHeroDeathField = null;
        isCoopHeroSwitchBlockedField = null;
        tryApplyLocalExtraDamageField = null;
    }

    internal static bool TryForwardClientEntityHit(
        GameObject targetGo,
        int damage,
        int attackType,
        float direction,
        float multiplier,
        float magnitudeMultiplier,
        bool isExtraDamage
    ) {
        if (tryForwardClientEntityHitField?.GetValue(null) is not
            Func<GameObject, int, int, float, float, float, bool, bool> handler)
            return false;

        return handler(targetGo, damage, attackType, direction, multiplier, magnitudeMultiplier, isExtraDamage);
    }

    internal static bool TryInterceptDeath(Vector3 position, Action runNativeDeath) {
        if (tryInterceptLocalHeroDeathField?.GetValue(null) is not Func<Vector3, Action, bool> handler)
            return false;

        return handler(position, runNativeDeath);
    }

    internal static bool IsCoopHeroSwitchBlocked() {
        if (isCoopHeroSwitchBlockedField?.GetValue(null) is not Func<bool> handler)
            return false;

        return handler();
    }

    internal static bool TryApplyLocalExtraDamage(GameObject targetGo, int damage) {
        if (tryApplyLocalExtraDamageField?.GetValue(null) is not Func<GameObject, int, bool> handler)
            return false;

        return handler(targetGo, damage);
    }

    internal static void SetLocalHeroHidden(bool hidden) {
        if (hidden) {
            var root = HornetSpawner.HornetRoot;
            if (!root) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) {
                if (!r) continue;
                if (!savedLocalRenderingOff.ContainsKey(r)) savedLocalRenderingOff[r] = r.forceRenderingOff;
                r.forceRenderingOff = true;
            }

            localHeroHidden = true;
            return;
        }

        if (!localHeroHidden && savedLocalRenderingOff.Count == 0) return;
        foreach (var pair in savedLocalRenderingOff) {
            if (pair.Key) pair.Key.forceRenderingOff = pair.Value;
        }

        savedLocalRenderingOff.Clear();
        localHeroHidden = false;
    }

    private static void BindField<T>(Type coopContext, string name, T callback) where T : Delegate {
        var field = coopContext.GetField(name, StaticPublic);
        if (field == null) return;
        if (!field.FieldType.IsAssignableFrom(typeof(T))) {
            Log.Error($"[hkmp] CoopContext.{name} has unexpected type {field.FieldType}");
            return;
        }

        field.SetValue(null, callback);
        boundFields.Add((field, callback));
    }

    private static GameObject? GetActiveLocalHero() {
        if (!HeroSwitch.HornetActive) return null;
        var root = HornetSpawner.HornetRoot;
        return root ? root : null;
    }

    private static bool GetIsHornetActive() => HeroSwitch.HornetActive;

    private static bool GetIsHornetDead() =>
        HeroSwitch.HornetActive && HornetSpawner.Hornet is { } h && (h.cState.dead || h.cState.hazardDeath);

    private static bool GetIsHornetStateReady() =>
        HeroSwitch.HornetActive && HornetSpawner.Hornet is { } h &&
        !h.cState.dead && !h.cState.hazardDeath && !h.cState.hazardRespawning &&
        !h.cState.transitioning &&
        h.transitionState == Silksong::GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION;

    private static bool GetIsHornetHazardRespawning() =>
        HeroSwitch.HornetActive && HornetSpawner.Hornet is { } h && h.cState.hazardRespawning;

    private static bool GetIsHornetControlReady() =>
        GetIsHornetStateReady() && HornetSpawner.Hornet is { } h &&
        h.acceptingInput && !h.controlReqlinquished;

    private static bool GetIsHornetOnGround() =>
        HeroSwitch.HornetActive && HornetSpawner.Hornet is { } h && h.cState.onGround;

    private static Vector3? GetActiveLocalHeroGroundPosition() {
        if (!HeroSwitch.HornetActive) return null;
        var root = HornetSpawner.HornetRoot;
        return root ? root.transform.position - new Vector3(0f, HeroTargetModule.FeetDelta(), 0f) : null;
    }

    private static int GetActiveLocalHeroHealth() =>
        HeroSwitch.HornetActive && Silksong::PlayerData.instance is { } spd ? Math.Max(0, spd.health) : -1;

    private static int GetActiveLocalHeroHealthBlue() =>
        HeroSwitch.HornetActive && Silksong::PlayerData.instance is { } spd ? Math.Max(0, spd.healthBlue) : -1;

    private static void HandleSetLocalHeroControlLocked(bool locked) {
        if (!HeroSwitch.HornetActive || HornetSpawner.Hornet is not { } hero) return;
        if (locked) {
            hero.RelinquishControl();
            hero.AffectedByGravity(false);
            if (hero.TryGetComponent<Rigidbody2D>(out var rb) && rb.simulated)
                rb.SetVelocity(Vector2.zero);
        } else {
            hero.AffectedByGravity(true);
            if (hero.TryGetComponent<Rigidbody2D>(out var rb) && rb.gravityScale <= Mathf.Epsilon)
                rb.gravityScale = hero.DEFAULT_GRAVITY;
            hero.isHeroInPosition = true;
            hero.RegainControl();
            hero.AcceptInput();
        }
    }

    private static void HandleLocalHeroRoarEvent(bool enter) {
        if (!HeroSwitch.HornetActive || HornetSpawner.Hornet is not { } hero) return;
        SilksongPM::PlayMakerFSM? roar = null;
        foreach (var fsm in hero.gameObject.GetComponents<SilksongPM::PlayMakerFSM>()) {
            if (fsm.FsmName != "Roar and Wound States") continue;
            roar = fsm;
            break;
        }
        if (roar == null) return;
        if (enter) {
            roar.SendEvent("ROAR ENTER");
            return;
        }

        var roarLocked = roar.ActiveStateName?.Contains("Roar") == true;
        if (!roarLocked) return;
        roar.SendEvent("ROAR EXIT");
        if (!hero.controlReqlinquished || hero.cState.dead || hero.cState.hazardDeath ||
            hero.cState.hazardRespawning || hero.cState.transitioning) return;
        hero.isHeroInPosition = true;
        hero.RegainControl();
        hero.StartAnimationControl();
        hero.AcceptInput();
    }

    private static bool CheckIsLocalHornetAttack(GameObject? source) {
        if (HitBridgeModule.ForwardedHit != null) return true;
        if (!source) return false;
        var root = HornetSpawner.HornetRoot;
        if (root && source.transform.IsChildOf(root.transform)) return true;
        return source.GetComponent<Silksong::DamageEnemies>() != null;
    }

    private static bool CheckIsLocalHornetNailHit(GameObject? source) {
        if (!HeroSwitch.HornetActive) return false;
        if (HitBridgeModule.ForwardedHit is not { } si) return false;
        var isNail = si.AttackType is SAttackTypes.Nail or SAttackTypes.NailBeam ||
                     (si.AttackType == SAttackTypes.Heavy &&
                      (si.IsNailTag || (si.Source && Silksong::DamageEnemies.IsNailAttackObject(si.Source))));
        if (!isNail) return false;

        var candidate = source ? source : si.Source;
        if (!candidate) return false;
        var root = HornetSpawner.HornetRoot;
        if (root && candidate.transform.IsChildOf(root.transform)) return true;
        return candidate.GetComponent<Silksong::DamageEnemies>() != null;
    }

    private static void HandleLocalHeroRevived(Vector3 pos) => LocalHeroRevived?.Invoke(pos);

    private static void HandleSetRemoteHeroHidden(ushort playerId, bool hidden) =>
        remoteHeroHiddenHandler?.Invoke(playerId, hidden);

    private static void HandleLocalHeroWarped(Vector3 pos) {
        if (!HeroSwitch.HornetActive || HornetSpawner.Hornet is not { } hero) return;
        hero.SetHeroParent(null);
        if (hero.gameObject.scene.name != "DontDestroyOnLoad")
            UnityEngine.Object.DontDestroyOnLoad(hero.gameObject);
        ((UnityEngine.Component)hero).transform.position = pos + new Vector3(0f, HeroTargetModule.FeetDelta(), 0f);
        Physics2D.SyncTransforms();
        var hasRb = hero.TryGetComponent<Rigidbody2D>(out var rb);
        if (hasRb && rb.simulated) rb.SetVelocity(Vector2.zero);
        if (!hero.cState.dead && !hero.cState.hazardDeath && !IsCoopHeroSwitchBlocked()) {
            hero.AffectedByGravity(true);
            if (hasRb && hero.IsGravityApplied && rb.gravityScale <= Mathf.Epsilon)
                rb.gravityScale = hero.DEFAULT_GRAVITY;
        }
    }
}
