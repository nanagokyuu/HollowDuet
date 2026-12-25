#if HK1578
extern alias Silksong;
extern alias SilksongPM;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HornetInHallownest.Bootstrap;
using HornetInHallownest.Util;
using MonoMod.RuntimeDetour;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HornetInHallownest.Modules.Hkmp;

// Catalogs Hornet's Silksong tool projectile prefabs identically on both Knight and Hornet clients
// so thrown tools (pins, tacks, sting shards, cogflies, curveclaws, rings, silkshot, etc.) can be
// mirrored visually to remote players without gameplay side effects.
internal sealed class ToolProjectileCatalog {
    private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private readonly Dictionary<GameObject, uint> hashByPrefab = new(ReferenceComparer<GameObject>.Instance);
    private readonly Dictionary<uint, GameObject> prefabByHash = new();
    private bool loaded;

    internal void EnsureLoaded() {
        if (loaded) return;

        try {
            if (Silksong::ToolItemManager.SilentInstance == null) {
                SilksongBootstrap.Ensure();
                ToolItemManagerBootstrap.Ensure();
            }
        } catch (Exception e) {
            Log.ErrorOnce("hkmp-proj-bootstrap", $"[hkmp] ToolItemManager bootstrap failed for projectile sync: {e.Message}");
            return;
        }

        var queue = new Queue<(GameObject prefab, int depth)>();
        var visited = new HashSet<GameObject>(ReferenceComparer<GameObject>.Instance);

        void Enqueue(GameObject? go, int depth) {
            if (!go || !visited.Add(go)) return;
            // Skip scene-instantiated live objects; keep prefab assets (inactive roots with no loaded scene).
            if (go.scene.IsValid()) return;
            queue.Enqueue((go, depth));
        }

        // 1. Collect ThrowPrefabs from all Silksong tools (all subclasses: Basic, States, CycleState, ToggleState, etc.).
        var tools = Silksong::ToolItemManager.GetAllTools();
        if (tools != null) {
            foreach (var tool in tools) {
                if (!tool) continue;
                try {
                    Enqueue(tool.Usage.ThrowPrefab, 0);
                } catch {
                    // Some synthetic/non-throwing tools may not have Usage initialized.
                }
                CollectUsagePrefabs(tool, go => Enqueue(go, 0));
            }
        }

        // 2. Collect tool/skill spawned prefabs referenced by Hero_Hornet's PlayMaker FSMs (e.g. Silkshot, Rosary Cannon).
        try {
            var heroPrefab = HornetSpawner.HeroPrefab;
            if (heroPrefab) {
                foreach (var fsm in heroPrefab.GetComponentsInChildren<SilksongPM::PlayMakerFSM>(true)) {
                    if (!fsm) continue;
                    var fsmName = fsm.FsmName ?? "";
                    if (fsmName.IndexOf("Tool", StringComparison.OrdinalIgnoreCase) < 0 &&
                        fsmName.IndexOf("Silk", StringComparison.OrdinalIgnoreCase) < 0 &&
                        fsmName.IndexOf("Shot", StringComparison.OrdinalIgnoreCase) < 0 &&
                        fsmName.IndexOf("Cannon", StringComparison.OrdinalIgnoreCase) < 0 &&
                        fsmName.IndexOf("Throw", StringComparison.OrdinalIgnoreCase) < 0 &&
                        fsmName.IndexOf("Crest", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    CollectFsmPrefabs(fsm, go => Enqueue(go, 0));
                }
            }
        } catch (Exception e) {
            Log.ErrorOnce("hkmp-proj-hero", $"[hkmp] HeroPrefab tool scan warning: {e.Message}");
        }

        // 3. BFS up to depth 2 to capture sub-projectiles (e.g. individual tacks, shards, burst pins, explosions).
        while (queue.Count > 0) {
            var (prefab, depth) = queue.Dequeue();
            if (!prefab) continue;
            if (prefab.GetComponentInChildren<Renderer>(true) != null && !string.IsNullOrEmpty(prefab.name)) {
                var hash = HashName(prefab.name);
                if (!hashByPrefab.ContainsKey(prefab)) {
                    hashByPrefab[prefab] = hash;
                    if (!prefabByHash.ContainsKey(hash)) prefabByHash[hash] = prefab;
                }
            }

            if (depth >= 2) continue;

            foreach (var fsm in prefab.GetComponentsInChildren<SilksongPM::PlayMakerFSM>(true)) {
                if (fsm) CollectFsmPrefabs(fsm, go => Enqueue(go, depth + 1));
            }

            foreach (var mb in prefab.GetComponentsInChildren<MonoBehaviour>(true)) {
                if (!mb) continue;
                var type = mb.GetType();
                // Only inspect Silksong assembly scripts for spawned sub-prefabs.
                if (type.Assembly != typeof(Silksong::ToolItem).Assembly) continue;
                foreach (var field in type.GetFields(AllInstance)) {
                    var ft = field.FieldType;
                    if (ft == typeof(GameObject)) {
                        if (field.GetValue(mb) is GameObject childPrefab && childPrefab && childPrefab != prefab)
                            Enqueue(childPrefab, depth + 1);
                    } else if (ft == typeof(GameObject[])) {
                        if (field.GetValue(mb) is GameObject[] arr) {
                            foreach (var item in arr)
                                if (item && item != prefab) Enqueue(item, depth + 1);
                        }
                    } else if (typeof(IList).IsAssignableFrom(ft) && ft.IsGenericType &&
                               ft.GetGenericArguments()[0] == typeof(GameObject)) {
                        if (field.GetValue(mb) is IList list) {
                            foreach (var item in list)
                                if (item is GameObject go && go && go != prefab) Enqueue(go, depth + 1);
                        }
                    }
                }
            }
        }

        loaded = true;
        Log.Info($"[hkmp] ToolProjectileCatalog indexed {hashByPrefab.Count} tool/sub-projectile prefabs");
    }

    internal bool TryGetHash(GameObject prefab, out uint hash) {
        EnsureLoaded();
        return hashByPrefab.TryGetValue(prefab, out hash);
    }

    internal bool TryGetPrefab(uint hash, out GameObject prefab) {
        EnsureLoaded();
        return prefabByHash.TryGetValue(hash, out prefab!);
    }

    private static void CollectUsagePrefabs(Silksong::ToolItem tool, Action<GameObject?> add) {
        var usageType = typeof(Silksong::ToolItem.UsageOptions);
        for (var t = tool.GetType(); t != null && t != typeof(ScriptableObject); t = t.BaseType) {
            foreach (var field in t.GetFields(AllInstance)) {
                var val = field.GetValue(tool);
                if (val == null) continue;
                if (field.FieldType == usageType) {
                    add(((Silksong::ToolItem.UsageOptions)val).ThrowPrefab);
                } else if (field.FieldType.IsArray) {
                    if (val is Array arr) {
                        foreach (var elem in arr) ExtractUsageFromContainer(elem, usageType, add);
                    }
                } else if (field.FieldType.Namespace == usageType.Namespace) {
                    ExtractUsageFromContainer(val, usageType, add);
                }
            }
        }
    }

    private static void ExtractUsageFromContainer(object? obj, Type usageType, Action<GameObject?> add) {
        if (obj == null) return;
        foreach (var f in obj.GetType().GetFields(AllInstance)) {
            if (f.FieldType != usageType) continue;
            if (f.GetValue(obj) is Silksong::ToolItem.UsageOptions opts)
                add(opts.ThrowPrefab);
        }
    }

    private static void CollectFsmPrefabs(SilksongPM::PlayMakerFSM fsm, Action<GameObject?> add) {
        try {
            var vars = fsm.FsmVariables;
            if (vars?.GameObjectVariables != null) {
                foreach (var v in vars.GameObjectVariables)
                    if (v != null && v.Value) add(v.Value);
            }
            var states = fsm.FsmStates;
            if (states == null) return;
            foreach (var state in states) {
                if (state?.Actions == null) continue;
                foreach (var action in state.Actions) {
                    if (action == null) continue;
                    var aName = action.GetType().Name;
                    if (aName.IndexOf("Spawn", StringComparison.OrdinalIgnoreCase) < 0 &&
                        aName.IndexOf("CreateObject", StringComparison.OrdinalIgnoreCase) < 0 &&
                        aName.IndexOf("Fling", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    foreach (var f in action.GetType().GetFields(AllInstance)) {
                        var val = f.GetValue(action);
                        if (val is GameObject go && go) {
                            add(go);
                        } else if (val is SilksongPM::HutongGames.PlayMaker.FsmGameObject fgo && fgo.Value) {
                            add(fgo.Value);
                        }
                    }
                }
            }
        } catch {
            // Ignore partially initialized FSM templates.
        }
    }

    private static uint HashName(string name) {
        var hash = 2166136261u;
        foreach (var c in name) hash = (hash ^ c) * 16777619u;
        return hash;
    }

    private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class {
        internal static readonly ReferenceComparer<T> Instance = new();
        public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
        public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
    }
}

internal readonly record struct ProjectileState(
    bool Active,
    bool Visible,
    uint PrefabHash,
    short X,
    short Y,
    short Z,
    ushort Rotation,
    short ScaleX,
    short ScaleY,
    byte ClipIndex) {
    private const int RotationBits = 10;
    // Note: HKMP PlayerUpdate.cs has a framing quirk when EffectInfo.Length % 8 is 0 or 7.
    // Keep ActivePayloadBits (132, mod 8 == 4) and InactivePayload (1, mod 8 == 1) clear of 0 and 7.
    private const int ActivePayloadBits = 1 + 1 + 32 + 3 * 16 + RotationBits + 2 * 16 + 8;
    private const float PositionStep = 1f / 32f;
    private const float ScaleStep = 1f / 256f;
    internal const byte NoClip = 255;

    internal static readonly bool[] InactivePayload = [false];

    internal static ProjectileState Capture(
        GameObject instance,
        uint prefabHash,
        Renderer? rootRenderer,
        tk2dSpriteAnimator? animator,
        out int frame) {
        frame = 0;
        var t = instance.transform;
        var pos = t.position;
        var rot = t.eulerAngles.z;
        var scale = t.lossyScale;
        var visible = !rootRenderer || rootRenderer!.enabled;
        byte clipIdx = NoClip;

        if (animator && animator!.CurrentClip is { } clip && animator.Library is { clips: { } clips }) {
            var idx = Array.IndexOf(clips, clip);
            if (idx >= 0 && idx < NoClip) {
                clipIdx = (byte)idx;
                frame = Math.Max(0, Math.Min(byte.MaxValue, animator.CurrentFrame));
            }
        }

        return new ProjectileState(
            true,
            visible,
            prefabHash,
            Quantize(pos.x, PositionStep),
            Quantize(pos.y, PositionStep),
            Quantize(pos.z, PositionStep),
            (ushort)(Mathf.RoundToInt(rot / 360f * (1 << RotationBits)) & ((1 << RotationBits) - 1)),
            Quantize(scale.x, ScaleStep),
            Quantize(scale.y, ScaleStep),
            clipIdx);
    }

    internal bool[] Encode() {
        if (!Active) return InactivePayload;
        return new BitWriter(ActivePayloadBits)
            .Write(true)
            .Write(Visible)
            .Write(PrefabHash, 32)
            .Write((ushort)X, 16)
            .Write((ushort)Y, 16)
            .Write((ushort)Z, 16)
            .Write(Rotation, RotationBits)
            .Write((ushort)ScaleX, 16)
            .Write((ushort)ScaleY, 16)
            .Write(ClipIndex, 8)
            .ToArray();
    }

    internal static ProjectileState Decode(bool[]? payload) {
        if (payload == null || payload.Length == 0 || !payload[0]) return default;
        if (payload.Length < ActivePayloadBits) return default;
        var r = new BitReader(payload);
        var active = r.ReadBool();
        if (!active) return default;
        return new ProjectileState(
            true,
            r.ReadBool(),
            r.Read(32),
            (short)r.Read(16),
            (short)r.Read(16),
            (short)r.Read(16),
            (ushort)r.Read(RotationBits),
            (short)r.Read(16),
            (short)r.Read(16),
            (byte)r.Read(8));
    }

    internal Vector3 WorldPosition => new(X * PositionStep, Y * PositionStep, Z * PositionStep);
    internal Quaternion WorldRotation => Quaternion.Euler(0f, 0f, Rotation * 360f / (1 << RotationBits));
    internal Vector2 WorldScale => new(ScaleX * ScaleStep, ScaleY * ScaleStep);

    private static short Quantize(float value, float step) =>
        (short)Mathf.Clamp(Mathf.RoundToInt(value / step), short.MinValue, short.MaxValue);
}

// Tracks active local Hornet tool projectiles spawned via Silksong.ObjectPool.Spawn and streams
// compact visual updates over HKMP animation entries.
internal sealed class LocalProjectileTracker : IDisposable {
    internal const int ProjectileBase = 0xF800;
    internal const int MaxSlots = 24;
    private const float UpdateInterval = 1f / 30f;

    private sealed class Slot {
        internal GameObject? Instance;
        internal uint PrefabHash;
        internal Renderer? RootRenderer;
        internal tk2dSpriteAnimator? Animator;
        internal ProjectileState? LastSent;
        internal int LastFrame;
        internal bool PendingReset;
        internal float NextSendAt;
        internal uint Generation;
    }

    private readonly ToolProjectileCatalog catalog;
    private readonly Func<bool> canSend;
    private readonly Hook spawnHook;
    private readonly Slot[] slots = new Slot[MaxSlots];
    private uint nextGeneration;

    internal LocalProjectileTracker(ToolProjectileCatalog catalog, Func<bool> canSend) {
        this.catalog = catalog;
        this.canSend = canSend;
        for (var i = 0; i < MaxSlots; i++) slots[i] = new Slot();

        var spawnMethod = typeof(Silksong::ObjectPool).GetMethod(
            nameof(Silksong::ObjectPool.Spawn),
            BindingFlags.Public | BindingFlags.Static,
            null,
            [typeof(GameObject), typeof(Transform), typeof(Vector3), typeof(Quaternion), typeof(bool)],
            null)!;
        spawnHook = new Hook(spawnMethod, OnObjectPoolSpawn);
    }

    private GameObject? OnObjectPoolSpawn(
        Func<GameObject, Transform?, Vector3, Quaternion, bool, GameObject?> orig,
        GameObject prefab,
        Transform? parent,
        Vector3 position,
        Quaternion rotation,
        bool stealActiveSpawned) {
        var spawned = orig(prefab, parent, position, rotation, stealActiveSpawned);
        if (spawned && prefab && canSend() && catalog.TryGetHash(prefab, out var hash))
            Track(spawned, hash);
        return spawned;
    }

    private void Track(GameObject instance, uint prefabHash) {
        // Reuse existing slot if the same pooled instance respawned before Update noticed deactivation.
        var freeIndex = -1;
        var oldestIndex = 0;
        var oldestGen = uint.MaxValue;
        for (var i = 0; i < MaxSlots; i++) {
            var s = slots[i];
            if (ReferenceEquals(s.Instance, instance)) {
                AssignSlot(s, instance, prefabHash);
                return;
            }
            if (!s.Instance) {
                if (freeIndex < 0) freeIndex = i;
            } else if (s.Generation < oldestGen) {
                oldestGen = s.Generation;
                oldestIndex = i;
            }
        }

        AssignSlot(slots[freeIndex >= 0 ? freeIndex : oldestIndex], instance, prefabHash);
    }

    private void AssignSlot(Slot slot, GameObject instance, uint prefabHash) {
        slot.PendingReset = slot.LastSent.HasValue;
        slot.Instance = instance;
        slot.PrefabHash = prefabHash;
        slot.RootRenderer = ToolProjectileHelpers.ResolvePrimaryRenderer(instance);
        slot.Animator = ToolProjectileHelpers.ResolvePrimaryAnimator(instance);
        slot.LastSent = null;
        slot.LastFrame = -1;
        slot.NextSendAt = 0f;
        slot.Generation = ++nextGeneration;
    }

    internal void SendUpdates(Action<ushort, int, bool[]> send) {
        var now = Time.unscaledTime;
        for (var i = 0; i < MaxSlots; i++) {
            var s = slots[i];
            if (s.Instance == null) continue;
            if (!s.Instance || !s.Instance.activeInHierarchy) {
                if (s.LastSent.HasValue || s.PendingReset)
                    send((ushort)(ProjectileBase + i), 0, ProjectileState.InactivePayload);
                ClearSlot(s);
                continue;
            }

            if (now < s.NextSendAt) continue;
            var state = ProjectileState.Capture(s.Instance, s.PrefabHash, s.RootRenderer, s.Animator, out var frame);
            var pausedFrameChanged = s.Animator && !s.Animator!.Playing &&
                                     state.ClipIndex != ProjectileState.NoClip && s.LastFrame != frame;
            if (s.PendingReset || s.LastSent != state || pausedFrameChanged) {
                if (s.PendingReset) {
                    send((ushort)(ProjectileBase + i), 0, ProjectileState.InactivePayload);
                    s.PendingReset = false;
                }
                s.LastSent = state;
                s.LastFrame = frame;
                send((ushort)(ProjectileBase + i), frame, state.Encode());
            }
            s.NextSendAt = now + UpdateInterval;
        }
    }

    internal void ForceResendActive() {
        for (var i = 0; i < MaxSlots; i++) {
            var s = slots[i];
            if (s.Instance && s.Instance.activeInHierarchy) {
                s.LastSent = null;
                s.NextSendAt = 0f;
            }
        }
    }

    internal void ClearAll(Action<ushort, int, bool[]>? send) {
        for (var i = 0; i < MaxSlots; i++) {
            var s = slots[i];
            if (s.LastSent.HasValue || s.PendingReset)
                send?.Invoke((ushort)(ProjectileBase + i), 0, ProjectileState.InactivePayload);
            ClearSlot(s);
        }
    }

    private static void ClearSlot(Slot s) {
        s.Instance = null;
        s.PrefabHash = 0;
        s.RootRenderer = null;
        s.Animator = null;
        s.LastSent = null;
        s.LastFrame = -1;
        s.PendingReset = false;
        s.NextSendAt = 0f;
    }

    public void Dispose() {
        ClearAll(null);
        spawnHook.Dispose();
    }
}

// Visual-only clones of one remote Hornet's thrown tools.
internal sealed class RemoteProjectiles {
    private sealed class RemoteSlot {
        internal GameObject? Instance;
        internal uint PrefabHash;
        internal Renderer? RootRenderer;
        internal tk2dSpriteAnimator? Animator;
        internal TrailRenderer[] Trails = [];
        internal int LastClipIndex = -1;
        internal int LastFrame = -1;
        internal readonly List<(Renderer renderer, bool originalForceRenderingOff)> Renderers = [];
    }

    private readonly ToolProjectileCatalog catalog;
    private readonly GameObject worldRoot;
    private readonly RemoteSlot[] slots = new RemoteSlot[LocalProjectileTracker.MaxSlots];
    private bool hidden;

    internal RemoteProjectiles(ToolProjectileCatalog catalog) {
        this.catalog = catalog;
        worldRoot = new GameObject("Hornet Projectiles (world)");
        Object.DontDestroyOnLoad(worldRoot);
        for (var i = 0; i < slots.Length; i++) slots[i] = new RemoteSlot();
    }

    internal void Apply(int slotIndex, int frame, bool[]? payload) {
        if (slotIndex < 0 || slotIndex >= slots.Length) return;
        var slot = slots[slotIndex];
        var state = ProjectileState.Decode(payload);
        if (!state.Active) {
            if (slot.Instance) slot.Instance!.SetActive(false);
            slot.LastClipIndex = -1;
            slot.LastFrame = -1;
            return;
        }

        if (!slot.Instance || slot.PrefabHash != state.PrefabHash) {
            if (!catalog.TryGetPrefab(state.PrefabHash, out var prefab)) {
                Log.ErrorOnce($"hkmp-proj-missing:{state.PrefabHash:X8}",
                    $"[hkmp] remote tool projectile {state.PrefabHash:X8} not found in local catalog");
                return;
            }
            RebuildSlot(slot, prefab, state.PrefabHash);
        }

        var clone = slot.Instance!;
        var wasActive = clone.activeSelf;
        clone.transform.SetPositionAndRotation(state.WorldPosition, state.WorldRotation);
        var scale = state.WorldScale;
        clone.transform.localScale = new Vector3(scale.x, scale.y, clone.transform.localScale.z);
        if (slot.RootRenderer) slot.RootRenderer!.enabled = state.Visible;
        if (!wasActive) {
            foreach (var tr in slot.Trails)
                if (tr) tr.Clear();
            clone.SetActive(true);
            slot.LastClipIndex = -1;
            slot.LastFrame = -1;
        }

        if (slot.Animator && state.ClipIndex != ProjectileState.NoClip &&
            slot.Animator!.Library is { clips: { } clips } && state.ClipIndex < clips.Length) {
            if (!wasActive || slot.LastClipIndex != state.ClipIndex) {
                slot.Animator.PlayFromFrame(clips[state.ClipIndex], frame);
                slot.LastClipIndex = state.ClipIndex;
                slot.LastFrame = frame;
            } else if (!slot.Animator.Playing && slot.LastFrame != frame) {
                slot.Animator.SetFrame(frame);
                slot.LastFrame = frame;
            }
        }

        if (hidden) ApplyHidden(slot);
    }

    internal void SetHidden(bool hide) {
        hidden = hide;
        foreach (var slot in slots) {
            if (!slot.Instance) continue;
            if (hide) {
                ApplyHidden(slot);
            } else {
                foreach (var (renderer, origOff) in slot.Renderers)
                    if (renderer) renderer.forceRenderingOff = origOff;
            }
        }
    }

    internal void Destroy() {
        SetHidden(false);
        Object.Destroy(worldRoot);
        foreach (var slot in slots) {
            slot.Instance = null;
            slot.RootRenderer = null;
            slot.Animator = null;
            slot.Trails = [];
            slot.Renderers.Clear();
        }
    }

    private void RebuildSlot(RemoteSlot slot, GameObject prefab, uint prefabHash) {
        if (slot.Instance) Object.Destroy(slot.Instance);
        slot.Renderers.Clear();

        // Instantiate under an inactive temporary parent so Awake/OnEnable never fire before StripToVisuals.
        var tempHolder = new GameObject("TempStripHolder");
        tempHolder.SetActive(false);
        GameObject clone;
        try {
            clone = Object.Instantiate(prefab, tempHolder.transform, false);
            clone.name = $"{prefab.name} (remote)";
            RemoteEffects.StripToVisuals(clone);
            clone.SetActive(false);
            clone.transform.SetParent(worldRoot.transform, false);
        } finally {
            Object.Destroy(tempHolder);
        }

        slot.Instance = clone;
        slot.PrefabHash = prefabHash;
        slot.RootRenderer = ToolProjectileHelpers.ResolvePrimaryRenderer(clone);
        slot.Animator = ToolProjectileHelpers.ResolvePrimaryAnimator(clone);
        slot.Trails = clone.GetComponentsInChildren<TrailRenderer>(true);
        slot.LastClipIndex = -1;
        slot.LastFrame = -1;
        foreach (var r in clone.GetComponentsInChildren<Renderer>(true)) {
            if (r) slot.Renderers.Add((r, r.forceRenderingOff));
        }
    }

    private static void ApplyHidden(RemoteSlot slot) {
        foreach (var (renderer, _) in slot.Renderers)
            if (renderer) renderer.forceRenderingOff = true;
    }
}

internal static class ToolProjectileHelpers {
    internal static Renderer? ResolvePrimaryRenderer(GameObject go) {
        if (go.TryGetComponent<Renderer>(out var root) &&
            root is not ParticleSystemRenderer and not TrailRenderer)
            return root;
        Renderer? sole = null;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) {
            if (!r || r is ParticleSystemRenderer or TrailRenderer) continue;
            if (sole != null) return null; // ambiguous multi-mesh hierarchy
            sole = r;
        }
        return sole;
    }

    internal static tk2dSpriteAnimator? ResolvePrimaryAnimator(GameObject go) {
        if (go.TryGetComponent<tk2dSpriteAnimator>(out var root)) return root;
        var all = go.GetComponentsInChildren<tk2dSpriteAnimator>(true);
        return all.Length == 1 ? all[0] : null;
    }
}
#endif
