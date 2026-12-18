# Check a hardware key

Use **Test → Test a key** or run `KbdRAltConfig.exe --key-probe`. The probe works without the driver. **Test** by itself simulates draft rules.

1. Enter the key label, for example M4, and choose **Start test**. Optional G-Helper integration reads newly logged, recognized ASUS events during the test.
2. Press and release Left Shift on the same keyboard to identify its input device. Skip this comparison if needed.
3. When prompted, hold the key for about a second and release it. Keep the window active. Use only the requested key during the eight-second test. Its normal action can still run.
4. Record whether the normal action occurred. Save a JSON report only if you want to inspect or share the result. Review the report before sharing. It can include your computer model, device family, key label, codes, timing and comments.

A press and release on the same keyboard as Left Shift make the key a candidate for remapping. Consumer Control, vendor HID events or a firmware action may have no corresponding keyboard scan code. A single physical keyboard may appear as several devices. Existing mappings can also change the code you see.

## ASUS M4 release timing

`KbdRAltConfig.exe --m4-release` is a diagnostic for the ROG Zephyrus M16 GU604VY. It monitors the ASUS vendor collection FF31:0076 on 0B05:19B6 COL03. Leave M4 released during the two-second baseline. Follow the prompts for four holds of 1, 3, 3 and 1 seconds. Keep the window active. An optional mouse marker records the physical release time.

The JSON report includes raw vendor reports, relative timing and packet order. A `release-candidate` identifies a repeated signal near release. It does not enable mapping or suppress the normal M4 action. A missing signal or an interrupted trial can also be useful when reporting compatibility.
