# KbdRAlt editor guide

Open **KbdRAltConfig.exe**. The editor uses [Microsoft .NET 8 Desktop Runtime x64](https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe). Use `.\KbdRAltConfig.exe --editor-v2` in PowerShell to open the full editor if an installed driver has not started yet. The driver is optional for editing, simulation and export.

## Your first binding

1. Under **Bindings**, choose a keyboard profile and a layer. Leave **All keyboards** and **Base** selected for a global binding.
2. Select **New binding** and press the key to change. Esc records Escape. Click **×** to cancel recording. Pick **List** for a key already remapped or a shortcut that would trigger a system action. The pencil next to the scan code lets you enter a code manually.
3. Choose an action and click the replacement field. Press one key or record a shortcut by pressing the keys together. A fresh recording replaces the previous shortcut. **+ List** appends one key at a time, up to eight.
4. Choose **Add** to update the draft. Double-click a row to edit it. Use **Test** to simulate the result before you change the keyboard.

![Recording the source key for a new binding in light mode](docs/images/light-new.png)

## A worked example

Under **Sets → Open JSON…**, choose [caps-navigation.json](examples/caps-navigation.json). Import replaces the draft, so export your work first. This example has three base bindings and four more on the Navigation layer.

| Press | Result in the example |
| --- | --- |
| Right Alt | Left Alt down, Left Shift down, Left Shift up, Left Alt up. The shortcut fires once on the initial press. |
| Tap Caps Lock | Send scan code 29, the Grave key on US keyboards and ё on a Russian layout. |
| Hold Caps Lock | Toggle Caps Lock when the 450 ms threshold is reached, even before you release it. |
| Hold F11 and press I, J, K or L | Up, Left, Down or Right on that keyboard. Release F11 to return to Base. |

For a **Tap / hold** binding you can choose a single key or shortcut for each action. The threshold ranges from 150 to 1500 ms. Pressing another non-modifier while a tap is pending commits the tap first. **Hold for layer** is a separate action. When several layer keys are held, the most recently pressed one still down wins.

In **Test**, try the three sequences below with the example set. A plus sign presses a key, a minus sign releases it, and an unsigned number advances the simulated clock in milliseconds. Use **Run test** to check the output.

```text
+3A 449 -3A
+3A 450 -3A
+57 +24 -24 -57
```

Run one line at a time. Expect Grave, Caps Lock and Left Arrow respectively. The simulator tests the draft. **Test a key** examines a physical key and may trigger its normal action.

## Profiles, layers and search

Under **Profiles & layers**, create a profile to make exceptions for one keyboard. Select the Windows device and choose **Link**. Verify the device ID when several keyboards have similar names. A USB connection and a Bluetooth connection can have separate IDs. You can link both to the same profile.

Turn on **All bindings** to see inherited rules. Editing one creates an override. Deleting the override restores inheritance. **Keep original** makes the physical key pass through even when a parent profile changes it. A set supports 16 layers including Base, up to 63 device links and 1 MiB of compiled rules.

Press **Ctrl+F** or use the keyboard button beside the search field. Search checks both sides of a binding in the current profile and layer, including the long action. Try `Right Alt`, `Ctrl+Shift+S` or `E0:38`.

## Review and apply

- **Changes** compares the entire draft with the last saved set, including filtered rows, profiles and device links.
- **Try for 15 s** applies a temporary set. Wait for automatic rollback. **Apply** saves the whole set after confirmation. Windows may request administrator permission. Both buttons require the running driver.
- **Pause** temporarily bypasses remapping. **Sets → Restore previous** is available when a saved previous set exists.
- **Export JSON…** creates a portable set without device IDs. Link devices again after import.

The sidebar controls language and theme. English and the Windows app theme are the defaults. Language and theme preferences are per user. Applied bindings are machine-wide.

## Command line

The full package includes `Set-KbdRAltProfile.ps1`. In an elevated PowerShell, use `.\Set-KbdRAltProfile.ps1 -Path .\examples\caps-navigation.json -Preview` for a temporary test. Omitting `-Preview` saves the whole set. Use `-Rollback` to return to the previous saved generation. The optional `-ExpectedRevision` guards against replacing a newer edit.

[Hardware key diagnostics](gui/KEY-PROBE.md) · [Project and releases](https://github.com/Lafnaps/KbdRAlt)
