using System;
using System.Collections.Generic;
using Hkmp;
using Hkmp.Animation;
using Hkmp.Game.Client.Entity;
using HollowConnect.Core;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace HollowConnect;

public sealed partial class CoopRuntime {
    private readonly Dictionary<ushort, GameObject> remoteHornetHitSources = new();
    private readonly HashSet<ushort> hiddenRemoteHeroes = new();

    private static bool IsHornetDeadNow() => CoopContext.IsHornetDead?.Invoke() == true;

    internal static bool IsLocalHeroControlReady(HeroController hero) =>
        CoopContext.IsHornetActive?.Invoke() == true
            ? CoopContext.IsHornetControlReady?.Invoke() == true
            : hero != null && hero.acceptingInput && !hero.controlReqlinquished;

    internal static bool IsLocalHeroStateReady(
        bool hornetActive,
        bool hornetStateReady,
        bool hornetControlReady,
        bool hornetDead,
        bool requireControl,
        bool knightPresent,
        bool knightAcceptingInput,
        bool knightControlRelinquished,
        bool knightDead,
        bool knightHazardDeath,
        bool knightHazardRespawning,
        bool knightTransitioning,
        GlobalEnums.HeroTransitionState knightTransitionState
    ) {
        if (hornetActive) {
            if (hornetDead || !hornetStateReady) return false;
            return !requireControl || hornetControlReady;
        }

        if (!knightPresent) return false;
        if (requireControl && (!knightAcceptingInput || knightControlRelinquished)) return false;
        return !knightDead && !knightHazardDeath && !knightHazardRespawning && !knightTransitioning &&
            knightTransitionState == GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION;
    }

    internal static bool IsLocalHeroStateReady(HeroController hero, bool requireControl = true) {
        if (CoopContext.IsHornetActive?.Invoke() == true) {
            var hornetDead = IsHornetDeadNow();
            var hornetControlReady = CoopContext.IsHornetControlReady?.Invoke() == true;
            var hornetStateReady = CoopContext.IsHornetStateReady != null
                ? CoopContext.IsHornetStateReady()
                : (requireControl
                    ? hornetControlReady
                    : !hornetDead &&
                      CoopContext.IsHornetHazardRespawning?.Invoke() != true &&
                      CoopContext.ActiveLocalHero?.Invoke() != null);
            return IsLocalHeroStateReady(
                hornetActive: true,
                hornetStateReady: hornetStateReady,
                hornetControlReady: hornetControlReady,
                hornetDead: hornetDead,
                requireControl: requireControl,
                knightPresent: false,
                knightAcceptingInput: false,
                knightControlRelinquished: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false,
                knightTransitioning: false,
                knightTransitionState: GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION);
        }

        var hasKnight = hero != null && hero.cState != null;
        return IsLocalHeroStateReady(
            hornetActive: false,
            hornetStateReady: false,
            hornetControlReady: false,
            hornetDead: false,
            requireControl: requireControl,
            knightPresent: hasKnight,
            knightAcceptingInput: hasKnight && hero.acceptingInput,
            knightControlRelinquished: hasKnight && hero.controlReqlinquished,
            knightDead: hasKnight && hero.cState.dead,
            knightHazardDeath: hasKnight && hero.cState.hazardDeath,
            knightHazardRespawning: hasKnight && hero.cState.hazardRespawning,
            knightTransitioning: hasKnight && hero.cState.transitioning,
            knightTransitionState: hasKnight ? hero.transitionState : GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION);
    }

    internal static bool IsLocalHeroDeadOrHazard(
        bool hornetActive,
        bool hornetPresent,
        bool hornetDead,
        bool hornetHazardRespawning,
        bool knightPresent,
        bool knightDead,
        bool knightHazardDeath,
        bool knightHazardRespawning
    ) => hornetActive
        ? !hornetPresent || hornetDead || hornetHazardRespawning
        : !knightPresent || knightDead || knightHazardDeath || knightHazardRespawning;

    internal static bool IsLocalHeroDeadOrHazard(HeroController hero) {
        if (CoopContext.IsHornetActive?.Invoke() == true) {
            return IsLocalHeroDeadOrHazard(
                hornetActive: true,
                hornetPresent: CoopContext.ActiveLocalHero?.Invoke() != null,
                hornetDead: IsHornetDeadNow(),
                hornetHazardRespawning: CoopContext.IsHornetHazardRespawning?.Invoke() == true,
                knightPresent: false,
                knightDead: false,
                knightHazardDeath: false,
                knightHazardRespawning: false);
        }

        var hasKnight = hero != null && hero.cState != null;
        return IsLocalHeroDeadOrHazard(
            hornetActive: false,
            hornetPresent: false,
            hornetDead: false,
            hornetHazardRespawning: false,
            knightPresent: hasKnight,
            knightDead: hasKnight && hero.cState.dead,
            knightHazardDeath: hasKnight && hero.cState.hazardDeath,
            knightHazardRespawning: hasKnight && hero.cState.hazardRespawning);
    }

    internal void SyncRemoteHeroHidden(ushort id, bool forceHide = false) {
        if (id == LocalId) return;
        var shouldHide = (shades != null && shades.Has(id)) || spectatorPeers.ContainsKey(id);
        if (shouldHide) {
            if (hiddenRemoteHeroes.Add(id) || forceHide)
                CoopContext.SetRemoteHeroHidden?.Invoke(id, true);
        } else if (hiddenRemoteHeroes.Remove(id)) {
            CoopContext.SetRemoteHeroHidden?.Invoke(id, false);
        }
    }

    private void ClearRemoteHeroHidden() {
        if (hiddenRemoteHeroes.Count == 0) return;
        foreach (var id in hiddenRemoteHeroes) CoopContext.SetRemoteHeroHidden?.Invoke(id, false);
        hiddenRemoteHeroes.Clear();
    }

    private GameObject GetOrCreateRemoteHornetHitSource(ushort playerId) {
        if (remoteHornetHitSources.TryGetValue(playerId, out var existing) && existing != null) return existing;
        var source = new GameObject("RemoteHornetHitSource_" + playerId);
        source.transform.SetParent(transform, false);
        var visual = source.AddComponent<RemoteVisualOpacity>();
        visual.PlayerId = playerId;
        visual.UsesEffectSkin = false;
        remoteHornetHitSources[playerId] = source;
        return source;
    }

    private void RemoveRemoteHornetHitSource(ushort playerId) {
        if (!remoteHornetHitSources.TryGetValue(playerId, out var source)) return;
        remoteHornetHitSources.Remove(playerId);
        if (source != null) UnityEngine.Object.Destroy(source);
    }

    private void ClearRemoteHornetHitSources() {
        if (remoteHornetHitSources.Count == 0) return;
        foreach (var source in remoteHornetHitSources.Values)
            if (source != null) UnityEngine.Object.Destroy(source);
        remoteHornetHitSources.Clear();
    }

    private bool TryForwardClientEntityHit(
        GameObject targetGo,
        int damageDealt,
        int attackType,
        float direction,
        float multiplier,
        float magnitudeMultiplier,
        bool isExtraDamage
    ) {
        if (!Connected || Resetting || CoopContext.Resetting || Observing || Down || Returning ||
            targetGo == null || damageDealt <= 0)
            return false;
        var entity = EntityReferences.Owner(targetGo);
        if (entity == null || !entity.IsControlled) return false;
        if (targetGo != entity.Object.Client && !EntityReferences.IsReplica(targetGo)) return false;
        var partKey = targetGo != entity.Object.Client ? EntityReferences.Capture(targetGo) : "";
        if (partKey.Length > 128 || (targetGo != entity.Object.Client && string.IsNullOrEmpty(partKey))) return false;
        var clampedDamage = Mathf.Clamp(damageDealt, 1, 1000);
        var clampedAttackType = attackType < 0 || attackType > 32 ? (int)AttackTypes.Nail : attackType;
        var safeDirection = float.IsNaN(direction) || float.IsInfinity(direction) ? 0f : direction;
        var safeMultiplier = float.IsNaN(multiplier) || float.IsInfinity(multiplier) ? 1f : Mathf.Clamp(multiplier, 0f, 20f);
        var safeMagnitude = float.IsNaN(magnitudeMultiplier) || float.IsInfinity(magnitudeMultiplier) ? 1f : Mathf.Clamp(magnitudeMultiplier, 0f, 10f);
        Send(new Message {
            Kind = Kind.RemoteEntityHit,
            EntityId = entity.Id,
            Scene = CoopContext.LocalScene,
            Aux = CoopContext.LocalVisit,
            Key = partKey,
            Value = clampedDamage,
            AttackType = clampedAttackType,
            Direction = safeDirection,
            Multiplier = safeMultiplier,
            MagnitudeMultiplier = safeMagnitude,
            IsExtraDamage = isExtraDamage
        });
        return true;
    }

    // Forward local Knight hits on replica Oomas (e.g. GG_Uumuu) so latency or slash-position drift
    // never prevents a non-authority Knight from detonating Oomas on the scene authority.
    private void ForwardLocalOomaReplicaHit(On.HealthManager.orig_TakeDamage orig, HealthManager self, HitInstance hit) {
        orig(self, hit);
        if (!Connected || Resetting || CoopContext.Resetting || Observing || Down || Returning ||
            self == null || hit.DamageDealt <= 0 || CoopContext.IsHornetActive?.Invoke() == true)
            return;
        if (hit.Source == null || AttackOwnership.RemoteOwner(hit.Source) >= 0 ||
            EntityReferences.Owner(hit.Source) != null)
            return;
        var entity = EntityReferences.Owner(self.gameObject);
        if (entity == null || entity.Type != EntityType.Ooma || !entity.IsControlled ||
            !EntityReferences.IsReplica(self.gameObject))
            return;
        TryForwardClientEntityHit(self.gameObject, hit.DamageDealt, (int)hit.AttackType,
            hit.Direction, hit.Multiplier, hit.MagnitudeMultiplier, false);
    }

    private bool TryApplyLocalExtraDamage(GameObject targetGo, int amount) {
        if (!Connected || Resetting || CoopContext.Resetting || targetGo == null || amount <= 0)
            return false;
        if (Observing) return true;
        var hm = targetGo.GetComponent<HealthManager>();
        if (hm == null || hm.isDead || EntityReferences.IsReplica(targetGo))
            return false;
        if (hm.IsInvincible && !hm.damageOverride)
            return true;
        var source = CoopContext.ActiveLocalHero?.Invoke() ?? HeroController.instance?.gameObject;
        var previousExtra = AttackOwnership.ExtraSource;
        AttackOwnership.ExtraSource = source;
        try {
            var scaled = BossDamageScaling.ApplyExtraDamageScaling(hm, amount, source);
            if (scaled > 0) hm.ApplyExtraDamage(scaled);
        } finally {
            AttackOwnership.ExtraSource = previousExtra;
        }
        return true;
    }

    internal static bool CanAcceptRemoteEntityHit(
        bool hasOwnColliders,
        bool hasEnabledOwnCollider,
        bool hasEnabledEnemyChildCollider
    ) => !hasOwnColliders || hasEnabledOwnCollider || hasEnabledEnemyChildCollider;

    private static bool CanAcceptRemoteEntityHit(HealthManager hm) {
        var go = hm.gameObject;
        var ownColliders = go.GetComponents<Collider2D>();
        if (ownColliders.Length == 0) {
            return CanAcceptRemoteEntityHit(false, false, false);
        }

        for (var i = 0; i < ownColliders.Length; i++) {
            var collider = ownColliders[i];
            if (collider != null && collider.enabled) {
                return CanAcceptRemoteEntityHit(true, true, false);
            }
        }

        // All colliders directly on hm.gameObject are disabled (e.g. Sly Stun Leave/Grabbing,
        // boss vanish/burrow). Still allow hits if an active child hurtbox collider on the
        // Enemies layer delegates directly to this HealthManager (no intervening HealthManager).
        const int enemiesLayer = (int)GlobalEnums.PhysLayers.ENEMIES;
        var childColliders = go.GetComponentsInChildren<Collider2D>(false);
        for (var i = 0; i < childColliders.Length; i++) {
            var collider = childColliders[i];
            if (collider == null || !collider.enabled || collider.gameObject == go) continue;
            if (collider.gameObject.layer != enemiesLayer) continue;
            if (collider.GetComponentInParent<HealthManager>() == hm) {
                return CanAcceptRemoteEntityHit(true, false, true);
            }
        }

        return CanAcceptRemoteEntityHit(true, false, false);
    }

    private void ReceiveRemoteEntityHit(Message m) {
        if (!Connected || Resetting || CoopContext.Resetting || m.Id == LocalId ||
            m.Scene != CoopContext.LocalScene || m.Value <= 0)
            return;
        if (Peers.TryGetValue(m.Id, out var peer) && Party.Observer(peer.Life)) return;
        if (EntityReferences.Entities == null || !EntityReferences.Entities.TryGetValue(m.EntityId, out var entity)) return;
        if (entity == null || entity.IsControlled || !entity.IsNativeAuthority || entity.Object.Host == null) return;
        HealthManager hm = null;
        if (!string.IsNullOrEmpty(m.Key)) {
            var resolved = EntityReferences.Resolve(m.Key, false);
            // A despawned part must not turn into a hit against the boss root.
            if (resolved == null || EntityReferences.Owner(resolved) != entity) return;
            hm = resolved.GetComponent<HealthManager>();
        } else hm = entity.Object.Host.GetComponent<HealthManager>();
        if (hm == null || hm.isDead || !hm.gameObject.activeInHierarchy) return;
        var remoteSource = GetOrCreateRemoteHornetHitSource(m.Id);
        if (m.IsExtraDamage) {
            if (hm.IsInvincible && !hm.damageOverride) return;
            var previousExtra = AttackOwnership.ExtraSource;
            AttackOwnership.ExtraSource = remoteSource;
            try {
                var scaled = BossDamageScaling.ApplyExtraDamageScaling(hm, m.Value, remoteSource);
                if (scaled > 0) hm.ApplyExtraDamage(scaled);
            } finally {
                AttackOwnership.ExtraSource = previousExtra;
            }
            return;
        }
        if (!CanAcceptRemoteEntityHit(hm)) return;
        var hit = new HitInstance {
            Source = remoteSource,
            DamageDealt = m.Value,
            AttackType = (AttackTypes)m.AttackType,
            SpecialType = SpecialTypes.None,
            Direction = m.Direction,
            Multiplier = m.Multiplier <= 0f ? 1f : m.Multiplier,
            MagnitudeMultiplier = m.MagnitudeMultiplier,
            IgnoreInvulnerable = true
        };
        hm.Hit(hit);
    }

    private bool TryInterceptLocalHeroDeath(Vector3 hornetDeathPos, Action runNativeHornetDeath) {
        var self = HeroController.instance;
        if (self == null) return false;
        if (Observing || emergencyBenchActive) return true;
        if (Connected && !Down && !Resetting && !Returning)
            Send(new Message { Kind = Kind.DeathCount, Serial = CoopMod.Statistics.Increment(localName) });
        if (LinkedHealthRuleEnabled) {
            if (Down || Resetting || Returning) return true;
            if (linkedHealthCurrent != 0)
                LinkedHealthWrite("health", 0);
            personalDeath = new PersonalDeath(self, runNativeHornetDeath, hornetDeathPos);
            var zone = GameManager.instance.GetCurrentMapZone();
            if (linkedSteelEnded || linkedSaveMode == 1 && zone != "DREAM_WORLD" && zone != "GODS_GLORY") {
                Send(new Message { Kind = Kind.LinkedHealthEnd });
                EndLinkedSteel();
                return true;
            }
            deathScene = UnitySceneManager.GetActiveScene().name;
            DeathPosition = hornetDeathPos;
            self.SetHeroParent(null);
            ((UnityEngine.Component)self).transform.position = DeathPosition;
            Down = true; downSerial++; localDownLifeVersion = 0;
            Lock();
            CoopContext.SetLocalHeroHidden?.Invoke(true);
            SendDown();
            return true;
        }
        if (!Connected || !(RescueEnabled || SpectateAfterExhaustion && InBossEncounter()) ||
            PlayerData.instance == null || PlayerData.instance.permadeathMode != 0)
            return false;
        if (Down || Resetting || Returning) return true;
        personalDeath = new PersonalDeath(self, runNativeHornetDeath, hornetDeathPos);
        deathScene = UnitySceneManager.GetActiveScene().name;
        self.SetHeroParent(null);
        ((UnityEngine.Component)self).transform.position = hornetDeathPos;
        Physics2D.SyncTransforms();
        BeginStoryRescuePlacement(self);
        var landing = FindRescuePosition(self);
        if (!landing.HasValue && RescueAvailable && IsGodhomeRescueScene()) landing = hornetDeathPos;
        DeathPosition = landing ?? hornetDeathPos;
        ((UnityEngine.Component)self).transform.position = DeathPosition;
        deathCamera = GameCameras.instance?.cameraController;
        if (deathCamera != null) {
            cameraMode = deathCamera.mode;
            var visible = deathCamera.cam.WorldToViewportPoint(DeathPosition);
            if (visible.z <= 0 || visible.x <= 0 || visible.x >= 1 || visible.y <= 0 || visible.y >= 1) {
                deathCamera.camTarget.PositionToStart();
                var view = deathCamera.KeepWithinSceneBounds(deathCamera.camTarget.transform.position);
                deathCamera.SnapTo(view.x, view.y);
                visible = deathCamera.cam.WorldToViewportPoint(DeathPosition);
                if (visible.z <= 0 || visible.x <= 0 || visible.x >= 1 || visible.y <= 0 || visible.y >= 1) {
                    view = deathCamera.KeepWithinSceneBounds(DeathPosition);
                    deathCamera.SnapTo(view.x, view.y);
                }
            }
            cameraPosition = deathCamera.transform.position;
            deathCamera.FreezeInPlace();
        }
        Down = true;
        Spectating = !RescueAvailable && SpectateAfterExhaustion && InBossEncounter();
        downSerial++; localDownLifeVersion = 0;
        Lock();
        Heal(1);
        CoopContext.SetLocalHeroHidden?.Invoke(true);
        if (Spectating) HideSpectator();
        shades.Synchronize();
        var message = SendDown();
        PlayDownFeedback(message, true);
        if (Spectating) Notice("正在观战 · 按 " + CoopMod.Settings.GiveUpKey + " 返回自己的复活点");
        else if (landing.HasValue && RescueAvailable) Notice("你已化为暗影；等待队友击破救援，或按 " + CoopMod.Settings.GiveUpKey +
            (SpectateAfterExhaustion ? " 放弃并转入观战" : " 放弃并回自己的复活点"));
        else RequestPersonalReturn();
        return true;
    }
}
