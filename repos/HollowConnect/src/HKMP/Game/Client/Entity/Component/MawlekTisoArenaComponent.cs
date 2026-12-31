using System.Linq;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using Modding;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace Hkmp.Game.Client.Entity.Component;

// Brooding Mawlek's local Battle Scene waits for the native body to land before
// crushing Tiso. On a replica that body is intentionally disabled, so the
// authority's verified crush/combat transition must release the local intro.
internal sealed class MawlekTisoArenaComponent : EntityComponent {
    private const string SceneName = "GG_Brooding_Mawlek_V";

    private readonly bool inArena;
    private PlayMakerFSM control;
    private float next;
    private float crushFallbackAt;
    private bool previousCrushed, receivedCrushed, applied;
    private bool tisoSeen, clientTisoSeen, crushSignalSent, battleReleased;

    public MawlekTisoArenaComponent(NetClient client, ulong id, HostClientPair<GameObject> objects) : base(client, id, objects) {
        var sceneObject = objects.Host != null ? objects.Host : objects.Client;
        inArena = sceneObject != null && sceneObject.scene.name == SceneName;
        if (inArena && objects.Host != null && objects.Host.scene.name == SceneName)
            control = FindMawlekControl(objects.Host);
        if (inArena) MonoBehaviourUtil.Instance.OnUpdateEvent += Tick;
    }

    private void Tick() {
        if (!inArena || CoopContext.Resetting || Time.unscaledTime < next) return;
        next = Time.unscaledTime + .05f;
        if (IsControlled) {
            if (UnitySceneManager.GetActiveScene().name != SceneName) return;
            KeepNativeBossInactive();
            if (!receivedCrushed) return;
            if (!applied) applied = TryApplyCrush();

            // A native CRUSHED transition can be missed during a late join or
            // a scene replay. Never leave an active Tiso behind indefinitely.
            if (crushFallbackAt > 0f && Time.unscaledTime >= crushFallbackAt) {
                var tiso = FindInScene("Tiso Boss");
                if (tiso != null && tiso.activeInHierarchy && !IsInState(tiso, "Crushed")) {
                    StopFsms(tiso);
                    tiso.SetActive(false);
                }
                ClearCrushWait();
                applied = true;
            }
            return;
        }
        ObserveHost();
    }

    private void ObserveHost() {
        if (previousCrushed) return;
        if (control == null && GameObject.Host != null && GameObject.Host.scene.name == SceneName)
            control = FindMawlekControl(GameObject.Host);

        var hostActive = GameObject.Host != null && GameObject.Host.scene.name == SceneName && GameObject.Host.activeInHierarchy;
        var crushed = false;

        var tiso = FindInScene("Tiso Boss");
        if (tiso != null) {
            // Do not treat Tiso's initially inactive intro object as a crush.
            if (tiso.activeInHierarchy) tisoSeen = true;
            crushed = IsCrushState(tiso) || tisoSeen && !tiso.activeInHierarchy && hostActive;
        } else if (tisoSeen && hostActive) {
            crushed = true;
        }

        if (!crushed) {
            var battle = FindInScene("Battle Scene");
            crushed = battle != null && battle.GetComponents<PlayMakerFSM>().Any(f =>
                f != null && f.FsmStates.Any(s => s.Name == "Crush Tiso") && IsPastCrushState(f.ActiveStateName));
        }

        if (!crushed) {
            var state = control == null ? null : control.ActiveStateName;
            crushed = hostActive && control != null && control.gameObject.scene.name == SceneName &&
                control.Fsm != null && control.Fsm.Started && !string.IsNullOrEmpty(state) &&
                state is not ("Init" or "Dormant" or "Sleep" or "Wait" or "Fall" or "Land" or "Intro");
        }

        if (!crushed) return;
        previousCrushed = true;
        var data = new EntityNetworkData { Type = EntityComponentType.MawlekTisoArena };
        data.Packet.Write(true);
        SendData(data);
    }

    private bool TryApplyCrush() {
        var tiso = FindInScene("Tiso Boss");
        var battle = FindInScene("Battle Scene");
        if (tiso == null && battle == null) return false;

        // Battle Scene is optional at this point (for example, during scene
        // teardown); only an existing stuck controller can block completion.
        var battleReady = battle == null || HandleBattleScene(battle);
        var tisoReady = true;
        if (tiso == null) {
            // If Tiso was already removed there is nothing left to animate.
            tisoReady = clientTisoSeen || battleReady;
        } else {
            clientTisoSeen = true;
            if (tiso.activeInHierarchy) {
                if (IsCrushState(tiso)) {
                    // After sending CRUSHED, wait for the corpse state (or the
                    // fallback below) rather than cutting off the exit anim.
                    tisoReady = !crushSignalSent || IsInState(tiso, "Crushed");
                } else {
                    var receiver = tiso.GetComponents<PlayMakerFSM>().FirstOrDefault(f => HasTransition(f, "CRUSHED"));
                    if (receiver != null) {
                        if (!crushSignalSent) {
                            receiver.SendEvent("CRUSHED");
                            crushSignalSent = true;
                            crushFallbackAt = Time.unscaledTime + 2.5f;
                        }
                        tisoReady = false;
                    } else {
                        // Late joiners can be before Roar End, where CRUSHED is
                        // not yet a valid transition. Remove only the decoy.
                        StopFsms(tiso);
                        tiso.SetActive(false);
                    }
                }
            }
        }

        if (!tisoReady || !battleReady) return false;
        ClearCrushWait();
        return true;
    }

    private bool HandleBattleScene(GameObject battle) {
        if (battle == null || battle.scene.name != SceneName) return false;
        if (battleReleased) return true;
        var ready = true;
        foreach (var fsm in battle.GetComponents<PlayMakerFSM>()) {
            if (fsm == null || fsm.Fsm == null) continue;
            var state = fsm.ActiveStateName;
            if (state == "Crush Tiso" || state == "Mawlek Fall") {
                var finished = fsm.Fsm.ActiveState?.Transitions?.FirstOrDefault(t =>
                    t != null && t.EventName == "FINISHED" && t.ToState == "Music");
                if (finished != null) fsm.SendEvent("FINISHED");
                else StopFsm(fsm);
                battleReleased = true;
                continue;
            }
            if (string.IsNullOrEmpty(state) || IsIntroState(state)) ready = false;
        }
        return ready || battleReleased;
    }

    private static bool IsPastCrushState(string state) => !string.IsNullOrEmpty(state) && !IsIntroState(state);

    private static bool IsIntroState(string state) => state is "Init" or "Intro" or "Battle Control" or "Tiso" or
        "Mawlek Fall" or "Crush Tiso" or "Wait" or "Start" or "Roar" or "Roar End" or "Dormant" or "Sleep";

    private static bool IsCrushState(GameObject tiso) => tiso != null && tiso.GetComponents<PlayMakerFSM>().Any(f =>
        f != null && (f.ActiveStateName == "Get Crushed" || f.ActiveStateName == "Crushed"));

    private static bool IsInState(GameObject go, string state) => go != null && go.GetComponents<PlayMakerFSM>().Any(f =>
        f != null && f.ActiveStateName == state);

    private static bool HasTransition(PlayMakerFSM fsm, string eventName) {
        if (fsm == null || fsm.Fsm == null) return false;
        var state = fsm.Fsm.ActiveState;
        return state?.Transitions?.Any(t => t != null && t.EventName == eventName) == true ||
            fsm.Fsm.GlobalTransitions?.Any(t => t != null && t.EventName == eventName) == true;
    }

    private static PlayMakerFSM FindMawlekControl(GameObject host) => host == null ? null :
        host.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f != null && f.FsmName == "Mawlek Control");

    private static GameObject FindInScene(string name) {
        var scene = UnitySceneManager.GetSceneByName(SceneName);
        if (!scene.IsValid() || !scene.isLoaded) return null;
        foreach (var root in scene.GetRootGameObjects()) {
            if (root == null || root.scene.name != SceneName) continue;
            if (root.name == name) return root;
            var child = FindChild(root, name);
            if (child != null) return child;
        }
        return null;
    }

    private static GameObject FindChild(GameObject root, string name) {
        if (root == null || root.scene.name != SceneName) return null;
        return root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t =>
            t != null && t.name == name && t.gameObject.scene.name == SceneName)?.gameObject;
    }

    private static void StopFsms(GameObject go) {
        if (go == null || go.scene.name != SceneName) return;
        foreach (var fsm in go.GetComponents<PlayMakerFSM>()) StopFsm(fsm);
    }

    private static void StopFsm(PlayMakerFSM fsm) {
        if (fsm == null) return;
        if (fsm.Fsm != null && fsm.Fsm.Started) fsm.Fsm.Stop();
        fsm.enabled = false;
    }

    private void KeepNativeBossInactive() {
        if (GameObject.Host != null && GameObject.Host.scene.name == SceneName && GameObject.Host.activeSelf)
            GameObject.Host.SetActive(false);
    }

    private void ClearCrushWait() {
        crushFallbackAt = 0f;
        crushSignalSent = false;
    }

    public override void InitializeHost() {
        previousCrushed = receivedCrushed = applied = false;
        tisoSeen = clientTisoSeen = crushSignalSent = battleReleased = false;
        crushFallbackAt = 0f;
        next = 0;
    }

    public override void Update(EntityNetworkData data, bool snapshot) {
        if (!IsControlled || !inArena) return;
        receivedCrushed = data.Packet.ReadBool();
    }

    public override void Destroy() => MonoBehaviourUtil.Instance.OnUpdateEvent -= Tick;
}
