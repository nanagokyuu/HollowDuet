#pragma warning disable CS1591
using System;
using Modding.Menu;

namespace Hkmp;

// Shared by the companion addon and the engine. Every state packet belongs to a
// particular party attempt and scene visit; retries must never accept old data.
public static class CoopContext {
    public static uint Epoch;
    public static uint LocalVisit;
    public static string LocalScene = "";
    public static bool Resetting;
    public static Func<bool> HostLocalWorldOnly;
    public static Func<bool> RoomSettingsLocked;
    public static Func<MenuScreen, Action, MenuScreen> HostRoomConfigurationMenu;
    public static bool LocalWorldOnly;
    public static Func<string> CaptureBossContext;
    public static Func<string, bool> ApplyBossContext;
    public static Action CommitBossContext;
    public static Action RestoreBossContext;
    public static Func<bool> BossTransitionReady;
    public static Action AwaitBossSettlement;
    public static Action ApplyBossEntityComplete;
    public static Func<bool> LocalRescueDown;
    public static Func<UnityEngine.GameObject> LivingBossTarget;
    public static Func<bool> FlexibleBossTargetingOn;
    public static Func<string> BossTargetSession;
    public static Func<UnityEngine.GameObject, int, bool, int> ChooseBossTarget;
    public static Func<int, UnityEngine.GameObject> BossTargetObject;
    public static Func<UnityEngine.GameObject, UnityEngine.GameObject> NearestEnemyTarget;
    public static Func<UnityEngine.GameObject, int> AttackSourcePlayer;
    public static Func<UnityEngine.GameObject, bool> NonCombatAttack;
    public static Func<bool> LocalObservation;
    public static Func<float> RemotePlayerOpacity;
    public static Func<ushort, UnityEngine.Color> PlayerNameColor;
    public static event Action PlayerVisualSettingsChanged;
    public static void RefreshPlayerVisuals() => PlayerVisualSettingsChanged?.Invoke();
    public static Func<double> BossHealthMultiplier;
    public static Action<ulong> BossDefeated;
    public static Action BossEncounter;
    public static Action<int, UnityEngine.GameObject> BossDamage;
    public static Func<string, bool> FinishRadianceIntro;
    public static Func<UnityEngine.GameObject> ActiveLocalHero;
    public static Func<bool> IsHornetActive;
    public static Func<bool> IsHornetDead;
    public static Func<UnityEngine.GameObject, bool> IsLocalHornetAttack;
    public static Func<UnityEngine.GameObject, bool> IsLocalHornetNailHit;
    public static Func<UnityEngine.Vector3, Action, bool> TryInterceptLocalHeroDeath;
    public static Action<UnityEngine.Vector3> OnLocalHeroRevived;
    public static Action<bool> SetLocalHeroHidden;
    public static Action<ushort, bool> SetRemoteHeroHidden;
    public static Action<UnityEngine.Vector3> OnLocalHeroWarped;
    // 参数: (targetGo, damageDealt, attackType, direction, multiplier, magnitudeMultiplier, isExtraDamage) -> 是否已作为非权威客户端副本命中转发
    public static Func<UnityEngine.GameObject, int, int, float, float, float, bool, bool> TryForwardClientEntityHit;
    public static Func<bool> IsHornetStateReady;
    public static Func<bool> IsHornetHazardRespawning;
    public static Func<bool> IsHornetControlReady;
    public static Func<bool> IsHornetOnGround;
    public static Action<bool> SetLocalHeroControlLocked;
    public static Action<bool> SendLocalHeroRoarEvent;
    public static Func<bool> IsCoopHeroSwitchBlocked;
    public static Func<UnityEngine.GameObject, int, bool> TryApplyLocalExtraDamage;
    public static Func<UnityEngine.Vector3?> ActiveLocalHeroGroundPosition;
    public static Func<int> ActiveLocalHeroHealth;
    public static Func<int> ActiveLocalHeroHealthBlue;
    public static void EnterScene(string scene) {
        LocalScene = scene;
        unchecked { LocalVisit++; }
    }
}
