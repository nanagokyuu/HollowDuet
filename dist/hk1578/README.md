# Hollow Knight 1.5.78 — Hornet + Knight Godhome Co-op Bundle

本目录包含面向 **《空洞骑士》`1.5.78.11833`（Legacy）** 的双端（macOS Rosetta 2 & Windows x64）统一协同构建产物：
- `Mods/HKMP/`：改版 `HKMP` + `HollowConnect` + `HollowConnect.Steam`（含 macOS Steam / 回环 / DTLS 断线修复、大黄蜂神居协同链路与客户端副本 Ooma 引爆转发）
- `Mods/HornetInHallownest/`：`HornetInHallownest`（`hk1578` 版，含 macOS 资源路径适配、满配大黄蜂模式、水面防掉落修复、万神殿大黄蜂外观同步修复、`HollowConnectBridge` 反射桥接、倒地拦截/复活恢复与双平台 `unityscenerepacker` 原生库）
- `Mods/SilksongBossHealthBar/`：丝之歌风格 Boss 血条 Mod（支持联机同步、多 Boss 堆叠、延迟扣血残影、`F8` 快捷开关与 Mod 菜单设置）
- `Mods/MacControllerFix/`：仅 macOS 安装（修复 DualSense 等手柄 MFi 输入识别与虚拟手柄幽灵输入）

## 安装步骤（双方都需要安装相同版本）

### 1. 前置条件
1. **《空洞骑士》版本**：双端均为 `1.5.78.11833`（Legacy 分支），并安装 **Modding API v77**（`hk-modding/api` `1.5.78.11833-77`：macOS 用 `moddingapi.v77.macos.zip`，Windows 用 `moddingapi.v77.windows.zip`）。
2. **《空洞骑士：丝之歌》版本**：双端均已安装相同补丁版本的《丝之歌》（默认与《空洞骑士》位于同一 Steam 库目录下，供 `HornetInHallownest` 读取大黄蜂资源）。
3. 建议安装前先备份各自存档。

### 2. 复制 Mod 文件
- **macOS**：
  ```bash
  chmod +x install_macos_1578.sh
  ./install_macos_1578.sh
  # 如果游戏不在默认 Steam 路径，可显式传入目录：
  # ./install_macos_1578.sh "/path/to/Hollow Knight"
  ```
- **Windows（PowerShell）**：
  ```powershell
  .\install_windows_1578.ps1
  # 如果游戏不在默认 Steam 路径，可显式传入目录：
  # .\install_windows_1578.ps1 -GameDir "D:\SteamLibrary\steamapps\common\Hollow Knight"
  ```

### 3. 首次启动与开黑
1. **首次启动需重启一次**：第一次进游戏时 `HornetInHallownest` 会在 `Managed/` 生成前缀化的 `Silksong.*.dll` 与资源缓存，模组菜单提示初始化失败属正常现象，**退出并第二次启动游戏**即可就绪。
2. **Steam 好友大厅开房**：主菜单进入 **Steam 联机**（或游戏中按 `F10`）创建房间并通过 Steam 邀请好友。
3. **角色切换与神居联机**：
   - 进存档后，要玩大黄蜂的一方按 `HornetInHallownest` 切换键切换为大黄蜂，另一方保持小骑士；
   - 无论谁当房主、谁玩大黄蜂，均可直接进入神居诸神堂或万神殿同步击杀 Boss、触发动态血量/仇恨切换/伤害占比榜以及倒地暗影互救。
