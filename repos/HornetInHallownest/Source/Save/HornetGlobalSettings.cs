// ReSharper disable UnassignedField.Global

namespace HornetInHallownest.Save;

// Root of the mod's global (cross-save) settings, serialized to HornetInHallownestMod.GlobalSettings.json.
public sealed class HornetGlobalSettings {
    // Override of the Silksong install folder. Can point either to `Hollow Knight Silksong_Data` or its parent folder.
    // When null, attempt to autodetect next to hollow knight.
    public string? SilksongPath;

    public InputSettings Controls = new();

    // New games start on Hornet instead of the Knight.
    public bool StartAsHornet = true;

    // Keep Hornet completely maxed out independent of HK save progression (10 masks, 18 silk, 3 silk hearts,
    // level 4 needle/pouch/kit, all abilities, crests, crest sockets, Eva upgrades, and tools).
    public bool MaxedHornet = true;

    // All crests are usable from the start. Can be disabled later.
    public bool UnlockAllCrests;
    // All tools are usable from the start. Can be disabled later.
    public bool UnlockAllTools;

    // Reduce hornets size to the one of the Knight, to fit through low passages.
    public bool KnightHeight = true;

    // Double all damage taken while controlling Hornet.
    public bool LoreAccurateHornet;

    // How remote Hornet players' thrown tools are displayed locally (HKMP 1.5.78):
    // 0 = Off, 1 = Clean (tool bodies only; hides lightning/explosion clutter), 2 = Full (all synced tool effects).
    public int RemoteHornetTools = 1;

    // When true, switching will keep both the Knight and Hornet active and controllable, however only the "primary"
    // target will be able to interact, get targeted by enemies, show HUD, etc.
    public bool BothActive;
}
