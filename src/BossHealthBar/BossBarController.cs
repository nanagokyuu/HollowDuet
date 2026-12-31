using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HollowDuet.BossHealthBar;

internal sealed class BossBarController : MonoBehaviour
{
    private static readonly FieldInfo? InitHpField =
        typeof(HealthManager).GetField("initHp", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? SendDamageToField =
        typeof(HealthManager).GetField("sendDamageTo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? PlayerDataNameField =
        typeof(EnemyDeathEffects).GetField("playerDataName", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly Regex TagStripRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex CloneSuffixRegex = new(@"(?:\s*(?:\(Clone\)|\(\d+\)))+\s*$", RegexOptions.Compiled);

    private static readonly HashSet<string> SuppressedScenes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Menu_Title",
        "Opening_Sequence",
        "Prologue_Excerpt",
        "Intro_Cutscene",
        "Intro_Cutscene_Prologue",
        "End_Credits",
        "End_Game_Completion",
        "PermaDeath",
        "GG_Atrium",
        "GG_Atrium_Roof",
        "GG_Workshop",
        "GG_Spa",
        "GG_Engine",
        "GG_Engine_Root",
        "GG_Engine_Prime",
        "GG_Unn",
        "GG_Wyrm",
        "GG_Land_of_Storms",
        "GG_End_Sequence",
        "Town"
    };

    // Non-boss entities that can exist inside boss arenas (e.g. Uumuu's Oomas) and should never get a boss bar.
    private static readonly string[] IgnoredEntityTokens =
    {
        "Jellyfish",
        "Ooma",
        "Corpse",
        "Spitter",
        "Hopper",
        "Buzzer",
        "Flukefly",
        "Fluke Fly",
        "Balloon",
        "Zoteling",
        "Hatchling",
        "Weaverling",
        "Grimmchild",
        "Roller",
        "Mosquito",
        "Bee Stinger",
        "Bee Dropper",
        "FK Barrel",
        "Spawn Jar",
        "Dummy",
        "Hornet_Real"
    };

    private static readonly Dictionary<string, (string Zh, string En)> KnownBossNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Mega Jellyfish"] = ("乌姆", "Uumuu"),
        ["HK Prime"] = ("纯粹容器", "Pure Vessel"),
        ["Hollow Knight Boss"] = ("空洞骑士", "The Hollow Knight"),
        ["Absolute Radiance"] = ("无上辐光", "Absolute Radiance"),
        ["Radiance"] = ("辐光", "The Radiance"),
        ["Nightmare Grimm"] = ("梦魇之王格林", "Nightmare King Grimm"),
        ["Nightmare Grimm Boss"] = ("梦魇之王格林", "Nightmare King Grimm"),
        ["Grimm Boss"] = ("剧团团长格林", "Troupe Master Grimm"),
        ["Hornet Boss 2"] = ("大黄蜂（岗哨）", "Hornet Sentinel"),
        ["Hornet Boss"] = ("大黄蜂", "Hornet"),
        ["Grey Prince"] = ("灰色王子左特", "Grey Prince Zote"),
        ["False Knight New"] = ("假骑士", "False Knight"),
        ["False Knight Dream"] = ("失败冠军", "Failed Champion"),
        ["Infected Knight"] = ("残破容器", "Broken Vessel"),
        ["Lost Kin"] = ("失落近亲", "Lost Kin"),
        ["Mage Lord"] = ("灵魂大师", "Soul Master"),
        ["Dream Mage Lord"] = ("灵魂暴君", "Soul Tyrant"),
        ["Mantis Lord"] = ("螳螂领主", "Mantis Lords"),
        ["Mantis Traitor Lord"] = ("叛徒领主", "Traitor Lord"),
        ["Dung Defender"] = ("芬达", "Dung Defender"),
        ["White Defender"] = ("白色防御者", "White Defender"),
        ["Hive Knight"] = ("蜂巢骑士", "Hive Knight"),
        ["Collector"] = ("收藏家", "The Collector"),
        ["Lobster"] = ("神驯师", "God Tamer"),
        ["Lancer"] = ("神驯师", "God Tamer"),
        ["Oro"] = ("骨钉大师奥罗", "Nailmaster Oro"),
        ["Mato"] = ("骨钉大师马托", "Nailmaster Mato"),
        ["Sheo Boss"] = ("绘画大师席奥", "Paintmaster Sheo"),
        ["Sly Boss"] = ("伟大骨钉贤者斯莱", "Great Nailsage Sly"),
        ["Ghost Warrior Galien"] = ("加利安", "Galien"),
        ["Ghost Warrior Markoth"] = ("马科斯", "Markoth"),
        ["Ghost Warrior No Eyes"] = ("无眼", "No Eyes"),
        ["Ghost Warrior Marmu"] = ("马尔穆", "Marmu"),
        ["Ghost Warrior Xero"] = ("泽若", "Xero"),
        ["Ghost Warrior Hu"] = ("胡长老", "Elder Hu"),
        ["Ghost Warrior Slug"] = ("戈布", "Gorb"),
        ["Giant Fly"] = ("格鲁兹之母", "Gruz Mother"),
        ["Giant Buzzer Col"] = ("反击蝇之王", "Vengefly King"),
        ["Mawlek Body"] = ("躁郁的毛里克", "Brooding Mawlek"),
        ["Mega Moss Charger"] = ("大型苔藓冲锋者", "Massive Moss Charger"),
        ["Fluke Mother"] = ("吸虫之母", "Flukemarm"),
        ["Mega Fat Bee"] = ("奥波路波", "Oblobble"),
        ["Black Knight"] = ("守望者骑士", "Watcher Knight"),
        ["Mimic Spider"] = ("诺斯克", "Nosk"),
        ["Hornet Nosk"] = ("有翼诺斯克", "Winged Nosk"),
        ["Mega Zombie Beam Miner"] = ("水晶守卫", "Crystal Guardian"),
        ["Zombie Beam Miner Rematch"] = ("暴怒守卫", "Enraged Guardian"),
        ["Jar Collector"] = ("收藏家", "The Collector")
    };

    private readonly Dictionary<int, BossBarEntry> tracked = new();
    private readonly List<BossBarEntry> visibleList = new();
    private readonly List<int> removeQueue = new();
    private readonly HashSet<int> bossSceneIds = new();
    private readonly HashSet<string> bossSceneBaseNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> sceneMaxHpByBaseName = new(StringComparer.OrdinalIgnoreCase);

    private BossBarUI? ui;
    private int nextOrder;
    private float scanTimer;
    private float globalAlpha;
    private string capturedBossTitle = "";

    private void Awake()
    {
        ui = new BossBarUI();
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += OnSceneChanged;
        On.HealthManager.TakeDamage += OnHealthManagerTakeDamage;
        On.HealthManager.ApplyExtraDamage += OnHealthManagerExtraDamage;
    }

    private void OnDestroy()
    {
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged -= OnSceneChanged;
        On.HealthManager.TakeDamage -= OnHealthManagerTakeDamage;
        On.HealthManager.ApplyExtraDamage -= OnHealthManagerExtraDamage;
        ui?.Dispose();
        ui = null;
    }

    private void OnSceneChanged(Scene oldScene, Scene newScene)
    {
        tracked.Clear();
        visibleList.Clear();
        bossSceneIds.Clear();
        bossSceneBaseNames.Clear();
        sceneMaxHpByBaseName.Clear();
        capturedBossTitle = "";
        scanTimer = 0f;
    }

    private void OnHealthManagerTakeDamage(On.HealthManager.orig_TakeDamage orig, HealthManager self, HitInstance hit)
    {
        var prevHp = self != null ? self.hp : 0;
        orig(self, hit);
        if (self != null) NotifyDamaged(self, prevHp);
    }

    private void OnHealthManagerExtraDamage(On.HealthManager.orig_ApplyExtraDamage orig, HealthManager self, int amount)
    {
        var prevHp = self != null ? self.hp : 0;
        orig(self, amount);
        if (self != null) NotifyDamaged(self, prevHp);
    }

    private void NotifyDamaged(HealthManager rawHm, int prevHp)
    {
        var hm = ResolveDamageTarget(rawHm);
        if (hm == null || !hm.gameObject.activeInHierarchy) return;

        var id = hm.GetInstanceID();
        if (!tracked.TryGetValue(id, out var entry))
        {
            if (QualifiesAsBoss(hm, damagedNow: true))
            {
                entry = RegisterBoss(hm, isBossSceneMember: IsBossSceneMember(hm));
            }
        }

        if (entry != null)
        {
            var dealt = Math.Max(0, prevHp - hm.hp);
            if (dealt > 0) entry.SyncObservedHp(hm.hp, hm.isDead);
            else if (hm.hp < entry.CurrentHp) entry.SyncObservedHp(hm.hp, hm.isDead);
        }
    }

    private void Update()
    {
        var settings = BossHealthBarMod.Settings;
        if (settings.ToggleKey != KeyCode.None && Input.GetKeyDown(settings.ToggleKey))
        {
            settings.Enabled = !settings.Enabled;
        }

        var dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        var showHud = settings.Enabled && ShouldShowHud();

        scanTimer -= dt;
        if (showHud && scanTimer <= 0f)
        {
            // Damage hooks discover new targets immediately. Avoid a global Unity
            // object search five times a second once combat is underway.
            ScanBosses();
            scanTimer = tracked.Count == 0 ? 0.2f : 1f;
        }

        UpdateEntries(dt);

        var targetAlpha = showHud && visibleList.Count > 0 ? 1f : 0f;
        globalAlpha = Mathf.MoveTowards(globalAlpha, targetAlpha, dt * 6f);
        ui?.Render(visibleList, globalAlpha, settings);
    }

    private static bool IsSuppressedScene()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        return string.IsNullOrEmpty(scene) || SuppressedScenes.Contains(scene);
    }

    private static bool ShouldShowHud()
    {
        if (IsSuppressedScene()) return false;
        var gm = GameManager.UnsafeInstance;
        if (gm == null || !gm.IsGameplayScene() || gm.isPaused) return false;
        return true;
    }

    private void ScanBosses()
    {
        bossSceneIds.Clear();
        bossSceneBaseNames.Clear();

        var bsc = BossSceneController.Instance;
        if (bsc != null && bsc.bosses != null)
        {
            for (var i = 0; i < bsc.bosses.Length; i++)
            {
                var b = bsc.bosses[i];
                if (b == null) continue;
                var target = ResolveDamageTarget(b);
                if (target == null) continue;
                bossSceneIds.Add(target.GetInstanceID());
                var baseName = StripCloneSuffix(target.gameObject.name);
                if (!string.IsNullOrEmpty(baseName)) bossSceneBaseNames.Add(baseName);

                if (target.gameObject.activeInHierarchy && !target.isDead && target.hp > 0 && target.hp < BossBarEntry.PlaceholderHp)
                {
                    RegisterBoss(target, isBossSceneMember: true);
                }
            }
        }

        // Scan all active HealthManagers so co-op replicas (whose BossSceneController.bosses still references
        // the inactive Host copy!) and world bosses are both picked up seamlessly.
        var all = UnityEngine.Object.FindObjectsOfType<HealthManager>();
        for (var i = 0; i < all.Length; i++)
        {
            var hm = all[i];
            if (hm == null || !hm.gameObject.activeInHierarchy || hm.isDead || hm.hp <= 0) continue;
            var target = ResolveDamageTarget(hm);
            if (target == null || !target.gameObject.activeInHierarchy) continue;
            var id = target.GetInstanceID();
            if (tracked.ContainsKey(id)) continue;

            var official = IsBossSceneMember(target);
            if (official || QualifiesAsBoss(target, damagedNow: false))
            {
                RegisterBoss(target, isBossSceneMember: official);
            }
        }
    }

    private bool IsBossSceneMember(HealthManager hm)
    {
        if (bossSceneIds.Contains(hm.GetInstanceID())) return true;
        if (bossSceneBaseNames.Count == 0) return false;
        var baseName = StripCloneSuffix(hm.gameObject.name);
        return !string.IsNullOrEmpty(baseName) && bossSceneBaseNames.Contains(baseName);
    }

    private bool QualifiesAsBoss(HealthManager hm, bool damagedNow)
    {
        if (hm.hp >= BossBarEntry.PlaceholderHp) return false;

        var objName = hm.gameObject.name;
        if (IsBossSceneMember(hm)) return true;

        for (var i = 0; i < IgnoredEntityTokens.Length; i++)
        {
            if (objName.IndexOf(IgnoredEntityTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Allow "Mega Jellyfish" (Uumuu) while skipping Oomas ("Jellyfish", "Lil Jellyfish").
                if (objName.IndexOf("Mega Jellyfish", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
            }
        }

        var maxHp = Math.Max(hm.hp, SafeInitHp(hm));
        if (maxHp >= BossBarEntry.PlaceholderHp) return false;
        if (maxHp >= BossHealthBarMod.Settings.BossHpThreshold) return true;

        // In a Godhome boss scene, allow smaller real bosses (e.g. Mantis Lords / Sisters / Oblobbles) while excluding low-HP summons.
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        if (scene.StartsWith("GG_", StringComparison.OrdinalIgnoreCase) && maxHp >= 100)
            return true;

        return false;
    }

    private BossBarEntry RegisterBoss(HealthManager hm, bool isBossSceneMember)
    {
        var id = hm.GetInstanceID();
        if (tracked.TryGetValue(id, out var existing))
        {
            if (isBossSceneMember) existing.IsBossSceneMember = true;
            RememberMaxHp(existing);
            return existing;
        }

        var baseName = StripCloneSuffix(hm.gameObject.name);
        var initHp = SafeInitHp(hm);
        var curHp = Math.Max(0, hm.hp);
        var maxHp = initHp > curHp && initHp < BossBarEntry.PlaceholderHp ? initHp : Math.Max(1, curHp);

        if (!string.IsNullOrEmpty(baseName))
        {
            var rememberedMax = sceneMaxHpByBaseName.TryGetValue(baseName, out var sceneMaxHp) ? sceneMaxHp : 0;
            var isClone = hm.gameObject.name.EndsWith("(Clone)", StringComparison.OrdinalIgnoreCase);
            List<int>? staleTwinIds = null;

            foreach (var kv in tracked)
            {
                var otherHm = kv.Value.Hm;
                if (otherHm == null || !string.Equals(
                        StripCloneSuffix(otherHm.gameObject.name), baseName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (kv.Value.MaxHp > 0 && kv.Value.MaxHp < BossBarEntry.PlaceholderHp)
                    rememberedMax = Math.Max(rememberedMax, kv.Value.MaxHp);

                var otherIsClone = otherHm.gameObject.name.EndsWith("(Clone)", StringComparison.OrdinalIgnoreCase);
                if (hm.gameObject.activeInHierarchy && !otherHm.gameObject.activeInHierarchy &&
                    !kv.Value.Dead && isClone != otherIsClone)
                {
                    staleTwinIds ??= new List<int>();
                    staleTwinIds.Add(kv.Key);
                }
            }

            maxHp = Math.Max(maxHp, rememberedMax);
            if (staleTwinIds != null)
            {
                for (var i = 0; i < staleTwinIds.Count; i++) tracked.Remove(staleTwinIds[i]);
            }
        }

        var journal = ExtractJournalKey(hm);
        var displayName = ResolveBossName(hm, journal);
        var entry = new BossBarEntry(hm, maxHp, curHp, journal, displayName, isBossSceneMember, ++nextOrder);
        tracked[id] = entry;
        RememberMaxHp(entry);
        return entry;
    }

    private void RememberMaxHp(BossBarEntry entry)
    {
        var hm = entry.Hm;
        if (hm == null || entry.MaxHp <= 0 || entry.MaxHp >= BossBarEntry.PlaceholderHp) return;

        var baseName = StripCloneSuffix(hm.gameObject.name);
        if (string.IsNullOrEmpty(baseName)) return;

        sceneMaxHpByBaseName.TryGetValue(baseName, out var previousMax);
        sceneMaxHpByBaseName[baseName] = Math.Max(previousMax, entry.MaxHp);
    }

    private void UpdateEntries(float dt)
    {
        visibleList.Clear();
        removeQueue.Clear();

        foreach (var kv in tracked)
        {
            var entry = kv.Value;
            var hm = entry.Hm;

            if (hm == null)
            {
                entry.Dead = true;
                entry.CurrentHp = 0;
            }
            else if (!hm.gameObject.activeInHierarchy)
            {
                // In co-op authority switches, an entity's Host/Client twin may swap active state;
                // hide inactive copies cleanly if they are dead or gone.
                if (hm.isDead || hm.hp <= 0)
                {
                    entry.Dead = true;
                    entry.CurrentHp = 0;
                }
                else
                {
                    // Inactive and still alive (e.g. dormant twin or phase-hidden): fade out and remove if prolonged.
                    entry.DeadElapsed += dt;
                    entry.Alpha = Mathf.MoveTowards(entry.Alpha, 0f, dt * 8f);
                    if (entry.DeadElapsed > 1.2f) removeQueue.Add(kv.Key);
                    continue;
                }
            }
            else
            {
                entry.SyncObservedHp(hm.hp, hm.isDead);
                RememberMaxHp(entry);
            }

            entry.Tick(dt);

            if (entry.Dead && entry.DeadElapsed >= 1.1f && entry.Alpha <= 0.01f)
            {
                removeQueue.Add(kv.Key);
                continue;
            }

            if (entry.Alpha > 0.005f) visibleList.Add(entry);
        }

        for (var i = 0; i < removeQueue.Count; i++) tracked.Remove(removeQueue[i]);

        // Sort: official boss scene members first, then highest max HP, then discovery order.
        visibleList.Sort((a, b) =>
        {
            var c = b.IsBossSceneMember.CompareTo(a.IsBossSceneMember);
            if (c != 0) return c;
            c = b.MaxHp.CompareTo(a.MaxHp);
            if (c != 0) return c;
            return a.Order.CompareTo(b.Order);
        });
    }

    private static HealthManager? ResolveDamageTarget(HealthManager? hm)
    {
        if (hm == null) return null;
        if (SendDamageToField?.GetValue(hm) is HealthManager target && target != null)
            return target;
        return hm;
    }

    private static int SafeInitHp(HealthManager hm)
    {
        try
        {
            if (InitHpField?.GetValue(hm) is int v && v > 0) return v;
        }
        catch { }
        return hm.hp;
    }

    private static string ExtractJournalKey(HealthManager hm)
    {
        try
        {
            var ede = hm.GetComponent<EnemyDeathEffects>();
            if (ede != null && PlayerDataNameField?.GetValue(ede) is string pdName && !string.IsNullOrEmpty(pdName))
            {
                return pdName;
            }
        }
        catch { }
        return "";
    }

    private string ResolveBossName(HealthManager hm, string journalKey)
    {
        var isZh = Language.Language.CurrentLanguage() == Language.LanguageCode.ZH;
        var cleanObj = StripCloneSuffix(hm.gameObject.name);

        // 1. Prefer known boss names, using the longest match so specific bosses beat generic substrings.
        string? bestKey = null;
        foreach (var kv in KnownBossNames)
        {
            if (cleanObj.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0 &&
                (bestKey == null || kv.Key.Length > bestKey.Length))
            {
                bestKey = kv.Key;
            }
        }

        if (bestKey != null)
        {
            var knownName = KnownBossNames[bestKey];
            return isZh ? knownName.Zh : knownName.En;
        }

        // 2. Fall back to Hollow Knight's official Journal localization (e.g. NAME_MEGA_JELLYFISH -> 乌姆).
        if (!string.IsNullOrEmpty(journalKey))
        {
            var upper = journalKey.ToUpperInvariant();
            var localized = TryGetLocalized($"NAME_{upper}", "Journal");
            if (!string.IsNullOrEmpty(localized)) return localized;
        }

        // 3. Try captured boss title if available.
        if (!string.IsNullOrEmpty(capturedBossTitle)) return capturedBossTitle;

        // 4. Clean fallback object name (strip GG suffix & underscores).
        var fallback = cleanObj.Replace("_", " ").Trim();
        if (fallback.EndsWith(" GG", StringComparison.OrdinalIgnoreCase))
            fallback = fallback.Substring(0, fallback.Length - 3).Trim();
        return string.IsNullOrEmpty(fallback) ? "Boss" : fallback;
    }

    private static string TryGetLocalized(string key, string sheet)
    {
        try
        {
            if (!Language.Language.Has(key, sheet)) return "";
            var raw = Language.Language.Get(key, sheet);
            if (string.IsNullOrWhiteSpace(raw)) return "";
            if (raw.StartsWith("#!", StringComparison.Ordinal)) return "";
            return TagStripRegex.Replace(raw, "").Replace('\n', ' ').Replace('\r', ' ').Trim();
        }
        catch
        {
            return "";
        }
    }

    private static string StripCloneSuffix(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        return CloneSuffixRegex.Replace(name, "").Trim();
    }
}
