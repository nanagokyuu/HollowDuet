using System;
using System.Linq;
using HollowConnect.Core;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace HollowConnect;

public sealed partial class CoopRuntime {
    private const float BossInviteDuration = 15f;

    private sealed class PendingBossInvite {
        internal ushort InviterId;
        internal uint Serial;
        internal string InviterName, Scene, Label;
        internal float ExpiresAt;
    }

    private PendingBossInvite activeBossInvite;
    private uint bossInviteSerial;
    private int lastInvitedSceneHandle = int.MinValue;
    private string lastInvitedSequenceName = "";
    private int arrivedViaWarpSceneHandle = int.MinValue;
    private string arrivedViaWarpSceneName = "";
    private float arrivedViaWarpUntil;
    private GUIStyle bossInviteBoxStyle, bossInviteTitleStyle, bossInviteHintStyle;

    private bool HasActiveBossInvite => activeBossInvite != null && Time.unscaledTime < activeBossInvite.ExpiresAt;

    private void MarkArrivedViaTeammateWarp(string targetScene) {
        arrivedViaWarpSceneName = targetScene ?? "";
        arrivedViaWarpUntil = Time.unscaledTime + 30f;
        arrivedViaWarpSceneHandle = int.MinValue;
    }

    private static bool BossInviteSequenceActive() {
        try { return BossSequenceController.IsInSequence; }
        catch { return false; }
    }

    private static bool TryCaptureBossInvite(Message probe) {
        try { return BossTravel.Capture(probe); }
        catch { return false; }
    }

    private static bool IsGodhomeHubScene(string sceneName) =>
        sceneName == "GG_Atrium" || sceneName == "GG_Atrium_Roof" || sceneName == "GG_Workshop";

    private static bool IsNonBossGodhomeScene(string sceneName) {
        switch (sceneName) {
            case "GG_Atrium":
            case "GG_Atrium_Roof":
            case "GG_Workshop":
            case "GG_Spa":
            case "GG_Engine":
            case "GG_Engine_Root":
            case "GG_Engine_Prime":
            case "GG_Unn":
            case "GG_Wyrm":
            case "GG_Blue_Room":
            case "GG_Waterways":
            case "GG_Pipeway":
            case "GG_Land_of_Storms":
            case "GG_Unlock_Wastes":
            case "GG_End_Sequence":
                return true;
            default:
                return false;
        }
    }

    private void TickBossInvite() {
        if (activeBossInvite != null) {
            var invite = activeBossInvite;
            var inviterValid = Peers.TryGetValue(invite.InviterId, out var inviter) &&
                inviter.State != null && inviter.State.Scene == invite.Scene && Now - inviter.Seen < 3;
            if (Time.unscaledTime >= invite.ExpiresAt ||
                !Connected || !WarpEnabled || Observing || Down || Resetting || Returning ||
                UnitySceneManager.GetActiveScene().name == invite.Scene || !inviterValid) {
                activeBossInvite = null;
            }
        }

        if (activeBossInvite != null && CoopMod.Settings.AutoAcceptBossInvite && CanStartWarp &&
            pendingWarp == null && !InBossEncounter()) {
            TryAcceptActiveBossInvite(out _, autoAccepted: true);
        }

        if (!Connected || !WarpEnabled || !CanReceiveWarp || Down || Observing || Resetting || Returning || changingScene) return;
        if (!(api.ClientManager is Hkmp.Game.Client.ClientManager manager) || !manager.SceneSnapshotReady) return;

        var scene = UnitySceneManager.GetActiveScene();
        var sceneName = scene.name;
        if (sceneName == arrivedViaWarpSceneName && Time.unscaledTime < arrivedViaWarpUntil) {
            arrivedViaWarpSceneHandle = scene.handle;
            arrivedViaWarpSceneName = "";
            if (BossInviteSequenceActive()) {
                var warpedProbe = new Message { Scene = sceneName };
                if (TryCaptureBossInvite(warpedProbe) && !string.IsNullOrEmpty(warpedProbe.BossSequence))
                    lastInvitedSequenceName = warpedProbe.BossSequence;
            }
        }
        if (scene.handle == arrivedViaWarpSceneHandle || scene.handle == lastInvitedSceneHandle) return;

        var inSequence = BossInviteSequenceActive();
        if (!inSequence && IsGodhomeHubScene(sceneName)) lastInvitedSequenceName = "";
        if (string.IsNullOrEmpty(sceneName) || IsNonBossGodhomeScene(sceneName) ||
            !sceneName.StartsWith("GG_", StringComparison.Ordinal)) return;

        Message probe;
        if (inSequence) {
            probe = new Message { Scene = sceneName };
            if (!TryCaptureBossInvite(probe) || string.IsNullOrEmpty(probe.BossSequence)) return;
            // A Pantheon is advertised at its first boss. If a player joins
            // mid-sequence, a new sequence name still permits one fresh invite;
            // subsequent bosses in that same sequence must not spam the party.
            if (probe.BossIndex != 0 && probe.BossSequence == lastInvitedSequenceName) return;
            lastInvitedSequenceName = probe.BossSequence;
        } else {
            BossSceneController controller;
            try { controller = BossSceneController.Instance; }
            catch { return; }
            if (controller == null || controller.gameObject == null || controller.gameObject.scene.name != sceneName) return;
            probe = new Message { Scene = sceneName };
            if (!TryCaptureBossInvite(probe)) return;
            lastInvitedSequenceName = "";
        }

        var now = Now;
        if (!Peers.Values.Any(p => p.State != null && now - p.Seen < 2 &&
            p.State.Scene != sceneName && !Party.Observer(p.Life))) {
            lastInvitedSceneHandle = scene.handle;
            return;
        }

        var label = FormatBossInviteLabel(probe, sceneName);
        lastInvitedSceneHandle = scene.handle;
        Send(new Message {
            Kind = Kind.BossInvite,
            Serial = ++bossInviteSerial,
            Aux = string.IsNullOrEmpty(probe.BossSequence) ? 2u : 1u,
            Scene = sceneName,
            Key = label,
            BossSequence = probe.BossSequence,
            BossLevel = probe.BossLevel,
            BossBindings = probe.BossBindings,
            BossStatueKey = probe.BossStatueKey
        });
    }

    private static string FormatBossInviteLabel(Message probe, string sceneName) {
        if (!string.IsNullOrEmpty(probe.BossSequence)) {
            var label = probe.BossSequence;
            switch (probe.BossSequence) {
                case "Boss Sequence Tier 1": label = "大师万神殿"; break;
                case "Boss Sequence Tier 2": label = "艺术家万神殿"; break;
                case "Boss Sequence Tier 3": label = "贤者万神殿"; break;
                case "Boss Sequence Tier 4": label = "骑士万神殿"; break;
                case "Boss Sequence Tier 5": label = "圣巢万神殿"; break;
            }
            if (probe.BossBindings != 0) label += probe.BossBindings == 15 ? "（全束缚）" : "（束缚）";
            return label;
        }

        // Scene names are stable and readable even while the native controller
        // is still constructing its boss list. Use that list only as a fallback
        // for an unusually empty scene name.
        var bossName = sceneName ?? "";
        if (bossName.StartsWith("GG_", StringComparison.Ordinal)) bossName = bossName.Substring(3);
        if (bossName.EndsWith("_V", StringComparison.Ordinal)) bossName = bossName.Substring(0, bossName.Length - 2);
        bossName = bossName.Replace('_', ' ').Trim();
        if (bossName.Length == 0) {
            try {
                var controller = BossSceneController.Instance;
                if (controller != null && controller.bosses != null) {
                    var boss = controller.bosses.FirstOrDefault(b => b != null && !string.IsNullOrEmpty(b.name));
                    if (boss != null) bossName = boss.name.Replace('_', ' ').Trim();
                }
            } catch { }
        }
        if (bossName.Length == 0) bossName = sceneName ?? "";
        switch (probe.BossLevel) {
            case 0: return bossName + "（调谐）";
            case 1: return bossName + "（晋升）";
            case 2: return bossName + "（辐辉）";
            default: return bossName;
        }
    }

    private void ReceiveBossInvite(Message m) {
        if (!Connected || !WarpEnabled || m.Id == LocalId || Observing || Down || Resetting || Returning) return;
        if (string.IsNullOrEmpty(m.Scene) || UnitySceneManager.GetActiveScene().name == m.Scene || InBossEncounter()) return;

        activeBossInvite = new PendingBossInvite {
            InviterId = m.Id,
            Serial = m.Serial,
            InviterName = string.IsNullOrEmpty(m.Name) ? TeammateDisplayName(m.Id) : m.Name,
            Scene = m.Scene,
            Label = string.IsNullOrEmpty(m.Key) ? m.Scene : m.Key,
            ExpiresAt = Time.unscaledTime + BossInviteDuration
        };
        if (CoopMod.Settings.AutoAcceptBossInvite && CanStartWarp && pendingWarp == null) {
            TryAcceptActiveBossInvite(out _, autoAccepted: true);
        } else {
            Notice(activeBossInvite.InviterName + " 邀请加入【" + activeBossInvite.Label + "】 · 按 F3 接受 / " + CoopMod.Settings.GiveUpKey + " 忽略");
        }
    }

    private bool TryAcceptActiveBossInvite(out string result) {
        return TryAcceptActiveBossInvite(out result, autoAccepted: false);
    }

    private bool TryAcceptActiveBossInvite(out string result, bool autoAccepted) {
        if (!HasActiveBossInvite) {
            result = null;
            return false;
        }
        if (!Connected || !WarpEnabled || !CanStartWarp || pendingWarp != null) {
            result = ShowAndReturnWarpNotice("当前无法加入邀请，请稍后再按 F3");
            return true;
        }

        var invite = activeBossInvite;
        if (!Peers.TryGetValue(invite.InviterId, out var inviter) || inviter.State == null || inviter.State.Scene != invite.Scene) {
            activeBossInvite = null;
            result = null;
            return false;
        }

        activeBossInvite = null;
        Selected = invite.InviterId;
        hasSelectedTeammate = true;
        if (BeginWarpRequest(invite.InviterId)) {
            result = ShowAndReturnWarpNotice((autoAccepted ? "已自动接受 " : "正在加入 ") + invite.InviterName + " 的挑战：" + invite.Label);
        } else {
            result = ShowAndReturnWarpNotice("已在等待该队友的传送回复");
        }
        return true;
    }

    private void DismissActiveBossInvite() {
        if (activeBossInvite == null) return;
        activeBossInvite = null;
        ShowWarpNotice("已忽略神居挑战邀请");
    }

    private void ResetBossInvite() {
        activeBossInvite = null;
        lastInvitedSceneHandle = int.MinValue;
        lastInvitedSequenceName = "";
        arrivedViaWarpSceneHandle = int.MinValue;
        arrivedViaWarpSceneName = "";
        arrivedViaWarpUntil = 0;
    }

    private void DrawBossInviteBanner(GUIStyle baseStyle) {
        if (!Connected || !HasActiveBossInvite || Down || Observing || Resetting || Returning || debugPanel) return;
        var invite = activeBossInvite;
        var remain = Mathf.Max(1, Mathf.CeilToInt(invite.ExpiresAt - Time.unscaledTime));
        var width = Mathf.Min(520, Screen.width - 40);
        const float height = 54;
        var x = (Screen.width - width) * 0.5f;
        const float y = 24;

        if (bossInviteBoxStyle == null) bossInviteBoxStyle = new GUIStyle(GUI.skin.box);
        if (bossInviteTitleStyle == null) {
            bossInviteTitleStyle = new GUIStyle(baseStyle) {
                fontSize = 17,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false
            };
            bossInviteTitleStyle.normal.textColor = new Color(.96f, .91f, .80f, 1f);
        }
        if (bossInviteHintStyle == null) {
            bossInviteHintStyle = new GUIStyle(baseStyle) {
                fontSize = 14,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false
            };
            bossInviteHintStyle.normal.textColor = new Color(1f, .82f, .38f, 1f);
        }
        bossInviteTitleStyle.font = baseStyle.font;
        bossInviteHintStyle.font = baseStyle.font;

        var oldColor = GUI.color;
        GUI.color = new Color(.10f, .12f, .16f, .88f);
        GUI.Box(new Rect(x, y, width, height), GUIContent.none, bossInviteBoxStyle);
        GUI.color = Color.white;
        GUI.Label(new Rect(x + 12, y + 4, width - 24, 25),
            invite.InviterName + " 开启了【" + invite.Label + "】", bossInviteTitleStyle);
        GUI.Label(new Rect(x + 12, y + 29, width - 24, 21),
            "按 F3 加入同场挑战  ·  按 " + CoopMod.Settings.GiveUpKey + " 忽略（" + remain + "s）", bossInviteHintStyle);
        GUI.color = oldColor;
    }
}
