using System;
using System.Collections.Generic;
using Modding;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HollowDuet.BossHealthBar;

public sealed class BossHealthBarMod : Mod, IGlobalSettings<BossBarSettings>, IMenuMod
{
    internal static BossBarSettings Settings { get; private set; } = new();

    private GameObject? hostGo;

    public BossHealthBarMod() : base("SilksongBossHealthBar") { }

    public override string GetVersion() => "1.1.1-hk";

    public void OnLoadGlobal(BossBarSettings s) => Settings = s ?? new BossBarSettings();

    public BossBarSettings OnSaveGlobal() => Settings;

    public override void Initialize()
    {
        if (hostGo != null) return;
        hostGo = new GameObject("SilksongBossHealthBar_Host");
        hostGo.AddComponent<BossBarController>();
        Object.DontDestroyOnLoad(hostGo);
        Log($"Initialized v{GetVersion()} (toggle key: {Settings.ToggleKey})");
    }

    public bool ToggleButtonInsideMenu => false;

    public List<IMenuMod.MenuEntry> GetMenuData(IMenuMod.MenuEntry? toggleButtonEntry)
    {
        var scaleValues = new[] { "0.8x", "0.9x", "1.0x", "1.15x", "1.3x" };
        var scaleFloats = new[] { 0.8f, 0.9f, 1.0f, 1.15f, 1.3f };

        return new List<IMenuMod.MenuEntry>
        {
            new(
                "Boss 血条 / Boss Health Bar",
                new[] { "关闭 / Off", "开启 / On" },
                "局内可按 F8 随时开关 / Press F8 in-game to toggle.",
                i => Settings.Enabled = i == 1,
                () => Settings.Enabled ? 1 : 0),
            new(
                "显示精确血量 / Exact HP",
                new[] { "关闭 / Off", "开启 / On" },
                "显示当前血量与最大血量 (如 1240 / 1800)",
                i => Settings.ShowExactHp = i == 1,
                () => Settings.ShowExactHp ? 1 : 0),
            new(
                "显示百分比 / Percentage",
                new[] { "关闭 / Off", "开启 / On" },
                "显示剩余血量百分比",
                i => Settings.ShowPercentage = i == 1,
                () => Settings.ShowPercentage ? 1 : 0),
            new(
                "显示受击伤害 / Damage Delta",
                new[] { "关闭 / Off", "开启 / On" },
                "受击时短暂显示本次或连击伤害",
                i => Settings.ShowDamageDelta = i == 1,
                () => Settings.ShowDamageDelta ? 1 : 0),
            new(
                "血条缩放 / UI Scale",
                scaleValues,
                "调整底部 Boss 血条的整体缩放比例",
                i => Settings.UiScale = scaleFloats[Mathf.Clamp(i, 0, scaleFloats.Length - 1)],
                () =>
                {
                    var best = 2;
                    var bestDist = float.MaxValue;
                    for (var idx = 0; idx < scaleFloats.Length; idx++)
                    {
                        var d = Math.Abs(scaleFloats[idx] - Settings.UiScale);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = idx;
                        }
                    }
                    return best;
                })
        };
    }
}
