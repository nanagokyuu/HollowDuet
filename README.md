# HollowDuet

**HollowDuet** is a cooperative multiplayer mod suite for **Hollow Knight `1.5.78.11833` (Legacy)** enabling **Hornet + The Knight** cross-platform co-op (macOS Rosetta 2 & Windows x64) over **Steam Friend Lobbies**, built specifically for Godhome (Pantheons & Hall of Gods).

## Features

- **Hornet + The Knight Co-op in Godhome**:
  - Cross-platform Steam Lobby co-op (`HKMP` + `HollowConnect` + `HollowConnect.Steam`) with macOS Steam/loopback/DTLS fixes and Hornet boss/damage/aggro/downed-rescue integration.
  - Pantheon remote Hornet skin synchronization across pooled HKMP `PlayerObject` transitions.
  - Reliable Ooma detonation in `GG_Uumuu` regardless of which player is Hornet or scene authority (fixes disabled Knight slash templates + client-side replica Ooma hit forwarding).
- **Hornet in Hallownest (`1.5.78` + macOS Support)**:
  - macOS `.app` (`Contents/Resources/Data`) AssetBundle resolution.
  - **Maxed Hornet Mode** (toggleable in Mod Menu, default on): full 10 masks, 18 silk, 3 silk hearts, max needle/pouch/kit, all abilities & silk skills, all crests (including Hunter v3 & Wanderer) with all memory locket slots unlocked, Eva universal slots & Sylphsong, and all tools (including Magnetite Dice) without mutating the Knight's vanilla save.
  - Water/acid surface fix for Silksong `1.1.x` `HeroWaterController` (prevents Hornet from falling out of the world on water entry).
- **Silksong-Style Boss Health Bar (`src/BossHealthBar`)**:
  - Ports the Silksong Boss Health Bar visual style to Hollow Knight (`1.5.78` Modding API) with co-op host/replica deduplication, multi-boss stacking, delayed damage trail, hit flash, ZH/EN boss names, `F8` toggle, and Mod Menu settings.
- **macOS Controller Fix (`src/MacControllerFix`)**:
  - Enables `InControl` macOS `NativeInput` + MFi (`GCController`) for DualSense and other controllers, filters phantom virtual Xbox 360 / Razer synthetic devices, and maps PS4/DualSense glyphs & Options/Create buttons cleanly.

## Repository Layout

- `src/BossHealthBar/` — Silksong-style Boss HP Bar mod for Hollow Knight (MPL-2.0)
- `src/MacControllerFix/` — macOS MFi / DualSense controller fix mod (MPL-2.0)
- `repos/HollowConnect/` — Modified [HollowConnect](https://github.com/gengsha/HollowConnect) (base commit `f7b86a5ae4290fdc5dc85ef2f60fcbc56f47b877`, GPL-3.0)
- `repos/HornetInHallownest/` — Modified [HornetInHallownest](https://github.com/jakobhellermann/hkmod-HornetInHallownest) (base commit `cbcc1c9e8062d905a2a332d3f6436b0cc697b728`, MIT)
- `dist/hk1578/` — Cross-platform install scripts (`install_macos_1578.sh`, `install_windows_1578.ps1`) and setup guide
- `docs/analysis-report.md` — Technical architecture & compatibility analysis report

## Building from Source

Requires `.NET SDK` (with `net472` / `netstandard2.0` targeting) and Hollow Knight `1.5.78.11833` + Modding API v77 DLLs placed in `repos/HollowConnect/vendor/references/` (and Silksong / HK refs configured for `HornetInHallownest`).

```bash
# HornetInHallownest (1.5.78)
dotnet build repos/HornetInHallownest/Source/HornetInHallownest.csproj -c Release -p:HkTarget=hk1578

# HollowConnect (1.5.78 Legacy)
dotnet build repos/HollowConnect/src/HKMP/HKMP.csproj -c Release
dotnet build repos/HollowConnect/src/HollowConnect.Core/HollowConnect.Core.csproj -c Release
dotnet build repos/HollowConnect/src/HollowConnect/HollowConnect.csproj -c Release
dotnet build repos/HollowConnect/src/HollowConnect.Steam/HollowConnect.Steam.csproj -c Release

# SilksongBossHealthBar & MacControllerFix
dotnet build src/BossHealthBar/BossHealthBar.csproj -c Release
dotnet build src/MacControllerFix/MacControllerFix.csproj -c Release
```

See [dist/hk1578/README.md](dist/hk1578/README.md) for installation and co-op usage instructions.

## Contributing

Pull requests are welcome and are configured to auto-merge directly once mergeable via `.github/workflows/auto-merge-pr.yml`.

## License

- HollowDuet original code (`src/BossHealthBar/`, `src/MacControllerFix/`, install scripts, docs, and workflows) is licensed under the **Mozilla Public License 2.0 (MPL-2.0)** — see [LICENSE](LICENSE).
- Third-party modified upstream repositories retain their original licenses:
  - `repos/HollowConnect/` — **GPL-3.0** (see `repos/HollowConnect/LICENSE`)
  - `repos/HornetInHallownest/` — **MIT** (see `repos/HornetInHallownest/LICENSE`)
