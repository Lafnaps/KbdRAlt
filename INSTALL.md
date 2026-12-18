# Install KbdRAlt 0.3.3 on Windows 11 x64

Use **KbdRAlt-0.3.3-win-x64.zip** from the [v0.3.3 release](https://github.com/Lafnaps/KbdRAlt/releases/tag/v0.3.3). This testing package includes the driver, editor, installation scripts and a sample profile. GitHub's automatic source archives contain source code only.

**Just exploring?** Open `KbdRAltConfig.exe --editor-v2` from a terminal in the extracted folder. You can try the [example](PROFILES-0.3.md) in the simulator without installing anything else if the .NET 8 Desktop Runtime x64 is present.

## Before installation

- Use a test machine or a VM with a checkpoint. A keyboard class filter affects every keyboard and can affect sign-in. Read [RECOVERY.md](RECOVERY.md) on another device first. Keep a working mouse and, if applicable, your BitLocker recovery key available.
- Try **Left Alt + Left Shift**. The only fresh-install rule sends this shortcut when you press **Right Alt**. It switches input languages only when Windows is configured that way. If you type with AltGr, this default will replace that function. You can choose another key after setup.
- A driver upgrade needs a restart. Export existing sets and note device links before updating. The installer preserves an active v2 set. A legacy v1 rule table can be replaced by the default rule. Back it up first.
- This is a [Microsoft attestation-signed preview for testing](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings). The driver requires no local certificate, WDK or test-signing mode. Leave security settings unchanged. The editor needs the [Microsoft .NET 8 Desktop Runtime x64](https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe). The driver runs without the editor.

## 1. Verify and extract

In PowerShell, from the download folder, compute the archive hash and compare the entire value against **SHA256SUMS.txt** on the release page.

```powershell
Get-FileHash .\KbdRAlt-0.3.3-win-x64.zip -Algorithm SHA256
```

Stop on a mismatch. After verification, extract all files to a new folder. Keep the directory structure intact. Use a location you trust, with no write access for other users. The PowerShell scripts and the editor do not have Authenticode signatures. If Windows blocks scripts, follow your administrator's policy.

## 2. Check the package and machine

Open **PowerShell as administrator** in the extracted folder containing `deploy.ps1`. Run these checks first.

```powershell
Get-AuthenticodeSignature .\package\kbdralt.sys, .\package\kbdralt.cat |
    Select-Object Status, @{Name='Signer'; Expression={$_.SignerCertificate.Subject}}
.\deploy.ps1 -WhatIfOnly
```

Both files should show **Valid** and **Microsoft Windows Hardware Compatibility Publisher**. Check the filter list and proposed rules. Stop if the signature or the preflight fails, if another keyboard filter is present or if the mapping is unsuitable. Avoid `-Force`. An existing Windows Scancode Map can also change the driver's output. Review any warning before proceeding.

## 3. Install and restart

```powershell
.\deploy.ps1
```

Wait for the script to finish successfully. Keep the extracted folder and the backup under `%ProgramData%\kbdralt-upperfilters-backup-*.txt`. Restart Windows once. The installer does not restart the computer. Do not install the INF by right-clicking it. That bypasses the existing-filter check.

## 4. Check the result

Open `KbdRAltConfig.exe`. **Driver active** indicates that the editor can see the driver. If the editor opened before the restart, close and reopen it. The portable editor has no background process or Start menu installer.

```powershell
Get-CimInstance Win32_SystemDriver -Filter "Name='kbdralt'" |
    Select-Object State, PathName
Get-PnpDevice -Class Keyboard -PresentOnly | ForEach-Object {
    (Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName DEVPKEY_Device_Stack).Data -join ' -> '
}
```

Look for **Running** and `\Driver\kbdclass -> \Driver\kbdralt` in the device stacks. The order in the registry is the reverse, `kbdralt` before `kbdclass`. Test ordinary typing and Right Alt in a text editor. If a hardware key behaves differently, see the [key probe](https://github.com/Lafnaps/KbdRAlt/blob/v0.3.3/gui/KEY-PROBE.md).

For live changes use [the editor](PROFILES-0.3.md). **Try for 15 s** rolls back automatically. **Apply** saves the whole set. Neither requires another restart.

## Uninstall

Use the full extracted folder. In an elevated PowerShell, preview the package names first. The script removes all installed packages whose original INF is `kbdralt.inf`.

```powershell
.\uninstall.ps1 -WhatIfOnly
```

If the list is correct, run `.\uninstall.ps1` and restart Windows. The script removes the filter and restores any Scancode Map entries it migrated where possible. It leaves stored rules by default. Keep the recovery instructions available until the keyboard works again. You can then remove the portable application folder.
