using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp;
using Hkmp.Util;
using HollowConnect.Core;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace HollowConnect;

// Warp replies already carry Value. Zero remains a normal grant. Denials
// have no scene, so earlier clients ignore them without changing the packet.
internal enum WarpResult { Granted, Disabled, RequesterBusy, TargetMissing, TargetBusy, CoolingDown, TryAgain }

public sealed partial class CoopRuntime {
    private sealed class WarpRequest {
        internal ushort Target;
        internal uint Serial, Round, Visit;
        internal int SceneHandle;
        internal float Deadline, RetryAt;
        internal bool RetryScheduled;
    }

    private const float WarpRequestWindow = 4;
    private const float WarpRetryDelay = .25f;
    private readonly TeammateWarpSequence teammateWarpSequence = new TeammateWarpSequence(new System.Random());
    private ushort? teammateWarpInFlight;

    private WarpRequest pendingWarp;
    private string warpNotice = "";
    private float warpNoticeUntil;

    private void ShowWarpNotice(string text) {
        Notice(text);
        warpNotice = text;
        warpNoticeUntil = Time.realtimeSinceStartup + 3;
    }

    private string ShowAndReturnWarpNotice(string text) {
        ShowWarpNotice(text);
        return text;
    }

    internal static string RandomTeammateWarpPrecheckMessage(
        bool connected,
        bool warpEnabled,
        bool canStartWarp,
        bool hasPendingWarp,
        out bool shouldShowNotice
    ) {
        if (!connected) { shouldShowNotice = false; return "请先加入联机房间"; }
        shouldShowNotice = true;
        if (!warpEnabled) return "房主未开启队友传送";
        if (!canStartWarp) return "当前无法传送，请等待操作或复位完成";
        if (hasPendingWarp) return "正在等待上一次传送，请稍后再按 F3";
        shouldShowNotice = false;
        return null;
    }

    internal static bool TrySelectExplicitWarpTarget(
        ushort selected,
        bool hasExplicitSelection,
        IReadOnlyCollection<ushort> available,
        out ushort target
    ) {
        if (hasExplicitSelection && available != null && available.Contains(selected)) {
            target = selected;
            return true;
        }
        target = 0;
        return false;
    }

    internal string RequestTeammateWarpShortcut() {
        if (TryAcceptActiveBossInvite(out var inviteResult)) return inviteResult;
        var blocked = RandomTeammateWarpPrecheckMessage(
            Connected, WarpEnabled, CanStartWarp, pendingWarp != null, out var shouldShowNotice);
        if (blocked != null) return shouldShowNotice ? ShowAndReturnWarpNotice(blocked) : blocked;

        var available = AvailableWarpTeammates().Distinct().OrderBy(id => id).ToArray();
        if (available.Length == 0) {
            ClearTeammateWarpSequence();
            return ShowAndReturnWarpNotice("没有可传送的在线队友");
        }
        if (TrySelectExplicitWarpTarget(Selected, hasSelectedTeammate, available, out var explicitTarget)) {
            if (!BeginWarpRequest(explicitTarget)) return ShowAndReturnWarpNotice("已在等待该队友的传送回复");
            return ShowAndReturnWarpNotice("正在请求传送到已选队友：" + TeammateDisplayName(explicitTarget));
        }
        if (available.Length == 1) {
            Selected = available[0];
            BeginWarpRequest(available[0]);
            return ShowAndReturnWarpNotice("正在请求传送到队友：" + TeammateDisplayName(available[0]));
        }
        return RequestRandomTeammateWarp();
    }

    internal string RequestRandomTeammateWarp() {
        var blocked = RandomTeammateWarpPrecheckMessage(
            Connected, WarpEnabled, CanStartWarp, pendingWarp != null, out var shouldShowNotice);
        if (blocked != null) return shouldShowNotice ? ShowAndReturnWarpNotice(blocked) : blocked;

        var available = AvailableWarpTeammates().Distinct().OrderBy(id => id).ToArray();
        if (available.Length == 0) {
            ClearTeammateWarpSequence();
            return ShowAndReturnWarpNotice("没有可传送的在线队友");
        }
        teammateWarpSequence.Prepare(available);
        var target = teammateWarpSequence.CurrentTarget;
        Selected = target;
        teammateWarpInFlight = target;
        if (!BeginWarpRequest(target)) {
            teammateWarpInFlight = null;
            return ShowAndReturnWarpNotice("已在等待该队友的传送回复");
        }
        return ShowAndReturnWarpNotice("已按随机顺序请求传送到队友：" + TeammateDisplayName(target));
    }

    private void CompleteTeammateWarpSequenceTarget(ushort target) {
        if (teammateWarpInFlight != target) return;
        teammateWarpInFlight = null;
        teammateWarpSequence.Complete(target);
    }

    private void ClearTeammateWarpSequence() {
        teammateWarpSequence.Clear();
        teammateWarpInFlight = null;
    }
    private bool BeginWarpRequest(ushort target) {
        if (pendingWarp?.Target == target && IsCurrentWarp(pendingWarp) &&
            Time.realtimeSinceStartup < pendingWarp.Deadline) return false;
        pendingWarp = new WarpRequest {
            Target = target, Round = CoopContext.Epoch, Visit = CoopContext.LocalVisit,
            SceneHandle = UnitySceneManager.GetActiveScene().handle,
            Deadline = Time.realtimeSinceStartup + WarpRequestWindow
        };
        SendWarpRequest(pendingWarp);
        return true;
    }

    private void SendWarpRequest(WarpRequest request) {
        request.Serial = ++warpSerial;
        request.RetryScheduled = false;
        DebugEvent("warp-request", detail: "serial=" + request.Serial + " target=" + request.Target);
        Send(new Message { Kind = Kind.WarpRequest, Target = request.Target, Serial = request.Serial });
    }

    private bool IsCurrentWarp(WarpRequest request) => Connected && CanStartWarp &&
        request.Round == CoopContext.Epoch && request.Visit == CoopContext.LocalVisit &&
        request.SceneHandle == UnitySceneManager.GetActiveScene().handle;

    private void TickWarpRequest() {
        var request = pendingWarp;
        if (request == null) return;
        if (!IsCurrentWarp(request)) {
            if (teammateWarpInFlight == request.Target) teammateWarpInFlight = null;
            pendingWarp = null;
            warpNotice = "";
            DebugEvent("warp-request-cancelled");
            return;
        }
        if (!Peers.ContainsKey(request.Target)) {
            if (teammateWarpInFlight == request.Target) teammateWarpInFlight = null;
            pendingWarp = null;
            ShowWarpNotice("所选队友已不在房间");
            return;
        }
        var now = Time.realtimeSinceStartup;
        if (now >= request.Deadline) {
            if (teammateWarpInFlight == request.Target) teammateWarpInFlight = null;
            pendingWarp = null;
            DebugEvent("warp-request-expired", DebugEventSeverity.Warning);
            ShowWarpNotice(request.RetryAt > 0 ? "暂时无法传送，请稍后重试 F3 或 /tp" : "传送没有收到回复，请重试");
        } else if (request.RetryScheduled && now >= request.RetryAt) SendWarpRequest(request);
    }

    private void ReceiveWarpReply(Message reply) {
        var request = pendingWarp;
        if (request == null || reply.Serial != request.Serial || reply.Target != request.Target ||
            request.RetryScheduled || !IsCurrentWarp(request) || Time.realtimeSinceStartup >= request.Deadline) return;
        var result = (WarpResult)reply.Value;
        DebugEvent("warp-reply", detail: "serial=" + reply.Serial + " result=" + result);
        if (result == WarpResult.TryAgain) {
            if (request.RetryAt == 0) ShowWarpNotice("正在等待传送条件恢复…");
            request.RetryAt = Time.realtimeSinceStartup + WarpRetryDelay;
            request.RetryScheduled = true;
            return;
        }
        pendingWarp = null;
        if (result != WarpResult.Granted && teammateWarpInFlight == request.Target) teammateWarpInFlight = null;
        switch (result) {
            case WarpResult.Granted:
                if (reply.Serial <= handledWarp || string.IsNullOrEmpty(reply.Scene) || SceneUtil.IsNonGameplayScene(reply.Scene)) {
                    if (teammateWarpInFlight == request.Target) teammateWarpInFlight = null;
                    ShowWarpNotice("当前传送目的地不可用");
                    return;
                }
                CompleteTeammateWarpSequenceTarget(request.Target);
                warpNotice = "";
                StartTeammateWarp(reply);
                break;
            case WarpResult.Disabled: ShowWarpNotice("房主未开启队友传送"); break;
            case WarpResult.RequesterBusy: ShowWarpNotice("当前无法传送，请等待操作或复位完成"); break;
            case WarpResult.TargetMissing: ShowWarpNotice("所选队友已不在房间"); break;
            case WarpResult.CoolingDown: ShowWarpNotice("传送冷却中，请稍后重试"); break;
            default: ShowWarpNotice("当前传送目的地不可用"); break;
        }
    }

    private void StartTeammateWarp(Message message) {
        handledWarp = message.Serial;
        var travel = StartCoroutine(WarpTo(message));
        teammateWarp = changingScene ? travel : null;
    }
}
