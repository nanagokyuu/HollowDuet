#if HK1578
extern alias Silksong;
extern alias SilksongPM;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HornetInHallownest.Bootstrap;
using HornetInHallownest.Modules.Hk1578;
using HornetInHallownest.Util;
using MonoMod.RuntimeDetour;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HornetInHallownest.Modules.Hkmp;

internal enum RemoteToolsMode {
    Off = 0,
    Clean = 1,
    Full = 2
}

internal readonly record struct CatalogPrefab(GameObject Prefab, uint Hash, bool IsClutterEffect);

// Catalogs Hornet's Silksong tool projectile prefabs identically on both Knight and Hornet clients
// so thrown tools (cogflies, tacks, pins, curveclaws, rings, voltvessel/pimpillo bodies, silkshot, etc.)
// can be mirrored visually to remote players without gameplay side effects.
internal sealed class ToolProjectileCatalog {
    private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // Tiny transient hit/dust/spark VFX that should never consume projectile slots or evict real tools.
    private static readonly string[] IgnoredNoiseTokens = [
        "Dust", "Puff", "Hit", "Impact", "Shatter", "Spark", "Pt ", "PT_", "Blood", "Audio", "Sound", "Splash", "Ripple"
    ];

    // Large screen-cluttering secondary effects (lightning arcs, explosions, fire blasts, smoke clouds)
    // hidden in Clean mode (shown only in Full mode).
    internal static readonly string[] ClutterVfxTokens = [
        "Zap", "Lightning", "Bolt", "Arc", "Electric", "Shock",
        "Explo", "Blast", "Boom", "Flash", "Burst", "Flare",
        "Flame", "Fire", "Burn", "Smoke", "Cloud", "Fog", "Wave", "Beam", "Glow",
        "edge_lightning", "ClearEffectsDummy"
    ];

    // Explicit explosion/arc/VFX tokens that disqualify a prefab/child from being treated as a clean tool body
    // even if its name also contains a tool-body token (e.g. "lightning_bola_explode_hero", "Tool_dustpilo_explosion").
    private static readonly string[] ExplicitExplosionOrArcTokens = [
        "Explo", "Blast", "edge_lightning", "ClearEffectsDummy",
        "Flash", "Smoke", "Cloud", "Shatter", "Spark", "Burst", "Impact", "Puff"
    ];

    // Real Silksong tool body identifiers (e.g. "Tool Lightning Bola", "Lightning Bola Ball", "Tool Dust Bomb New",
    // "WebShot Fire Architect", "Clockwork Hatchling Pin", "Tool Barb Spine", Tacks, Pins, Rings, Sawblades).
    private static readonly string[] ToolBodyTokens = [
        "Bola", "Rod", "Bomb", "WebShot", "Conch", "Hatchling", "Cog",
        "Tack", "Barb", "Pin", "Boomerang", "Wheel", "Ring", "Rosary",
        "SpinBall", "Drill", "Saw", "Spine", "Harpoon", "Flier"
    ];

    private readonly Dictionary<GameObject, CatalogPrefab> entryByPrefab = new(ReferenceComparer<GameObject>.Instance);
    private readonly Dictionary<uint, CatalogPrefab> entryByHash = new();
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

        var queue = new Queue<(GameObject prefab, int depth, bool fromToolBody)>();
        var visited = new HashSet<GameObject>(ReferenceComparer<GameObject>.Instance);

        void Enqueue(GameObject? go, int depth, bool fromToolBody) {
            if (!go || !visited.Add(go)) return;
            // Skip scene-instantiated live objects; keep prefab assets (inactive roots with no loaded scene).
            if (go.scene.IsValid()) return;
            queue.Enqueue((go, depth, fromToolBody));
        }

        // 1. Collect ThrowPrefabs from all Silksong tools (all subclasses: Basic, States, CycleState, ToggleState, etc.).
        var tools = Silksong::ToolItemManager.GetAllTools();
        if (tools != null) {
            foreach (var tool in tools) {
                if (!tool) continue;
                try {
                    Enqueue(tool.Usage.ThrowPrefab, 0, fromToolBody: true);
                } catch {
                    // Some synthetic/non-throwing tools may not have Usage initialized.
                }
                CollectUsagePrefabs(tool, go => Enqueue(go, 0, fromToolBody: true));
            }
        }

        // 2. Collect tool/skill spawned prefabs from Hero_Hornet's PersonalObjectPools and tool FSMs
        // (e.g. Silkshot WebShot Fire*, Rosary Cannon, Tacks, Cogfly, Sting Shard).
        try {
            var heroPrefab = HornetSpawner.HeroPrefab;
            if (heroPrefab) {
                CollectPersonalObjectPools(heroPrefab, go => Enqueue(go, 1, fromToolBody: false));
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
                    CollectFsmPrefabs(fsm, go => Enqueue(go, 1, fromToolBody: false));
                }
            }
        } catch (Exception e) {
            Log.ErrorOnce("hkmp-proj-hero", $"[hkmp] HeroPrefab tool scan warning: {e.Message}");
        }

        // 3. BFS up to depth 2 to capture sub-projectiles (individual tacks, burst pins, spikes, and optional Full VFX).
        var cleanCount = 0;
        var clutterCount = 0;
        while (queue.Count > 0) {
            var (prefab, depth, fromToolBody) = queue.Dequeue();
            if (!prefab) continue;

            var name = prefab.name ?? "";
            var isKnownBody = IsToolBodyName(name);
            var isTinyNoise = depth > 0 && !isKnownBody && ContainsAnyToken(name, IgnoredNoiseTokens);
            if (!isTinyNoise && !string.IsNullOrEmpty(name) && prefab.GetComponentInChildren<Renderer>(true) != null) {
                // Depth-0 tool ThrowPrefabs and recognized tool bodies (e.g. Tool Lightning Bola, Lightning Bola Ball,
                // Tool Dust Bomb New, WebShot Fire*, Cogfly, Tacks, Pins, Curveclaw, Ring) are kept clean.
                // Secondary explosions/lightning arcs/flashes are marked as clutter so Clean mode hides them.
                var isClutter = !(depth == 0 && fromToolBody) && !isKnownBody && ContainsAnyToken(name, ClutterVfxTokens);
                var hash = HashName(name);
                if (!entryByPrefab.ContainsKey(prefab)) {
                    var entry = new CatalogPrefab(prefab, hash, isClutter);
                    entryByPrefab[prefab] = entry;
                    if (!entryByHash.ContainsKey(hash)) entryByHash[hash] = entry;
                    if (isClutter) clutterCount++;
                    else cleanCount++;
                }
            }

            if (depth >= 2 || isTinyNoise) continue;

            CollectPersonalObjectPools(prefab, go => Enqueue(go, depth + 1, fromToolBody: false));

            foreach (var fsm in prefab.GetComponentsInChildren<SilksongPM::PlayMakerFSM>(true)) {
                if (fsm) CollectFsmPrefabs(fsm, go => Enqueue(go, depth + 1, fromToolBody: false));
            }

            CollectSilksongScriptPrefabs(prefab, go => Enqueue(go, depth + 1, fromToolBody: false));
        }

        loaded = true;
        Log.Info($"[hkmp] ToolProjectileCatalog indexed {entryByPrefab.Count} prefabs ({cleanCount} clean bodies, {clutterCount} VFX-only)");
    }

    internal bool TryGetEntry(GameObject prefab, out CatalogPrefab entry) {
        EnsureLoaded();
        if (entryByPrefab.TryGetValue(prefab, out entry)) return true;
        if (prefab && !prefab.scene.IsValid() && !string.IsNullOrEmpty(prefab.name))
            return entryByHash.TryGetValue(HashName(prefab.name), out entry);
        entry = default;
        return false;
    }

    internal bool TryGetEntry(uint hash, out CatalogPrefab entry) {
        EnsureLoaded();
        return entryByHash.TryGetValue(hash, out entry);
    }

    internal static bool IsToolBodyName(string name) {
        if (string.IsNullOrEmpty(name)) return false;
        if (ContainsAnyToken(name, ExplicitExplosionOrArcTokens)) return false;
        return ContainsAnyToken(name, ToolBodyTokens);
    }

    internal static bool ContainsAnyToken(string name, string[] tokens) {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (var token in tokens)
            if (name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }

    private static void CollectPersonalObjectPools(GameObject root, Action<GameObject?> add) {
        try {
            foreach (var pool in root.GetComponentsInChildren<Silksong::PersonalObjectPool>(true)) {
                if (!pool || pool.startupPool == null) continue;
                foreach (var entry in pool.startupPool)
                    if (entry.prefab) add(entry.prefab);
            }
        } catch {
            // Ignore partially initialized pool templates.
        }
    }

    private static void CollectSilksongScriptPrefabs(GameObject prefab, Action<GameObject?> add) {
        var silksongAsm = typeof(Silksong::ToolItem).Assembly;
        foreach (var mb in prefab.GetComponentsInChildren<MonoBehaviour>(true)) {
            if (!mb) continue;
            var type = mb.GetType();
            if (type.Assembly != silksongAsm) continue;
            ScanObjectFieldsForPrefabs(mb, prefab, silksongAsm, add, nestedDepth: 0);
        }
    }

    private static void ScanObjectFieldsForPrefabs(
        object obj,
        GameObject ownerPrefab,
        Assembly silksongAsm,
        Action<GameObject?> add,
        int nestedDepth) {
        for (var t = obj.GetType(); t != null && t != typeof(MonoBehaviour) && t != typeof(object); t = t.BaseType) {
            if (t.Assembly != silksongAsm) continue;
            foreach (var field in t.GetFields(AllInstance)) {
                object? val;
                try {
                    val = field.GetValue(obj);
                } catch {
                    continue;
                }
                if (val == null) continue;
                InspectFieldValue(val, ownerPrefab, silksongAsm, add, nestedDepth);
            }
        }
    }

    private static void InspectFieldValue(
        object val,
        GameObject ownerPrefab,
        Assembly silksongAsm,
        Action<GameObject?> add,
        int nestedDepth) {
        if (val is GameObject go) {
            if (go && go != ownerPrefab) add(go);
            return;
        }
        if (val is Component comp) {
            if (comp && comp.gameObject && comp.gameObject != ownerPrefab && !comp.gameObject.scene.IsValid())
                add(comp.gameObject);
            return;
        }
        if (val is string || val is Object) return;

        if (val is IEnumerable enumerable) {
            if (nestedDepth >= 2) return;
            foreach (var elem in enumerable) {
                if (elem != null)
                    InspectFieldValue(elem, ownerPrefab, silksongAsm, add, nestedDepth + 1);
            }
            return;
        }

        // Recurse 1 level into serialized Silksong structs/classes (including elements of struct arrays like FlingObject[]).
        var vt = val.GetType();
        if (nestedDepth <= 1 && vt.Assembly == silksongAsm && !vt.IsPrimitive && !vt.IsEnum) {
            ScanObjectFieldsForPrefabs(val, ownerPrefab, silksongAsm, add, nestedDepth + 1);
        }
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

    // Read raw serialized Fsm/ActionData directly instead of FsmState.Actions, because on uninitialized prefab assets
    // FsmState.fsm is null and get_Actions throws NullReferenceException inside PlayMaker ActionData.LoadActions.
    private static void CollectFsmPrefabs(SilksongPM::PlayMakerFSM fsm, Action<GameObject?> add) {
        try {
            var rawFsm = fsm.FsmTemplate ? fsm.FsmTemplate.fsm : fsm.Fsm;
            if (rawFsm == null) return;

            var vars = rawFsm.Variables;
            if (vars?.GameObjectVariables != null) {
                foreach (var v in vars.GameObjectVariables)
                    if (v != null && v.Value) add(v.Value);
            }
            if (vars?.ArrayVariables != null) {
                foreach (var arr in vars.ArrayVariables)
                    ExtractFsmArrayPrefabs(arr, add);
            }

            var states = rawFsm.States;
            if (states == null) return;
            foreach (var state in states) {
                var actionData = state?.ActionData;
                if (actionData == null) continue;
                ExtractActionDataPrefabs(actionData, add);
            }
        } catch {
            // Ignore partially initialized FSM templates.
        }
    }

    private static readonly FieldInfo? AdUnityObjField =
        typeof(SilksongPM::HutongGames.PlayMaker.ActionData).GetField("unityObjectParams", AllInstance);
    private static readonly FieldInfo? AdFsmGoField =
        typeof(SilksongPM::HutongGames.PlayMaker.ActionData).GetField("fsmGameObjectParams", AllInstance);
    private static readonly FieldInfo? AdFsmObjField =
        typeof(SilksongPM::HutongGames.PlayMaker.ActionData).GetField("fsmObjectParams", AllInstance);
    private static readonly FieldInfo? AdFsmArrField =
        typeof(SilksongPM::HutongGames.PlayMaker.ActionData).GetField("fsmArrayParams", AllInstance);
    private static readonly FieldInfo? FsmArrObjRefsField =
        typeof(SilksongPM::HutongGames.PlayMaker.FsmArray).GetField("objectReferences", AllInstance);

    private static void ExtractActionDataPrefabs(SilksongPM::HutongGames.PlayMaker.ActionData actionData, Action<GameObject?> add) {
        if (AdUnityObjField?.GetValue(actionData) is List<Object> unityObjs) {
            foreach (var uo in unityObjs) AddUnityObjectPrefab(uo, add);
        }
        if (AdFsmGoField?.GetValue(actionData) is List<SilksongPM::HutongGames.PlayMaker.FsmGameObject> fsmGos) {
            foreach (var fgo in fsmGos)
                if (fgo != null && fgo.Value) add(fgo.Value);
        }
        if (AdFsmObjField?.GetValue(actionData) is List<SilksongPM::HutongGames.PlayMaker.FsmObject> fsmObjs) {
            foreach (var fo in fsmObjs)
                if (fo != null) AddUnityObjectPrefab(fo.Value, add);
        }
        if (AdFsmArrField?.GetValue(actionData) is List<SilksongPM::HutongGames.PlayMaker.FsmArray> fsmArrs) {
            foreach (var arr in fsmArrs) ExtractFsmArrayPrefabs(arr, add);
        }
    }

    private static void ExtractFsmArrayPrefabs(SilksongPM::HutongGames.PlayMaker.FsmArray? arr, Action<GameObject?> add) {
        if (arr == null) return;
        if (FsmArrObjRefsField?.GetValue(arr) is Object[] objRefs) {
            foreach (var uo in objRefs) AddUnityObjectPrefab(uo, add);
        }
        if (arr.Values != null) {
            foreach (var v in arr.Values)
                if (v is Object uo) AddUnityObjectPrefab(uo, add);
        }
    }

    private static void AddUnityObjectPrefab(Object? uo, Action<GameObject?> add) {
        if (uo is GameObject go && go) add(go);
        else if (uo is Component c && c && c.gameObject) add(c.gameObject);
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
        internal bool IsClutterEffect;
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
        if (spawned && prefab && canSend() && catalog.TryGetEntry(prefab, out var entry))
            Track(spawned, entry);
        return spawned;
    }

    private void Track(GameObject instance, CatalogPrefab entry) {
        // Reuse existing slot if the same pooled instance respawned before Update noticed deactivation.
        var freeIndex = -1;
        var oldestClutterIndex = -1;
        var oldestClutterGen = uint.MaxValue;
        var oldestIndex = 0;
        var oldestGen = uint.MaxValue;

        for (var i = 0; i < MaxSlots; i++) {
            var s = slots[i];
            if (ReferenceEquals(s.Instance, instance)) {
                AssignSlot(s, instance, entry);
                return;
            }
            if (!s.Instance) {
                if (freeIndex < 0) freeIndex = i;
            } else {
                if (s.IsClutterEffect && s.Generation < oldestClutterGen) {
                    oldestClutterGen = s.Generation;
                    oldestClutterIndex = i;
                }
                if (s.Generation < oldestGen) {
                    oldestGen = s.Generation;
                    oldestIndex = i;
                }
            }
        }

        // Never let transient VFX evict a clean tool body (e.g. Cogfly / Tacks) if all slots are occupied by bodies.
        if (freeIndex < 0 && entry.IsClutterEffect && oldestClutterIndex < 0) return;

        var targetIndex = freeIndex >= 0 ? freeIndex : (oldestClutterIndex >= 0 ? oldestClutterIndex : oldestIndex);
        AssignSlot(slots[targetIndex], instance, entry);
    }

    private void AssignSlot(Slot slot, GameObject instance, CatalogPrefab entry) {
        slot.PendingReset = slot.LastSent.HasValue;
        slot.Instance = instance;
        slot.PrefabHash = entry.Hash;
        slot.IsClutterEffect = entry.IsClutterEffect;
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
        s.IsClutterEffect = false;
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
        internal bool IsClutterEffect;
        internal Renderer? RootRenderer;
        internal tk2dSpriteAnimator? Animator;
        internal TrailRenderer[] Trails = [];
        internal int LastClipIndex = -1;
        internal int LastFrame = -1;
        internal readonly List<(Renderer renderer, bool originalForceRenderingOff, bool isClutterChild)> Renderers = [];
    }

    private readonly ToolProjectileCatalog catalog;
    private readonly GameObject worldRoot;
    private readonly RemoteSlot[] slots = new RemoteSlot[LocalProjectileTracker.MaxSlots];
    private RemoteToolsMode displayMode;
    private bool hidden;
    private bool loggedFirstRender;

    internal RemoteProjectiles(ToolProjectileCatalog catalog, RemoteToolsMode displayMode) {
        this.catalog = catalog;
        this.displayMode = displayMode;
        worldRoot = new GameObject("Hornet Projectiles (world)");
        Object.DontDestroyOnLoad(worldRoot);
        for (var i = 0; i < slots.Length; i++) slots[i] = new RemoteSlot();
    }

    internal void SetDisplayMode(RemoteToolsMode mode) {
        if (displayMode == mode) return;
        displayMode = mode;
        foreach (var slot in slots) {
            if (!slot.Instance) continue;
            if (mode == RemoteToolsMode.Off || (mode == RemoteToolsMode.Clean && slot.IsClutterEffect)) {
                slot.Instance!.SetActive(false);
                slot.LastClipIndex = -1;
                slot.LastFrame = -1;
            } else {
                ApplyRendererVisibility(slot);
            }
        }
    }

    internal void Apply(int slotIndex, int frame, bool[]? payload) {
        if (slotIndex < 0 || slotIndex >= slots.Length) return;
        var slot = slots[slotIndex];
        var state = ProjectileState.Decode(payload);
        if (!state.Active || displayMode == RemoteToolsMode.Off) {
            if (slot.Instance) slot.Instance!.SetActive(false);
            slot.LastClipIndex = -1;
            slot.LastFrame = -1;
            return;
        }

        if (!catalog.TryGetEntry(state.PrefabHash, out var entry)) {
            Log.ErrorOnce($"hkmp-proj-missing:{state.PrefabHash:X8}",
                $"[hkmp] remote tool projectile {state.PrefabHash:X8} not found in local catalog");
            return;
        }

        if (displayMode == RemoteToolsMode.Clean && entry.IsClutterEffect) {
            if (slot.Instance) slot.Instance!.SetActive(false);
            slot.LastClipIndex = -1;
            slot.LastFrame = -1;
            return;
        }

        if (!slot.Instance || slot.PrefabHash != state.PrefabHash) {
            RebuildSlot(slot, entry);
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
            if (!loggedFirstRender) {
                loggedFirstRender = true;
                Log.Info($"[hkmp] rendered remote Hornet tool '{entry.Prefab.name}' (mode={displayMode})");
            }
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

        ApplyRendererVisibility(slot);
    }

    internal void SetHidden(bool hide) {
        hidden = hide;
        foreach (var slot in slots) {
            if (!slot.Instance) continue;
            ApplyRendererVisibility(slot);
        }
    }

    internal void Destroy() {
        hidden = false;
        Object.Destroy(worldRoot);
        foreach (var slot in slots) {
            slot.Instance = null;
            slot.RootRenderer = null;
            slot.Animator = null;
            slot.Trails = [];
            slot.Renderers.Clear();
        }
    }

    private void RebuildSlot(RemoteSlot slot, CatalogPrefab entry) {
        if (slot.Instance) Object.Destroy(slot.Instance);
        slot.Renderers.Clear();

        // Ensure Silksong Unity 6 shaders are patched to Unity 2020 equivalents even on pure Knight receivers
        // that never spawned this tool through ObjectPool.Spawn.
        ShaderFallbackModule.EnsureMaterialsFixed(entry.Prefab);

        // Instantiate under an inactive temporary parent so Awake/OnEnable never fire before StripToVisuals.
        var tempHolder = new GameObject("TempStripHolder");
        tempHolder.SetActive(false);
        GameObject clone;
        try {
            clone = Object.Instantiate(entry.Prefab, tempHolder.transform, false);
            clone.name = $"{entry.Prefab.name} (remote)";
            RemoteEffects.StripToVisuals(clone);
            // Reset Silksong layers (e.g. 27=PHYSICAL_PUSHER, 30=PHYSICAL_PUSH_REACT) to Default (0) so HK's
            // mainCamera doesn't cull them (in HK, 27=UGUI and 30=MAP_PIN are culled by the gameplay camera).
            foreach (var t in clone.GetComponentsInChildren<Transform>(true))
                if (t) t.gameObject.layer = 0;
            clone.SetActive(false);
            clone.transform.SetParent(worldRoot.transform, false);
        } finally {
            Object.Destroy(tempHolder);
        }

        slot.Instance = clone;
        slot.PrefabHash = entry.Hash;
        slot.IsClutterEffect = entry.IsClutterEffect;
        slot.RootRenderer = ToolProjectileHelpers.ResolvePrimaryRenderer(clone);
        slot.Animator = ToolProjectileHelpers.ResolvePrimaryAnimator(clone);
        slot.Trails = clone.GetComponentsInChildren<TrailRenderer>(true);
        slot.LastClipIndex = -1;
        slot.LastFrame = -1;
        foreach (var r in clone.GetComponentsInChildren<Renderer>(true)) {
            if (!r) continue;
            var isRootOrBody = ReferenceEquals(r, slot.RootRenderer) || ReferenceEquals(r.gameObject, clone) ||
                               ToolProjectileCatalog.IsToolBodyName(r.gameObject.name);
            var isClutterChild = r is LineRenderer ||
                                 (!isRootOrBody &&
                                  ToolProjectileCatalog.ContainsAnyToken(r.gameObject.name, ToolProjectileCatalog.ClutterVfxTokens));
            slot.Renderers.Add((r, r.forceRenderingOff, isClutterChild));
        }
    }

    private void ApplyRendererVisibility(RemoteSlot slot) {
        var suppressClutterChildren = displayMode == RemoteToolsMode.Clean;
        foreach (var (renderer, origOff, isClutterChild) in slot.Renderers) {
            if (!renderer) continue;
            renderer.forceRenderingOff = hidden || (suppressClutterChildren && isClutterChild) || origOff;
        }
    }
}

internal static class ToolProjectileHelpers {
    internal static Renderer? ResolvePrimaryRenderer(GameObject go) {
        if (go.TryGetComponent<Renderer>(out var root) &&
            root is not ParticleSystemRenderer and not TrailRenderer and not LineRenderer)
            return root;
        Renderer? fallback = null;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) {
            if (!r || r is ParticleSystemRenderer or TrailRenderer or LineRenderer) continue;
            if (fallback == null) fallback = r;
            var n = r.gameObject.name;
            if (ToolProjectileCatalog.IsToolBodyName(n) ||
                !ToolProjectileCatalog.ContainsAnyToken(n, ToolProjectileCatalog.ClutterVfxTokens))
                return r;
        }
        return fallback;
    }

    internal static tk2dSpriteAnimator? ResolvePrimaryAnimator(GameObject go) {
        if (go.TryGetComponent<tk2dSpriteAnimator>(out var root)) return root;
        tk2dSpriteAnimator? fallback = null;
        foreach (var a in go.GetComponentsInChildren<tk2dSpriteAnimator>(true)) {
            if (!a) continue;
            if (fallback == null) fallback = a;
            var n = a.gameObject.name;
            if (ToolProjectileCatalog.IsToolBodyName(n) ||
                !ToolProjectileCatalog.ContainsAnyToken(n, ToolProjectileCatalog.ClutterVfxTokens))
                return a;
        }
        return fallback;
    }
}
#endif
