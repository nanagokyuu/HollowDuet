using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Networking.Client;
using Hkmp.Networking.Packet.Data;
using Hkmp.Util;
using Modding;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace Hkmp.Game.Client.Entity.Component;

// Nightmare Grimm's intro controller and cameras live outside the boss entity.
// Once the authority has started the fight, a late entrant must not run that
// local intro or reactivate the native boss alongside its synced replica.
internal sealed class NightmareGrimmArenaComponent : EntityComponent {
    private const string SceneName = "GG_Grimm_Nightmare";
    private static readonly string[] IntroObjects = {
        "Appear Scene", "Cutscene Wall", "Grimm Appear", "Final Intro Flash",
        "Black Fader", "CameraLock Heart", "Pt Intro 1", "Pt Intro 2", "Pt Intro 3"
    };

    private readonly bool inArena;
    private readonly PlayMakerFSM control;
    private float next;
    private bool cameraPending;
    private bool previousStarted, receivedStarted, introSkipped;

    public NightmareGrimmArenaComponent(NetClient client, ulong id, HostClientPair<GameObject> objects) : base(client, id, objects) {
        var sceneObject = objects.Host != null ? objects.Host : objects.Client;
        inArena = sceneObject != null && sceneObject.scene.name == SceneName;
        if (inArena && objects.Host != null && objects.Host.scene.name == SceneName)
            control = objects.Host.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f != null && f.FsmName == "Control");
        if (inArena) MonoBehaviourUtil.Instance.OnUpdateEvent += Tick;
    }

    private void Tick() {
        if (!inArena || CoopContext.Resetting || Time.unscaledTime < next) return;
        next = Time.unscaledTime + .05f;
        if (IsControlled) {
            if (GameObject.Client == null || GameObject.Client.scene.name != SceneName) return;
            KeepNativeBossInactive();
            if (receivedStarted && !introSkipped && TrySkipIntro()) introSkipped = true;
            RefreshCamera();
            return;
        }

        var state = control == null ? null : control.ActiveStateName;
        // Latch the first active combat state for this host lifetime. In
        // particular, do not let a later dormant/death state retract the start.
        var started = previousStarted || GameObject.Host != null && GameObject.Host.activeInHierarchy &&
            GameObject.Host.scene.name == SceneName && control != null && control.gameObject.scene.name == SceneName &&
            control.Fsm.Started && !string.IsNullOrEmpty(state) &&
            state is not ("Init" or "Dormant" or "Sleep" or "Wait");
        if (started == previousStarted) return;
        previousStarted = started;
        var data = new EntityNetworkData { Type = EntityComponentType.NightmareGrimmArena };
        data.Packet.Write(started);
        SendData(data);
    }

    private bool TrySkipIntro() {
        var hero = HeroController.instance;
        var hornet = CoopContext.IsHornetActive?.Invoke() == true;
        var activeHero = hornet ? CoopContext.ActiveLocalHero?.Invoke() : hero == null ? null : hero.gameObject;
        if (activeHero == null || UnitySceneManager.GetActiveScene().name != SceneName || GameObject.Client == null) return false;

        var grimmControl = FindInScene("Grimm Control");
        if (grimmControl == null) return false;
        var appearScene = FindChild(grimmControl, "Appear Scene") ?? FindInScene("Appear Scene");

        // Stop the dedicated intro controllers before disabling their targets;
        // FSM exit actions can otherwise reactivate the native boss or a fader.
        StopIntroFsms(grimmControl);
        StopIntroFsms(appearScene);
        foreach (var name in IntroObjects) {
            DisableInArena(FindChild(grimmControl, name));
            DisableInArena(FindChild(appearScene, name));
            // Scope top-level/scene fallbacks to GG_Grimm_Nightmare so
            // Black Fader can never resolve to GameCameras' DontDestroyOnLoad Blanker.
            if (name != "Black Fader")
                DisableInArena(FindInScene(name));
        }

        var battleCamera = FindChild(grimmControl, "CameraLock Battle") ??
            FindChild(appearScene, "CameraLock Battle") ??
            FindInScene("CameraLock Battle");
        if (battleCamera != null) battleCamera.SetActive(true);
        KeepNativeBossInactive();
        ReleaseRoarLock();
        RestoreHeroControl(hero, hornet);
        cameraPending = true;
        return true;
    }

    private static GameObject FindInScene(string name) {
        var scene = UnitySceneManager.GetSceneByName(SceneName);
        if (!scene.IsValid() || !scene.isLoaded) return null;
        foreach (var root in scene.GetRootGameObjects()) {
            if (root == null) continue;
            if (root.name == name && root.scene.name == SceneName) return root;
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

    private static void StopIntroFsms(GameObject go) {
        if (go == null || go.scene.name != SceneName) return;
        foreach (var fsm in go.GetComponents<PlayMakerFSM>()) {
            if (fsm == null) continue;
            if (fsm.Fsm != null && fsm.Fsm.Started) fsm.Fsm.Stop();
            fsm.enabled = false;
        }
    }

    private static void DisableInArena(GameObject go) {
        if (go != null && go.scene.name == SceneName) go.SetActive(false);
    }

    private void KeepNativeBossInactive() {
        if (GameObject.Host != null && GameObject.Host.scene.name == SceneName && GameObject.Host.activeSelf)
            GameObject.Host.SetActive(false);
    }

    private static void ReleaseRoarLock() {
        HeroController.instance?.gameObject.LocateMyFSM("Roar Lock")?.SendEvent("ROAR EXIT");
        CoopContext.SendLocalHeroRoarEvent?.Invoke(false);
    }

    private static void RestoreHeroControl(HeroController hero, bool hornet) {
        var down = CoopContext.LocalRescueDown?.Invoke() == true;
        if (hornet) {
            var returning = CoopContext.IsHornetDead?.Invoke() == true || CoopContext.IsHornetHazardRespawning?.Invoke() == true;
            if (down || returning) return;
            if (PlayerData.instance != null) PlayerData.instance.SetBool("disablePause", false);
            CoopContext.SetLocalHeroControlLocked?.Invoke(false);
            return;
        }
        if (hero == null || down || hero.cState.dead || hero.cState.hazardDeath || hero.cState.hazardRespawning) return;
        if (PlayerData.instance != null) PlayerData.instance.SetBool("disablePause", false);
        hero.isHeroInPosition = true;
        hero.RegainControl();
        hero.StartAnimationControl();
        hero.AcceptInput();
    }

    private void RefreshCamera() {
        if (!cameraPending) return;
        var hero = HeroController.instance;
        var camera = GameCameras.instance?.cameraController;
        var hornet = CoopContext.IsHornetActive?.Invoke() == true;
        var activeHero = hornet ? CoopContext.ActiveLocalHero?.Invoke() : hero == null ? null : hero.gameObject;
        var controlReady = hornet
            ? CoopContext.IsHornetControlReady?.Invoke() == true
            : hero != null && hero.acceptingInput && !hero.controlReqlinquished;
        if (activeHero == null || UnitySceneManager.GetActiveScene().name != SceneName || camera == null || !controlReady ||
            !hornet && (hero.cState.hazardDeath || hero.cState.hazardRespawning) ||
            camera.mode == CameraController.CameraMode.FROZEN) return;

        // Warping can leave a disabled intro lock in CameraController's list.
        // Release only this arena's locks, then restore locks overlapping the
        // active hero (including CameraLock Battle) without running a boss FSM.
        var locks = ReflectionHelper.GetField<CameraController, List<CameraLockArea>>(camera, "lockZoneList");
        if (locks != null)
            foreach (var area in locks.ToArray())
                if (area != null && area.gameObject.scene.name == SceneName) camera.ReleaseLock(area);
        var areas = UnityEngine.Object.FindObjectsOfType<CameraLockArea>(true).Where(a =>
            a != null && a.gameObject.scene.name == SceneName && a.isActiveAndEnabled &&
            a.GetComponents<Collider2D>().Any(c => c != null && c.enabled && c.OverlapPoint(activeHero.transform.position)))
            .OrderBy(a => a.maxPriority).ToArray();
        foreach (var area in areas) camera.LockToArea(area);
        camera.SetMode(areas.Length == 0 ? CameraController.CameraMode.FOLLOWING : CameraController.CameraMode.LOCKED);
        cameraPending = false;
    }

    public override void InitializeHost() {
        previousStarted = receivedStarted = introSkipped = cameraPending = false;
        next = 0;
    }

    public override void Update(EntityNetworkData data, bool snapshot) {
        if (!IsControlled || !inArena) return;
        receivedStarted = data.Packet.ReadBool();
    }

    public override void Destroy() => MonoBehaviourUtil.Instance.OnUpdateEvent -= Tick;
}
