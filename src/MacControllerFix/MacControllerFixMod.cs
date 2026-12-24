using System;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using InControl;
using InControl.NativeDeviceProfiles;
using Modding;
using MonoMod.RuntimeDetour;
using UnityEngine;

namespace HollowDuet.MacControllerFix;

public sealed class MacControllerFixMod : Mod
{
    private const BindingFlags StaticAll = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private static Hook? _attachDeviceHook;
    private static bool _hooksInstalled;
    private static bool _reloadedOnce;
    private static InputDevice? _lastDevice;

    public MacControllerFixMod() : base("MacControllerFix")
    {
        if (!IsMacOs()) return;

        InstallHooksOnce();
        EnableMacMFiInput();
    }

    public override string GetVersion() => "1.0.0";

    public override void Initialize()
    {
        if (!IsMacOs()) return;

        InstallHooksOnce();
        Log($"Initialized on {Application.platform}; EnableNativeInput={InputManager.EnableNativeInput}, NativeInputEnableMFi={InputManager.NativeInputEnableMFi}, Devices={InputManager.Devices.Count}, ActiveDevice='{InputManager.ActiveDevice?.Name}' (Style={InputManager.ActiveDevice?.DeviceStyle}, Known={InputManager.ActiveDevice?.IsKnown})");
    }

    private static bool IsMacOs() =>
        Application.platform == RuntimePlatform.OSXPlayer ||
        Application.platform == RuntimePlatform.OSXEditor;

    private void InstallHooksOnce()
    {
        if (_hooksInstalled) return;
        _hooksInstalled = true;

        try
        {
            var attachMethod = typeof(InputManager).GetMethod(
                nameof(InputManager.AttachDevice),
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(InputDevice) },
                null);

            if (attachMethod != null)
            {
                _attachDeviceHook = new Hook(
                    attachMethod,
                    typeof(MacControllerFixMod).GetMethod(nameof(OnAttachDevice), StaticAll)!);
            }
        }
        catch (Exception ex)
        {
            LogError($"Failed to hook InputManager.AttachDevice: {ex}");
        }

        // Hook in constructor so our MapControllerButtons hook executes inside HornetInHallownest's wrapper.
        On.InputHandler.SetActiveGamepadType += OnSetActiveGamepadType;
        On.InputHandler.MapControllerButtons += OnMapControllerButtons;
    }

    private void EnableMacMFiInput()
    {
        if (_reloadedOnce) return;
        _reloadedOnce = true;

        try
        {
            if (PlayerPrefs.GetInt("NativeInput", 0) != 1)
            {
                PlayerPrefs.SetInt("NativeInput", 1);
                PlayerPrefs.Save();
            }

            var mgr = UnityEngine.Object.FindObjectOfType<InControlManager>();
            if (mgr != null)
            {
                mgr.enableNativeInput = true;
                mgr.nativeInputEnableMFi = true;
            }

            SetStaticProperty(typeof(InputManager), nameof(InputManager.EnableNativeInput), true);
            SetStaticProperty(typeof(InputManager), nameof(InputManager.NativeInputEnableMFi), true);

            // Prevent raw HID PS5 and virtual/synthetic Xbox 360 devices (Razer VirtualControllerDriverKit,
            // AppleGCSyntheticDevice GamePad-1) from hijacking or duplicating Apple GCController (MFi).
            InputManager.HideDevicesWithProfile(typeof(PlayStation5MacNativeProfile));
            InputManager.HideDevicesWithProfile(typeof(MicrosoftXbox360ControllerMacNativeProfile));
            InputManager.HideDevicesWithProfile(typeof(Xbox360DriverMacNativeProfile));

            ReloadInputManagerSafely();
        }
        catch (Exception ex)
        {
            LogError($"Failed to enable macOS MFi native input: {ex}");
        }
    }

    private void ReloadInputManagerSafely()
    {
        var imType = typeof(InputManager);
        var setsField = imType.GetField("playerActionSets", StaticAll);
        var attachSetMethod = imType.GetMethod("AttachPlayerActionSet", StaticAll);

        List<PlayerActionSet>? savedSets = null;
        if (setsField?.GetValue(null) is List<PlayerActionSet> currentSets && currentSets.Count > 0)
        {
            savedSets = new List<PlayerActionSet>(currentSets);
        }

        var eventFieldNames = new[]
        {
            "OnSetup",
            "OnUpdate",
            "OnReset",
            "OnActiveDeviceChanged",
            "OnDeviceAttached",
            "OnDeviceDetached",
            "OnUpdateDevices",
            "OnCommitDevices",
        };
        var savedEvents = new Dictionary<string, object?>(eventFieldNames.Length);
        foreach (var name in eventFieldNames)
        {
            var f = imType.GetField(name, StaticAll);
            if (f != null) savedEvents[name] = f.GetValue(null);
        }

        InputManager.Reload();

        foreach (var kv in savedEvents)
        {
            if (kv.Value == null) continue;
            var f = imType.GetField(kv.Key, StaticAll);
            if (f != null && f.GetValue(null) == null)
            {
                f.SetValue(null, kv.Value);
            }
        }

        if (savedSets != null && attachSetMethod != null)
        {
            foreach (var set in savedSets)
            {
                if (set != null) attachSetMethod.Invoke(null, new object[] { set });
            }
        }

        var heroActions = InputHandler.Instance?.inputActions;
        if (heroActions != null && attachSetMethod != null && (savedSets == null || !savedSets.Contains(heroActions)))
        {
            attachSetMethod.Invoke(null, new object[] { heroActions });
        }

        Log($"Reloaded InputManager with macOS NativeInput + MFi enabled (restored {savedSets?.Count ?? 0} PlayerActionSet(s)).");
    }

    private static void OnAttachDevice(Action<InputDevice> orig, InputDevice inputDevice)
    {
        if (inputDevice == null) return;

        var infoSummary = DescribeNativeInfo(inputDevice);

        if (inputDevice.IsUnknown)
        {
            Modding.Logger.Log($"[MacControllerFix] Ignoring unknown controller: Name='{inputDevice.Name}', Meta='{inputDevice.Meta}', Style={inputDevice.DeviceStyle}{infoSummary}");
            return;
        }

        if (IsVirtualOrGhostMacDevice(inputDevice))
        {
            Modding.Logger.Log($"[MacControllerFix] Ignoring virtual/synthetic controller: Name='{inputDevice.Name}', Meta='{inputDevice.Meta}', Style={inputDevice.DeviceStyle}{infoSummary}");
            return;
        }

        if (inputDevice.DeviceStyle == InputDeviceStyle.PlayStation5 && HasAttachedMFiDevice())
        {
            Modding.Logger.Log($"[MacControllerFix] Ignoring duplicate raw HID PS5 device while MFi is active: Name='{inputDevice.Name}'{infoSummary}");
            return;
        }

        Modding.Logger.Log($"[MacControllerFix] Attaching controller: Name='{inputDevice.Name}', Meta='{inputDevice.Meta}', Style={inputDevice.DeviceStyle}, Known={inputDevice.IsKnown}{infoSummary}");
        orig(inputDevice);
    }

    private static bool IsVirtualOrGhostMacDevice(InputDevice device)
    {
        if (IsMFiDevice(device)) return false;

        if (device is NativeInputDevice native)
        {
            var info = native.Info;
            // Razer VirtualControllerDriverKit & AppleGCSyntheticDevice ("GamePad-1") both spoof 0x045E:0x028E.
            if (info.vendorID == 0x045E && info.productID == 0x028E) return true;
            if (info.vendorID == 0x1532) return true; // Razer virtual HID devices
            if (ContainsIgnoreCase(info.name, "Razer") ||
                ContainsIgnoreCase(info.name, "Virtual") ||
                ContainsIgnoreCase(info.name, "GamePad-"))
            {
                return true;
            }
        }

        var desc = $"{device.Name} {device.Meta}";
        if (ContainsIgnoreCase(desc, "Razer") ||
            ContainsIgnoreCase(desc, "VirtualJoystic") ||
            ContainsIgnoreCase(desc, "GamePad-"))
        {
            return true;
        }

        // On macOS with MFi enabled, non-MFi Xbox 360 devices are virtual drivers (Razer/AppleGC/Steam).
        if (device.DeviceStyle == InputDeviceStyle.Xbox360) return true;

        return false;
    }

    private static string DescribeNativeInfo(InputDevice device)
    {
        if (device is not NativeInputDevice native) return string.Empty;
        var info = native.Info;
        return $", VID=0x{info.vendorID:X4}, PID=0x{info.productID:X4}, RawName='{info.name}', Driver={info.driverType}";
    }

    private static bool HasAttachedMFiDevice()
    {
        var devices = InputManager.Devices;
        if (devices == null) return false;
        for (var i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            if (d != null && d.IsAttached && IsMFiDevice(d)) return true;
        }
        return false;
    }

    private static void OnSetActiveGamepadType(
        On.InputHandler.orig_SetActiveGamepadType orig,
        InputHandler self,
        InputDevice inputDevice)
    {
        if (inputDevice != null) _lastDevice = inputDevice;
        orig(self, inputDevice);

        if (inputDevice == null || !IsPlayStationLike(inputDevice)) return;

        if (self.activeGamepadType != GamepadType.PS4)
        {
            self.activeGamepadType = GamepadType.PS4;
            Modding.Logger.Log($"[MacControllerFix] Mapped '{inputDevice.Name}' (Style={inputDevice.DeviceStyle}) -> GamepadType.PS4");
            self.MapControllerButtons(GamepadType.PS4);
        }
    }

    private static void OnMapControllerButtons(
        On.InputHandler.orig_MapControllerButtons orig,
        InputHandler self,
        GamepadType gamePadType)
    {
        orig(self, gamePadType);

        var actions = self.inputActions;
        if (actions == null) return;

        var device = _lastDevice != null && _lastDevice.IsAttached
            ? _lastDevice
            : InputManager.ActiveDevice;
        if (device == null || !device.IsAttached) return;

        if (IsMFiDevice(device))
        {
            // On AppleMFiExtendedGamepadNativeProfile & DualShock4MFiNativeProfile:
            //   Right-side Options / Menu button   -> InputControlType.Menu (106)
            //   Left-side Create / Share button    -> InputControlType.Options (104)
            actions.pause.RemoveBinding(new DeviceBindingSource(InputControlType.Options));
            actions.pause.AddBinding(new DeviceBindingSource(InputControlType.Menu));

            actions.openInventory.AddBinding(new DeviceBindingSource(InputControlType.Options));
            actions.openInventory.AddBinding(new DeviceBindingSource(InputControlType.TouchPadButton));

            Modding.Logger.Log($"[MacControllerFix] Applied macOS MFi Pause(Menu)/Inventory(Options) bindings for '{device.Name}'");
        }
        else if (device.DeviceStyle == InputDeviceStyle.PlayStation5)
        {
            actions.pause.AddBinding(new DeviceBindingSource(InputControlType.Options));
            actions.openInventory.AddBinding(new DeviceBindingSource(InputControlType.TouchPadButton));
            actions.openInventory.AddBinding(new DeviceBindingSource(InputControlType.Create));
        }
    }

    private static bool IsMFiDevice(InputDevice? device)
    {
        if (device == null) return false;
        if (device.DeviceStyle == InputDeviceStyle.AppleMFi) return true;
        return ContainsIgnoreCase(device.Name, "MFi") || ContainsIgnoreCase(device.Meta, "MFi");
    }

    private static bool IsPlayStationLike(InputDevice? device)
    {
        if (device == null) return false;
        if (device.DeviceStyle == InputDeviceStyle.PlayStation5 ||
            device.DeviceStyle == InputDeviceStyle.PlayStation4)
        {
            return true;
        }

        if (!IsMFiDevice(device)) return false;

        var desc = $"{device.Name} {device.Meta}";
        return ContainsIgnoreCase(desc, "DualSense") ||
               ContainsIgnoreCase(desc, "PlayStation") ||
               ContainsIgnoreCase(desc, "DualShock") ||
               ContainsIgnoreCase(desc, "PS5") ||
               ContainsIgnoreCase(desc, "PS4") ||
               ContainsIgnoreCase(desc, "Wireless Controller");
    }

    private static bool ContainsIgnoreCase(string? haystack, string needle) =>
        haystack != null && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

    private static void SetStaticProperty(Type type, string propertyName, object value)
    {
        var prop = type.GetProperty(propertyName, StaticAll);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(null, value, null);
            return;
        }

        var backingField = type.GetField($"<{propertyName}>k__BackingField", StaticAll);
        backingField?.SetValue(null, value);
    }
}
