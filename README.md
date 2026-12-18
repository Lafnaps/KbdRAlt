# KbdRAlt

**Remap a key once and use it across Windows, even at sign-in.** Tap Caps Lock for the key above Tab, hold it for Caps Lock, or hold F11 to turn I, J, K and L into arrow keys. You can give a laptop keyboard and an external keyboard different bindings.

[**Download for Windows 11 x64**](https://github.com/Lafnaps/KbdRAlt/releases/tag/v0.3.3)  ·  [Installation](INSTALL.md)  ·  [Editor guide](PROFILES-0.3.md)  ·  [Recovery](RECOVERY.md)

![KbdRAlt showing the sample bindings for Right Alt, Caps Lock and an F11 navigation layer](docs/images/bindings.png)

*The editor shows a draft of the [example set](examples/caps-navigation.json). A fresh driver install changes only Right Alt.*

## Try it without installing a driver

1. Download **KbdRAlt-Editor-0.3.3-ui.6-win-x64.zip** from [Releases](https://github.com/Lafnaps/KbdRAlt/releases/tag/v0.3.3), extract it and open **KbdRAltConfig.exe**. The compact editor uses the [.NET 8 Desktop Runtime for Windows x64](https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe).
2. Choose **Sets → Open JSON…** and select **examples/caps-navigation.json**. Double-click **Caps Lock** to see its two actions.
3. In **Test**, try the tap and hold actions. The simulator shows which keys the draft would send. You can edit and export the set without changing your keyboard.

## Five ways to bind a key

| Action | What happens | Example |
| --- | --- | --- |
| Keep original | Cancel an inherited mapping for this profile or layer. | Keep Right Alt as AltGr on one keyboard. |
| Single key | The replacement follows the press and release of the original key. | Use Caps Lock as Escape. |
| Keyboard shortcut | A single press sends a shortcut once. Keys go down in order and come up in reverse. | Right Alt sends Left Alt + Left Shift. |
| Hold for layer | Other keys on the same keyboard change while you hold the layer key. | Hold F11 and press J for Left Arrow. |
| Tap / hold | Release early for one action or reach the threshold for the other. | Tap Caps Lock for Grave, hold for 450 ms to toggle Caps Lock. |

Mappings use physical key positions. The Grave key produces ё on a standard Russian layout. A shortcut is an **output** triggered by one key. For combinations on the input side, assign a layer key.

## Record, review and try a change

Choose **New binding** and press the key you want to change. Select an action and record the replacement. **List** is useful when Windows or an existing mapping intercepts the key.

<p align="center">
  <img src="docs/images/shortcut.png" width="43%" alt="New binding recording Right Ctrl as Ctrl + Shift + S">
  <img src="docs/images/changes.png" width="55%" alt="Review changes comparing saved rules and the draft across two layers">
</p>

**Changes** compares the entire draft, including bindings outside the current view. With the driver running, **Try for 15 s** temporarily applies the set and rolls it back automatically. Choose **Apply** to keep it. After setup you can close the editor. No tray process is required.

The editor follows the Windows theme by default. Choose light or dark and switch between English, العربية, 简体中文 and Русский in the sidebar.

## Install the driver for live remapping

Download **KbdRAlt-0.3.3-win-x64.zip** for the complete package. It includes the editor. Read [INSTALL.md](INSTALL.md) and keep [RECOVERY.md](RECOVERY.md) accessible on a second device before installing.

> [!WARNING]
> The driver affects **every keyboard** in the Windows keyboard class, including at the sign-in screen. Start on a test system. The default mapping replaces Right Alt, which some layouts need for AltGr. It switches languages only if Windows uses Left Alt + Left Shift for that action.

The x64 driver in v0.3.3 carries a [Microsoft attestation signature for testing](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings). This is a preview release without WHQL certification. Leave Secure Boot and Memory Integrity enabled. The editor and PowerShell scripts are unsigned. Check the release hashes before running them.

The first driver installation and driver upgrades require administrator rights and a restart. Subsequent profile changes apply live. The filter sits directly below `kbdclass`, so application-level input injection and firmware-only keys may take a different path. [Test a hardware key](gui/KEY-PROBE.md) before relying on it.

## Project

- [Build and test](BUILDING.md) · [Editor source](gui/) · [Release notes](RELEASE-NOTES-0.3.3.md)
- [Report a bug](https://github.com/Lafnaps/KbdRAlt/issues/new/choose) · [Ask a question](https://github.com/Lafnaps/KbdRAlt/discussions) · [Contribute](CONTRIBUTING.md)
- [GNU AGPL v3 or later](LICENSE). The keyboard connection design follows Microsoft's [kbfiltr sample](https://github.com/microsoft/Windows-driver-samples/tree/main/input/kbfiltr). See [third-party notices](THIRD-PARTY-NOTICES.txt).
