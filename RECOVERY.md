# Restore keyboard input

Keep these instructions available on a second device. The class filter can affect **all** physical keyboards, including one you plug in after a problem starts. Do not rely on a spare keyboard or Safe Mode alone.

## Windows starts and the mouse works

1. At sign-in, choose **Accessibility → On-Screen Keyboard**. In a session use **Settings → Accessibility → Keyboard → On-screen keyboard**.
2. If a binding caused the problem, open **KbdRAltConfig.exe**, choose **Pause** and review the set. If available, use **Sets → Restore previous**. For a temporary test, wait 15 seconds for rollback.
3. To remove the driver, open an elevated PowerShell in the extracted full release folder. Review `.\uninstall.ps1 -WhatIfOnly` first. If the listed packages are correct, run `.\uninstall.ps1` and restart. Keep the scripts together. The uninstaller removes the class filter registration as well as the package.

If the folder is missing, extract the full archive again from [Releases](https://github.com/Lafnaps/KbdRAlt/releases/tag/v0.3.3). Deleting the SYS file alone can leave a filter registration referencing a missing driver.

## Windows cannot reach a usable session

Restore your VM checkpoint or use **System Restore** from **Troubleshoot → Advanced options** in the Windows Recovery Environment if you have a restore point. BitLocker may ask for your recovery key.

### Advanced offline recovery

If a restore is unavailable, an administrator can remove only the KbdRAlt entry from the installed system's keyboard class filters. Use **Command Prompt** in the recovery environment. Check the Windows drive letter first. It can differ from the drive shown when Windows is running.

```bat
dir C:\Windows\System32\config\SYSTEM
reg load HKLM\OFF C:\Windows\System32\config\SYSTEM
reg query HKLM\OFF\Select /v Current
```

Substitute the correct drive. If Current equals `0x1`, use ControlSet001. For `0x2` use ControlSet002, and so on. Inspect the value before making any change.

```bat
set "K=HKLM\OFF\ControlSet001\Control\Class\{4D36E96B-E325-11CE-BFC1-08002BE10318}"
reg query "%K%" /v UpperFilters
```

**Only when the original list contained just kbdclass and the current list contains exactly kbdralt and kbdclass**, restore that single original entry.

```bat
reg add "%K%" /v UpperFilters /t REG_MULTI_SZ /d kbdclass /f
reg query "%K%" /v UpperFilters
```

If other filters are present, preserve them and their order. Consult the pre-installation backup in `ProgramData\kbdralt-upperfilters-backup-*.txt` on the Windows drive. If unsure, stop and get help. In all cases unload the hive before restarting.

```bat
reg unload HKLM\OFF
```

After input is restored, use the normal uninstaller to remove the package. See [installation and verification](INSTALL.md).
