# KbdRAlt 0.3.3 · Windows 11 x64 testing preview

The driver now has a Microsoft attestation signature. Install it once, restart Windows, then edit your keyboard settings live. The profile editor can also run on its own.

| Choose a download | Contents |
| --- | --- |
| [**KbdRAlt-0.3.3-win-x64.zip**](https://github.com/Lafnaps/KbdRAlt/releases/download/v0.3.3/KbdRAlt-0.3.3-win-x64.zip) | Driver 0.3.3.0, editor 0.3.3-ui.6, setup and removal scripts, example and recovery guide |
| [**KbdRAlt-Editor-0.3.3-ui.6-win-x64.zip**](https://github.com/Lafnaps/KbdRAlt/releases/download/v0.3.3/KbdRAlt-Editor-0.3.3-ui.6-win-x64.zip) | Portable editor, simulator, key probe and example set. Try it without installing the driver. |
| [SHA256SUMS.txt](https://github.com/Lafnaps/KbdRAlt/releases/download/v0.3.3/SHA256SUMS.txt) | SHA-256 checksums for both archives |

![KbdRAlt editor with Right Alt, tap or hold Caps Lock, and a navigation layer](https://raw.githubusercontent.com/Lafnaps/KbdRAlt/v0.3.3/docs/images/bindings.png)

## Changes since 0.1.0

- Single-key remaps, shortcuts on **press**, tap or hold actions, keyboard-local layers and explicit pass-through.
- Global bindings with per-keyboard exceptions. Save portable sets as JSON.
- Record keys by pressing them. Search inputs and outputs, simulate events and review the complete set before applying it.
- Try changes for 15 seconds with automatic rollback. Pause remapping or restore the previous saved set.
- Compact editor with light, dark and system themes in English, Arabic, Simplified Chinese and Russian.

## Before you install

The editor requires [.NET 8 Desktop Runtime x64](https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe). It and the scripts are unsigned. The driver uses [Microsoft attestation signing for testing](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings). This preview has no WHQL certification. No local signing or Windows test mode is needed.

**This filter affects all keyboards, including at sign-in.** Start on a recoverable test system. Read [Installation](https://github.com/Lafnaps/KbdRAlt/blob/v0.3.3/INSTALL.md) and [Recovery](https://github.com/Lafnaps/KbdRAlt/blob/v0.3.3/RECOVERY.md). Check the archive hash and extract the full ZIP. From its folder in elevated PowerShell, run `.\deploy.ps1 -WhatIfOnly`. If the checks pass and you want the default mapping, run `.\deploy.ps1` and restart Windows.

A fresh install maps only **Right Alt → Left Alt + Left Shift**, replacing AltGr on layouts that use it. Caps Lock and the navigation layer are optional examples. Try **Sets → Open JSON… → examples/caps-navigation.json** in the [editor](https://github.com/Lafnaps/KbdRAlt/blob/v0.3.3/PROFILES-0.3.md).
