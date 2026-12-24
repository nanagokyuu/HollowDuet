# 点子 B 可行性与架构分析报告：《空洞骑士》「大黄蜂 + 小骑士」联机打神居

> 源码已拉取至本地工作目录：
> - `HornetInHallownest`（`v0.7.1`）：[HornetInHallownest](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest)
> - `HollowConnect`（`v0.3.4`）：[HollowConnect](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect)

---

## 一、核心结论（已结合队友使用 `1.5.78` 重新评估）

1. **总体结论：完全可行，朋友可以继续稳守 Windows `1.5.78` 不用折腾升级，你本机也依然不需要开虚拟机/CrossOver。**
2. **版本战略调整：以 `1.5.78` 为主力稳妥基线，同时保留 `1.5.12620` 跨版本混联作为进阶选项（双构建并行，代码复用 99%）：**
   - **主力方案（推荐首选）：双端统一 `1.5.78.11833`（Legacy）**
     - 朋友端（Windows x64 `1.5.78`）：零版本变动，不破坏他现有的 Lumafly / Mod 生态；
     - 你本机（macOS M4 Pro）：运行 **macOS 版 HK `1.5.78`（走 Apple Rosetta 2，非虚拟机）**。2D Unity 游戏在 M4 Pro + Rosetta 2 下性能损耗极低，同时还能白嫖 **4 个巨大工程红利**：
       1. `HornetInHallownest` 的 [Source/Modules/Hkmp/](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Hkmp/HkmpModule.cs) **本来就是直接面向 `1.5.78` 编写的**；
       2. `HollowConnect` 的默认主力稳定版就是 `1.5.78`（验证最充分）；
       3. `hk-modding/api` 的 `1.5.78.11833-77`（`moddingapi.v77.macos.zip`）是**正式稳定版**，且 `x86_64`（Rosetta 2）避开了 `1.5.12620-78` prerelease 在 ARM64 上可能遇到的 MonoMod JIT 坑；
       4. `unityscenerepacker 5.4.1` 自带 `x86_64 + arm64` 通用 `.dylib`，且 macOS `1.5.78` 与本机丝之歌同为 `StandaloneOSX`，路径与资源平台校验直接匹配。
   - **进阶实验方案：你跑 macOS ARM64 原生 `1.5.12620` ↔ 朋友跑 Windows x64 `1.5.78`（跨版本混联）**
     - 经逐行核查 `HollowConnect` 全部 31 处 `#if HOLLOW_UNITY6`，**底层 HKMP 与 HollowConnect 的网络包协议在 `1.5.78` 与 `1.5.12620` 之间完全一致**（差异全是本地 Unity 6 引擎 API），目前唯一拦截跨版本进房的是 [SteamRoomRules.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect.Steam/SteamRoomRules.cs#L16-L23) 的客户端版本号字符串比对（IP 直连甚至本来就不拦截）；
     - 但 `HollowConnect` 官方明确标明“新旧引擎混合房间未验证”（见 [UNITY6-0.2.8.md](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/docs/UNITY6-0.2.8.md#L3)），Unity 2020.2 与 Unity 6000 之间可能存在细微物理/场景差异；
     - **最佳节奏**：先用**双端 `1.5.78`**把神居大黄蜂联机跑通、排净逻辑 Bug，再顺手编一份 `1.5.12620` 测试混联——如果混联在神居实测稳定，你就能切回 macOS ARM64 原生零损耗开黑，朋友继续留在 `1.5.78`！

3. **跨平台与版本方案对比矩阵**：

| 方案 / 平台组合 | 你本机运行方式 | 本机损耗 | 稳定性 | 适用阶段 |
|---|---|---|---|---|
| **方案 1（首选）**：双端 `1.5.78` | macOS `1.5.78`（Rosetta 2） | **极低**（无 VM / 无 Wine） | **高**（MAPI v77 正式版 + 同引擎） | **Phase 0–2 主力落地** |
| **方案 2（进阶）**：你 `1.5.12620` + 友 `1.5.78` | macOS `1.5.12620`（ARM64 原生） | **零** | **中**（协议通但跨 Unity 引擎未官方验证） | **Phase 3 实测升级** |
| **方案 3（兜底）**：双端 `1.5.78`（Win） | Parallels WoA（Prism x64）或 CrossOver | 中 | **高**（全员同 `win-x64`） | 仅当 macOS `1.5.78` 的 Shader/API 翻车时启用 |

4. **难度分布一句话总结**：
   - **容易的部分**：双端 `1.5.78` 环境与 `HollowConnect.Steam` 的 2 处 macOS 移植、修复 `SkinManager` 反射签名差异、以及后续给 `1.5.12620` 解锁 HKMP 模块与放宽跨版本房间校验。
   - **真正困难的部分**：不在“互相看见”，而在**神居真协作打 Boss 的 3 条深层耦合链**——① **非房主大黄蜂打 Boss 目前会 0 伤害**；② **Boss 索敌/仇恨系统不认大黄蜂**；③ **大黄蜂倒地会绕过暗影救援直接退出神居，且大黄蜂打不碎队友的救援暗影**；外加 `1.5.78` 在 macOS 上需额外验证一次 `HornetInHallownest` 的 Unity 6 → 2020.2 资源降级与 Shader 替换。

---

## 二、系统耦合全景与断链位置

```mermaid
flowchart TD
    subgraph HIW["HornetInHallownest（大黄蜂端）"]
        H1["HeroSwitch / HornetSpawner\n操控 Silksong::HeroController\n隐藏初代 HeroController"]
        H2["HitBridgeModule\n将大黄蜂全部攻击/技能/工具\n转为初代 HitInstance"]
        H3["Modules/Hkmp（原仅 HK1578）\n发动画包 + RemoteEffects\n（纯视觉，无碰撞体）"]
        H4["DeathModule\n监听 Silksong cState.dead\n自行 DreamReturn"]
    end

    subgraph HC["HollowConnect（魔改 HKMP + 神居协作）"]
        C1["HKMP 核心 + SkinManager\n已适配 Unity6（1.5.12620）"]
        C2["HollowConnect.Steam\nSteam P2P 桥接（含 2 处 Win 专属点）"]
        C3["Entity / HealthManagerComponent\n房主权威 Boss 同步\n靠远端原生碰撞体给房主扣血"]
        C4["BossTargeting\n仅识别 HeroController.instance"]
        C5["CoopRuntime.OnDie + ShadeService\n拦截 HeroController.Die\n救援暗影仅认初代骨钉"]
    end

    H3 -- "需解锁至 1.5.12620\n并修 SkinManager 签名" --> C1
    H2 -- "房主是大黄蜂：直达 Host Boss ✅\n客户端是大黄蜂：无远端碰撞体 ❌" --> C3
    H1 -- "全局 Hero 指向 HornetRoot\nBossTargeting 判定失败 ❌" --> C4
    H4 -- "绕过 On.HeroController.Die ❌" --> C5
    H2 -- "ShadeView.Hit 不认大黄蜂攻击 ❌" --> C5
```

---

## 三、哪里做起来比较容易（低风险、改动明确）

### 1. macOS 原生运行基线（`1.5.78` Rosetta 2 与 `1.5.12620` ARM64 双路径均具备条件）
经过对本机游戏文件与两个仓库构建配置的核查，底层没有平台硬伤：
- **双版本官方 Modding API 均提供 macOS 包**：
  - `1.5.78.11833-77`（正式稳定版）：官方提供 `moddingapi.v77.macos.zip` 与 `moddingapi.v77.windows.zip`（macOS 上通过 Rosetta 2 运行 `x86_64` 版 HK `1.5.78`，Mono 运行时 + 多年验证过的 x86_64 MonoMod）；
  - `1.5.12620-78`（Unity 6 prerelease）：官方提供 `moddingapi.v78.macos.zip` 与 `moddingapi.v78.windows.zip`，本机已安装的 `hollow_knight.app`（`1.5.12620`）、`Hollow Knight Silksong.app` 与 `libsteam_api.dylib` 均已验证为 `x86_64 + arm64` 通用二进制。
- **`HornetInHallownest` 自身已高度跨平台且双版本并行**：
  - [Paths.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Core/Paths.cs#L24-L130) 和 [HornetInHallownest.csproj](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/HornetInHallownest.csproj#L158-L167) 完整支持 `RuntimePlatform.OSXPlayer`、`StandaloneOSX` 及 `.app/Contents/Resources/Data` 自动识别，且 [SilksongAssemblies.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Core/SilksongSetup/SilksongAssemblies.cs#L41-L44) 对 `1.5.78` 的 Windows 专属依赖（`SharpDX`）做了存在性过滤，macOS 会自动跳过；
  - 其依赖的 Rust 原生库 `unityscenerepacker 5.4.1` 通过 `llvm-lipo` 打包了 `osx-x64 + osx-arm64` 通用 `libunityscenerepacker.dylib` 以及 `win-x64` `unityscenerepacker.dll`，因此在 **macOS `1.5.78`（Rosetta 2）和 `1.5.12620`（ARM64 原生）下都能直接加载**。

### 2. 对接 `HornetInHallownest` 内置的 HKMP 视觉同步（`1.5.78` 直接可用，`1.5.12620` 也可顺手解锁）
- `HornetInHallownest` 已在 2026-11-19 合并了完整的 HKMP 同步模块（[Source/Modules/Hkmp/](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Hkmp/HkmpModule.cs)），覆盖大黄蜂本体动画、身体显隐、以及上百种技能/纹章/工具视觉特效（[HornetEffects.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Hkmp/HornetEffects.cs)）。
- 在 **`1.5.78` 基线**下该模块原本就处于启用状态；若后续扩展到 **`1.5.12620` 基线**，也只需去掉 `#if HK1578` 门控即可对接 `HollowConnect` 已移植好的 Unity6 版 `HKMP`（保留了模组名 `"HKMP"` 与所有反射方法名）。
- **唯一已知的 HKMP 反射签名冲突（极易修复）**：
  - `HollowConnect` 把 [SkinManager.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HKMP/Game/Client/Skin/SkinManager.cs#L168-L173) 的 `UpdatePlayerSkin` 从 2 参数扩成了 4 参数 `(GameObject, byte, string = "", GameObject = null)`；
  - 只需把 [HkmpInternals.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Hkmp/HkmpInternals.cs#L65-L68) 中 `skinHook` 的委托签名对齐即可。

### 3. `HollowConnect` 移植到 macOS ARM64 仅有 2 个精确改动点
全库扫描 `DllImport`、平台 API、字体与路径后发现，`HollowConnect` 的主体纯 C# 代码非常干净（甚至 [SteamBridgeSleep.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect.Steam/Bridge/SteamBridgeSleep.cs#L65-L68)、[SkinLoader.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HKMP/Game/Client/Skin/SkinLoader.cs#L7)、[Localize.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HKMP/Ui/Localize.cs#L43-L48) 都已具备跨平台回退），真正会卡住 macOS 的只有 **`HollowConnect.Steam` 里的 2 处**：
1. **Steam 原生释放函数库名写死为 Windows**：[SteamNativeLink.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect.Steam/SteamNativeLink.cs#L68-L69) 写死了 `[DllImport("steam_api64", ...)]`。macOS 下无此文件，按 `RuntimeInformation.IsOSPlatform(OSPlatform.OSX)` 分支调用 `steam_api`（`libsteam_api.dylib`）即可。
2. **macOS 回环地址绑定陷阱（非常隐蔽但好修）**：[ISteamBridgeLink.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect.Steam/Bridge/ISteamBridgeLink.cs#L90-L97) 为了绕开 HKMP 按 IP 限流，给每个 Steam 队友分配 `127.0.0.2`、`127.0.0.3` 等回环别名 IP。Windows/Linux 默认支持整个 `127.0.0.0/8`，但 **macOS 的 `lo0` 网卡默认仅绑定了 `127.0.0.1`**，绑定 `127.0.0.2` 会直接抛 `EADDRNOTAVAIL` 崩溃。在 macOS 上固定回退 `127.0.0.1` 并放宽本地回环认证限流即可解决。
3. **安装器**：`HollowConnect.Installer` 是 Windows Forms 程序，macOS 上直接跳过，改为手动拷贝 DLL 或提供一个轻量 `.sh` 安装脚本即可。

### 4. 跨平台（macOS ↔ Windows）与跨版本（`1.5.12620` ↔ `1.5.78`）互联
- **同版本跨平台（macOS `1.5.78` ↔ Windows `1.5.78`）**：两者均为小端序，HKMP/HollowConnect 协议完全一致；[HkmpLink.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Hkmp/HkmpLink.cs#L392-L400) 使用 FNV-1a 哈希丝之歌动画 Clip 名称顺序，只要双方**丝之歌版本一致**即可直接跨平台同房。
- **跨版本混联（macOS ARM64 `1.5.12620` ↔ Windows x64 `1.5.78`）**：
  - 源码核查确认 `HollowConnect` 的底层同步包格式与 `NetworkVersion`（`"0.3.4"`）在两版间完全相同；
  - 若要启用 Steam 大厅跨版本进房，只需放宽 [SteamRoomRules.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect.Steam/SteamRoomRules.cs#L21-L23) 的 `CompatibleClientVersion` 校验（IP 直连则本身不拦截）。但跨引擎混联属于实验性特性，需在同版本跑通后再单独实测神居稳定性。

---

## 四、哪里做起来可能会比较困难（中高风险、核心攻坚点）

这部分是决定“能不能真正爽打神居”，而不是“只能站街互相看”的关键。以下 5 项均已从源码中定位到具体冲突点：

### 难点 1（最高优先级）：非房主（Client）大黄蜂打 Boss 会造成 0 伤害
- **根因定位**：
  - `HollowConnect` 的 Boss 同步采用**房主权威（Host Authority）**模型：房主跑真实的 `Entity.Object.Host`，客户端跑副本 `Entity.Object.Client`。
  - 对于原生小骑士，客户端攻击时，HKMP 会在房主端重放**保留了真实攻击碰撞体**的远端特效（见 [LocalWorldInteractions.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HKMP/Game/Client/Entity/LocalWorldInteractions.cs#L5-L6)），由该碰撞体直接打中房主的 Boss 来扣血，再同步血量回客户端。
  - 但 `HornetInHallownest` 的 [RemoteEffects.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Hkmp/RemoteEffects.cs#L65-L83)（`StripToVisuals`）把远端大黄蜂的所有 `Collider2D`、伤害脚本和 FSM **全部剥离了**。
  - **直接后果**：如果房主是小骑士、队友是大黄蜂，队友大黄蜂在自己屏幕砍中 Boss 副本后，房主端的权威 Boss **完全不会掉血**（随后血量还会被房主快照覆盖回满）。
- **设计解法**：
  - 千万不要尝试去恢复远端大黄蜂的 Silksong 碰撞体（会牵连整套纹章、工具投射物、毒/电状态、对象池，极易崩溃）。
  - 正确做法是利用 [HitBridgeModule.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Damage/HitBridgeModule.cs#L240-L315) 的 `HkEnemyHitBridge.ForwardHit` 和 `ForwardExtraDamage` 这两个**统一出口**——大黄蜂所有攻击（骨针、7 种纹章、暴击、灵丝技能、工具、毒/电 DOT）最终都会在这里转成标准的初代 `HitInstance`：
    1. 当客户端大黄蜂命中 `Entity.Object.Client` 时，客户端本地照常完成弹刀、回丝、暴击特效等即时反馈（零延迟手感）；
    2. 同时拦截该次命中，查出 `EntityReferences.Owner(target).Id`，把轻量化的 `HornetRemoteHit`（`EntityId`, `DamageDealt`, `AttackType`, `Direction`, `Multiplier`, `MagnitudeMultiplier`, `IsExtraDamage`）通过网络发给房主；
    3. 房主收到后，在 `Entity.Object.Host` 的 `HealthManager` 上执行权威 `Hit(hkHit)`，并通过 `AttackOwnership` 标记攻击者为该大黄蜂玩家。
- **潜在难点**：需要仔细处理独立无敌帧（[IndependentHitEvasion.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HKMP/Game/Client/Entity/IndependentHitEvasion.cs)）、防止副本提前在客户端本地误杀（`HealthManagerComponent.OnDie` 已拦截大部分情况，但需验证多阶段 Boss 如假骑士/灵魂大师/空洞骑士/无上辐光）、以及毒伤/电伤高频 Tick 的发包节流。

### 难点 2（高优先级）：Boss 索敌与仇恨切换不认大黄蜂
- **根因定位**：
  - `HornetInHallownest` 的 [HeroTargetModule.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Bridges/HeroTargetModule.cs#L397-L490) 会把 PlayMaker 全局变量 `"Hero"` 和 `GetHero` 改指向 `HornetSpawner.HornetRoot`；
  - 而 `HollowConnect` 的 [HKMP/BossTargeting.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HKMP/Game/Client/Entity/BossTargeting.cs#L86-L116) 和 [HollowConnect/BossTargeting.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect/BossTargeting.cs#L24-L35) 全部硬编码判断 `original == HeroController.instance.gameObject`。
  - **直接后果**：当房主操作大黄蜂时，`BossTargeting.Resolve` 匹配失败，导致**动态切换仇恨**（`flexibleBossTargeting`）、**倒地后 Boss 转向存活队友**（`LivingBossTarget`）以及小怪最近目标追踪全部失效。
- **设计解法**：
  - 在 `Hkmp.CoopContext` 中暴露 `ActiveLocalHero` 回调（默认返回 `HeroController.instance.gameObject`，大黄蜂激活时返回 `HornetSpawner.HornetRoot`），并同步更新 `BossTargeting.Resolve`、`BossTargetObject` 和 `AttackSourcePlayer` 的判定逻辑。
- **潜在难点**：需要注意 `HeroTargetModule` 对 `GetPosition` / `GetPosition2D` 施加的 `FeetDelta()` 脚底高度偏移（大黄蜂枢轴比小骑士高），在 Boss 切目标指向远端小骑士/远端大黄蜂时，要避免出现高度偏移误扣。

### 难点 3（高优先级）：神居倒地、暗影救援与观战机制双向断链
- **根因定位**：
  1. **大黄蜂倒地绕过救援**：`HollowConnect` 在 [CoopRuntime.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect/CoopRuntime.cs#L875-L921) 钩住 `On.HeroController.Die` 来拦截死亡并进入化影待救/观战；而 `HornetInHallownest` 的 [DeathModule.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/WorldInteraction/DeathModule.cs#L692-L700) 监控 `Silksong::HeroController.cState.dead`，直接跑 `DeathRoutine()` 触发 `DreamReturn`，导致大黄蜂一死就直接退回神居大厅，无法等小骑士救人，也无法观战。
  2. **大黄蜂救不了倒地的小骑士**：[ShadeService.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect/ShadeService.cs#L96-L110) 的 `ShadeView.Hit()` 写死了两重校验：必须 `source.transform.IsChildOf(HeroController.instance.transform)`，且必须带初代 `NailSlash` / `DamageEnemies` / `damages_enemy` FSM。大黄蜂的攻击来自 `Silksong::DamageEnemies`，会被直接丢弃——**大黄蜂砍不碎队友的救援暗影**。
  3. **倒地隐藏形象不完整**：`ShadeService` 通过 `PlayerVisualHide` 隐藏的是 `HeroController.instance`，未隐藏 `HornetRoot` 及其远端 `RemoteEffects`。
- **设计解法**：
  - 在 `DeathModule` 进入 `DeathRoutine` 前接入 `HollowConnect` 协同死亡钩子：若处于联机可救援/可观战状态，冻结并隐藏 `HornetRoot`、记录大黄蜂坐标作为救援落点，转入 `HollowConnect` 倒地流程；被救活时把大黄蜂血量恢复为 1 格并解冻（放弃/团灭时再走 `DeathModule` 原有的 `DreamReturn`）；
  - 放宽 `ShadeView.Hit()`，识别由 `HitBridgeModule` 转发的本地大黄蜂近战骨针攻击；
  - 扩展 `PlayerVisualHide` 同时覆盖本地 `HornetRoot` 与远端 `RemoteEffects`。
- **潜在难点**：大黄蜂的 Silksong 状态机（`Silksong::HeroController`）在 `cState.dead = true` 后有一套内部死亡动画和状态清理，直接“从死亡态拉回 1 血复活”比初代小骑士更容易残留状态锁（如无法输入、无敌帧卡死、重力丢失或 HUD 血槽不同步），需要细抠复活恢复序列。

### 难点 4（中优先级）：神居万神殿的细节与体验边缘坑
- **伤害占比榜与 Ooma 核心归属**：[DamageRankingRuntime.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect/DamageRankingRuntime.cs#L68-L81) 与 `AttackSourcePlayer` 需扩展识别本地大黄蜂的子节点/投射物以及远程转发过来的 `HornetRemoteHit` 归属。
- **万神殿温泉房进度与传送**：[PantheonRestProgress.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect/PantheonRestProgress.cs)、[BossTravel.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HollowConnect/src/HollowConnect/BossTravel.cs) 和 `/tp` 传送都读取并操作 `HeroController.instance` 的位置与 `cState`（如 `isHeroInPosition`、`dead`）。切图或传送后需确保大黄蜂与惰性小骑士坐标同步，避免大黄蜂被留在旧门洞。
- **神居四锁（Bindings）**：`HornetInHallownest` 上游目前有未关闭的已知问题（Issue #183 `Bindings don't work`），大黄蜂在神居里对四锁的支持本身还不完善；若你们打算联机打带锁万神殿，这块可能需要额外补齐或先约定无锁/单人规则。

### 难点 5（版本与平台特有风险，需在 Phase 0 优先实测排除）
1. **macOS `1.5.78`（Rosetta 2）下的 `HornetInHallownest` 降级与 Shader 风险**：
   - `1.5.78` 是 Unity 2020.2，加载 Unity 6 的丝之歌资源时，`HornetInHallownest` 会自动启用 [UnityDowngrader.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Core/SilksongSetup/UnityDowngrader.cs)、`UnityCompat` 垫片以及 [ShaderFallbackModule.cs](file:///Users/nanagokyuu/Code/Project/OtherProjects/HollowDuet/repos/HornetInHallownest/Source/Modules/Hk1578/ShaderFallbackModule.cs)（将 Unity 6 Shader 替换为 Unity 2020.2 Shader，防粉屏）。
   - 该降级链路在 Windows `1.5.78` 上已大量验证，但 macOS `1.5.78` 图形后端（Metal/OpenGL）与 Windows DirectX 不同，需在 Phase 0 实测确认大黄蜂模型/特效在 macOS `1.5.78` 上无粉屏、无缺贴图，以及 `steam_api.bundle` 的 `SteamAPI_SteamNetworkingMessage_t_Release` 符号名一致。
2. **`1.5.12620`（macOS ARM64 原生）↔ `1.5.78`（Windows x64）混联的隐藏脱同步风险**：
   - 虽然网络协议一致，但 Unity 2020.2 与 Unity 6000 的 Box2D 物理步进、部分场景物体路径、以及 `HornetInHallownest` 在 `1.5.78` 降级层上的细微表现差异，在神居高强度多阶段 Boss 战中存在偶发脱同步的可能；同时 `moddingapi.v78.macos.zip` 仍为 prerelease，在 ARM64 上跑大量 `ILHook` 也需实测验证。
3. **本机双版本目录管理**：
   - 你本机当前装的是 `1.5.12620`，切 Steam 旧版分支降级到 `1.5.78` 时，可以先复制一份 `Hollow Knight` 目录作独立副本（留着 `1.5.12620` 副本以后测跨版本混联），省去反复切分支重下。
4. **最终兜底**：若 macOS `1.5.78` 出现无法绕过的 Shader/API 兼容问题，立刻无缝切到本机 Parallels Windows on ARM64（Prism x64）或 CrossOver 跑 `win-x64` 的 `1.5.78`，代码改动 100% 复用。

---

## 五、推荐实施路线（供审阅）

| 阶段 | 目标 | 核心验证标准 |
|---|---|---|
| **Phase 0：macOS `1.5.78` 基线烟雾测试** | 保留 `1.5.12620` 副本后切出 macOS `1.5.78`（Rosetta 2），安装 `MAPI v77`，完成 `HollowConnect.Steam` 2 处 macOS 补丁，分别单跑 `HornetInHallownest` 和 `HollowConnect` | Rosetta 2 下流畅运行、大黄蜂渲染无粉屏、可正常创建 Steam / 局域网房间 |
| **Phase 1：同版 `1.5.78` 视觉联机 MVP** | 修复 `SkinManager.UpdatePlayerSkin` 签名冲突，与朋友的 Windows `1.5.78`（或本机双端）联机进神居大厅 | 双方一人大黄蜂、一人小骑士，互相可见且动作与特效同步 |
| **Phase 2：神居真协作闭环** | ① 客户端大黄蜂 → 房主 `HornetRemoteHit` RPC 伤害转发；② 修复 `BossTargeting` / 伤害榜识别大黄蜂；③ 打通大黄蜂倒地救援/观战与大黄蜂救队友 | 无论谁当房主、谁玩大黄蜂，均可一起打完诸神堂 Boss 与万神殿，血量/仇恨/伤害榜/倒地互救全部正常 |
| **Phase 3：进阶跨版本混联（可选）与交付** | 解锁 `HornetInHallownest` `1.5.12620` HKMP + 放宽 `SteamRoomRules` 版本校验，实测「你 macOS ARM64 `1.5.12620` ↔ 友 Windows x64 `1.5.78`」神居稳定性；产出双平台安装包与安装脚本 | 至少保证双端 `1.5.78` 稳定开黑；若混联实测通过，额外解锁你本机零损耗 ARM64 原生体验 |

---

## 六、开工前需前辈确认的 3 个问题

1. **版本推进顺序**：是否同意**先以双端 `1.5.78`（你 macOS Rosetta 2 + 朋友 Windows x64）把核心功能做稳，再去实测你切回 ARM64 原生 `1.5.12620` 跨版本混联**？（还是你希望直接从 `1.5.12620` ↔ `1.5.78` 跨版本混联起手？）
2. **联机方式**：你和朋友平时更倾向 **Steam 好友大厅** 还是 **局域网 / 异地组网 IP 直连**？（如果优先 IP 直连，甚至连 Steam 跨版本房间拦截都天然不存在；如果优先 Steam 大厅，我们会重点把 `HollowConnect.Steam` 的 macOS 补丁做扎实。）
3. **代码改造策略**：由于两边内部钩子都有强耦合，建议基于已拉取的两个本地开源仓库做**最小化协同改造**（同时保持 `1.5.78` 和 `1.5.12620` 双目标可编译，最终统一打包给双方），前辈是否认可这种方式？
