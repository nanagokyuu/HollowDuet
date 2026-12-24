#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
GAME_DIR="${1:-$HOME/Library/Application Support/Steam/steamapps/common/Hollow Knight}"
MANAGED_DIR="$GAME_DIR/hollow_knight.app/Contents/Resources/Data/Managed"
MODS_DIR="$MANAGED_DIR/Mods"

if [ ! -d "$MANAGED_DIR" ]; then
    echo "Error: Hollow Knight Managed directory not found at: $MANAGED_DIR"
    echo "Usage: $0 \"/path/to/Hollow Knight\""
    exit 1
fi

if [ ! -f "$MANAGED_DIR/MMHOOK_Assembly-CSharp.dll" ]; then
    echo "Warning: MMHOOK_Assembly-CSharp.dll not found in $MANAGED_DIR."
    echo "Please install Hollow Knight Modding API v77 (moddingapi.v77.macos.zip) for 1.5.78 first!"
fi

mkdir -p "$MODS_DIR"
rm -rf "$MODS_DIR/HKMP" "$MODS_DIR/HornetInHallownest" "$MODS_DIR/MacControllerFix" "$MODS_DIR/SilksongBossHealthBar"
cp -R "$SCRIPT_DIR/Mods/HKMP" "$MODS_DIR/"
cp -R "$SCRIPT_DIR/Mods/HornetInHallownest" "$MODS_DIR/"
if [ -d "$SCRIPT_DIR/Mods/MacControllerFix" ]; then
    cp -R "$SCRIPT_DIR/Mods/MacControllerFix" "$MODS_DIR/"
fi
if [ -d "$SCRIPT_DIR/Mods/SilksongBossHealthBar" ]; then
    cp -R "$SCRIPT_DIR/Mods/SilksongBossHealthBar" "$MODS_DIR/"
fi
if [ -f "$MANAGED_DIR/HornetInHallownest.UnityCompat.dll" ] && [ -f "$MODS_DIR/HornetInHallownest/managed/HornetInHallownest.UnityCompat.dll" ]; then
    cp -f "$MODS_DIR/HornetInHallownest/managed/HornetInHallownest.UnityCompat.dll" "$MANAGED_DIR/HornetInHallownest.UnityCompat.dll"
fi
rm -f "$MODS_DIR/HornetInHallownest/unityscenerepacker.dll" "$MODS_DIR/HornetInHallownest/libunityscenerepacker.so"
xattr -dr com.apple.quarantine "$MODS_DIR/HKMP" "$MODS_DIR/HornetInHallownest" "$MODS_DIR/MacControllerFix" "$MODS_DIR/SilksongBossHealthBar" 2>/dev/null || true

echo "Installed HKMP (HollowConnect + Steam), HornetInHallownest, MacControllerFix, and SilksongBossHealthBar into:"
echo "  $MODS_DIR"
echo ""
echo "Reminder:"
echo "  1. Ensure Hollow Knight is on 1.5.78.11833 (Legacy) with Modding API v77 installed."
echo "  2. Ensure Hollow Knight: Silksong (macOS) is installed alongside Hollow Knight (or configure SilksongPath)."
echo "  3. First launch will prepare Silksong.*.dll and require restarting the game once."
