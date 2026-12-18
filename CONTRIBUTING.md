# Contributing

## Where things go

- **A reproducible defect** → [an issue](https://github.com/Lafnaps/KbdRAlt/issues/new/choose).
  The form asks for two things up front; please do not skip them. The device stack output
  distinguishes "the driver is not working" from "the driver is not attached", which look
  identical from outside, and the version has to come from the service's `ImagePath` because
  the binary is not in `System32\drivers`.
- **A question** → [Discussions → Q&A](https://github.com/Lafnaps/KbdRAlt/discussions/categories/q-a).
- **An opinion about the design** → [Discussions → Ideas](https://github.com/Lafnaps/KbdRAlt/discussions/categories/ideas).
- **A dead keyboard** → [RECOVERY.md](RECOVERY.md), before anything else.

## Testing the preview

Use the [signed test package](https://github.com/Lafnaps/KbdRAlt/releases/tag/v0.3.3) on a recoverable Windows 11 x64 system. For a binding problem, include a minimal rule, the keyboard connection, and whether the simulator produced the same result. For editor issues include language, theme, display scaling and the editor version. Review reports and remove personal data before posting.

The 0.3 driver maps one input key at a time. Per-application profiles, arbitrary macros and a user-mode keystroke stream are outside the current design.

## If you send code

- Save PowerShell scripts as UTF-8 with a BOM for Windows PowerShell 5.1 compatibility.
- Use English for documentation, comments and script output. Keep all four UI language packs in sync.
- Run the relevant [tests](BUILDING.md). Test driver changes under Driver Verifier in a VM before review.
- Contributions use AGPL-3.0-or-later.

## A warning about the one trap that wastes the most time

In the keyboard class `UpperFilters` value, drivers are listed bottom-up: the first entry
sits closest to the port driver. `kbdralt` must come **before** `kbdclass`. Append it instead
and the driver loads, the service reports `Running`, and it does absolutely nothing, because
`IOCTL_INTERNAL_KEYBOARD_CONNECT` travels downward from `kbdclass` and never reaches it.

Service state proves nothing here. Check the stack.
