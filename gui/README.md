# KbdRAlt Config

The Windows x64 editor uses WPF and .NET 8. English, Arabic, Simplified Chinese and Russian resources are embedded in the executable. Preferences follow the current user. Applying a set changes the system keyboard configuration.

[Editor guide](../PROFILES-0.3.md) · [Hardware key tests](KEY-PROBE.md) · [Build and test](../BUILDING.md)

| Option | Window |
| --- | --- |
| `--editor-v2` | Full editor with profiles, layers and simulator. Use this explicitly if the driver is installed but has not started. |
| `--legacy` | Classic rule table editor for older installations. |
| `--key-probe` | Foreground diagnostic for one hardware key. |
| `--m4-release` | Model-specific ASUS M4 timing test. |

For automation use [Set-KbdRAltProfile.ps1](../Set-KbdRAltProfile.ps1) with the full package. Normal editing and simulation do not need elevation.
