using System;
using System.Collections;
using Hkmp.Game.Client.Entity;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Animation.Effects;

/// <summary>
/// Activates remote quake hitboxes and notifies authoritative defender bosses of an impact.
/// </summary>
internal static class QuakeBossTrigger {
    private const float HitboxDuration = 0.35f;
    private static readonly string[] UndergroundStateTokens = {
        "Underground", "Burrow", "Dig", "Swim", "Dive", "Tunnel", "Submerge", "Dolphin"
    };

    /// <summary>
    /// Ensures that the native quake hitboxes can damage enemies on this client.
    /// </summary>
    /// <param name="quakeObj">The instantiated quake effect.</param>
    internal static void ActivateQuakeHitboxes(GameObject quakeObj) {
        if (quakeObj == null) return;

        try {
            ActivateHitbox(quakeObj.FindGameObjectInChildren("Hit L"));
            ActivateHitbox(quakeObj.FindGameObjectInChildren("Hit R"));

            foreach (var fsm in quakeObj.GetComponentsInChildren<PlayMakerFSM>(true)) {
                if (fsm != null && (fsm.FsmName == "damages_enemy" || fsm.FsmName == "Control Collider")) {
                    fsm.enabled = true;
                }
            }
        } catch (Exception e) {
            Logger.Warn($"Could not activate remote quake hitboxes: {e}");
        }
    }

    /// <summary>
    /// Sends quake transitions to nearby Dung Defender bosses for which this client is authoritative.
    /// </summary>
    /// <param name="playerObject">The remote player whose quake landed.</param>
    /// <param name="isDark">Whether the impact came from Descending Dark.</param>
    internal static void NotifyAuthorityQuakeImpact(GameObject playerObject, bool isDark) {
        if (playerObject == null) return;
        var entities = EntityReferences.Entities;
        if (entities == null) return;

        try {
            var snapshot = new Entity[entities.Count];
            entities.Values.CopyTo(snapshot, 0);

            foreach (var entity in snapshot) {
                if (entity == null) continue;

                try {
                    if (entity.Type != EntityType.DungDefender ||
                        !entity.IsNativeAuthority || entity.Object == null) {
                        continue;
                    }

                    var host = entity.Object.Host;
                    if (host == null || !host.activeInHierarchy) continue;

                    // Vanilla HeroController.spellControl broadcasts QUAKE FALL END
                    // room-wide; Dung Defender's Tunneling L/R states transition to
                    // Quaked Out regardless of horizontal distance in the arena.
                    NotifyBoss(host);
                } catch (Exception e) {
                    Logger.Warn($"Could not notify {entity.Type} of a remote quake impact: {e}");
                }
            }
        } catch (Exception e) {
            Logger.Warn($"Could not process a remote quake impact: {e}");
        }
    }

    /// <summary>
    /// Disables quake hitboxes after the native burst window while leaving the visual effect alive.
    /// </summary>
    /// <param name="quakeObj">The instantiated quake effect.</param>
    internal static void DisableQuakeHitboxesAfterDelay(GameObject quakeObj) {
        if (quakeObj == null || MonoBehaviourUtil.Instance == null) return;

        try {
            MonoBehaviourUtil.Instance.StartCoroutine(DisableHitboxesCoroutine(quakeObj));
        } catch (Exception e) {
            Logger.Warn($"Could not schedule remote quake hitbox cleanup: {e}");
        }
    }

    private static void ActivateHitbox(GameObject hitbox) {
        if (hitbox == null) return;

        hitbox.SetActive(true);
        hitbox.layer = 17;
        // Instantiate already copied the source prefab's tag. Preserve it, including "Hero Spell".
        foreach (var collider in hitbox.GetComponents<Collider2D>()) {
            if (collider != null) collider.enabled = true;
        }
    }

    private static IEnumerator DisableHitboxesCoroutine(GameObject quakeObj) {
        yield return new WaitForSeconds(HitboxDuration);
        if (quakeObj == null) yield break;

        try {
            DisableHitbox(quakeObj.FindGameObjectInChildren("Hit L"));
            DisableHitbox(quakeObj.FindGameObjectInChildren("Hit R"));
        } catch (Exception e) {
            Logger.Warn($"Could not disable remote quake hitboxes: {e}");
        }
    }

    private static void DisableHitbox(GameObject hitbox) {
        if (hitbox == null) return;

        foreach (var collider in hitbox.GetComponents<Collider2D>()) {
            if (collider != null) collider.enabled = false;
        }
        hitbox.SetActive(false);
    }

    private static void NotifyBoss(GameObject host) {
        // A single traversal also prevents a root FSM from receiving QUAKE twice.
        foreach (var fsm in host.GetComponentsInChildren<PlayMakerFSM>(false)) {
            if (fsm == null || !fsm.enabled) continue;

            var sent = false;
            if (fsm.gameObject == host) {
                var eventName = FindQuakeTransition(fsm);
                if (eventName != null) {
                    fsm.SendEvent(eventName);
                    sent = true;
                }
            }

            if (!sent && (fsm.FsmName == "Stun" || fsm.FsmName == "Dung Defender") && ListensForQuake(fsm)) {
                fsm.SendEvent("QUAKE");
            }
        }
    }

    private static string FindQuakeTransition(PlayMakerFSM fsm) {
        var state = fsm.Fsm?.ActiveState;
        if (state == null) return null;

        if (state.Transitions != null) {
            foreach (var transition in state.Transitions) {
                if (IsQuakeEvent(transition.EventName)) return transition.EventName;
            }
        }

        if (!IsUndergroundState(fsm.ActiveStateName) || fsm.Fsm.GlobalTransitions == null) return null;
        foreach (var transition in fsm.Fsm.GlobalTransitions) {
            if (IsQuakeEvent(transition.EventName)) return transition.EventName;
        }

        return null;
    }

    private static bool ListensForQuake(PlayMakerFSM fsm) {
        var state = fsm.Fsm?.ActiveState;
        if (state?.Transitions != null) {
            foreach (var transition in state.Transitions) {
                if (transition.EventName == "QUAKE") return true;
            }
        }

        if (fsm.Fsm.GlobalTransitions == null) return false;
        foreach (var transition in fsm.Fsm.GlobalTransitions) {
            if (transition.EventName == "QUAKE") return true;
        }

        return false;
    }

    private static bool IsQuakeEvent(string eventName) {
        return eventName == "QUAKE" || eventName == "QUAKE HIT" || eventName == "QUAKE FALL END";
    }

    private static bool IsUndergroundState(string stateName) {
        if (string.IsNullOrEmpty(stateName)) return false;

        foreach (var token in UndergroundStateTokens) {
            if (stateName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }

        return false;
    }
}
