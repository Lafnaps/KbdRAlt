// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace KbdRAlt.Config;

/// <summary>
/// Minimal service state query straight against the Service Control Manager.
///
/// System.ServiceProcess.ServiceController would need a NuGet package. This tool
/// configures a kernel driver and should build offline from a clean checkout, so a few
/// lines of P/Invoke are preferable to a dependency.
/// </summary>
internal static class ServiceQuery
{
    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SERVICE_QUERY_STATUS = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType, dwCurrentState, dwControlsAccepted,
                    dwWin32ExitCode, dwServiceSpecificExitCode,
                    dwCheckPoint, dwWaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, out SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    /// <summary>Returns null when the service does not exist.</summary>
    public static string? StateOf(string serviceName)
    {
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return null;
        try
        {
            IntPtr svc = OpenServiceW(scm, serviceName, SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return null;
            try
            {
                if (!QueryServiceStatus(svc, out var st)) return null;
                return st.dwCurrentState switch
                {
                    1 => "Stopped",
                    2 => "StartPending",
                    3 => "StopPending",
                    4 => "Running",
                    5 => "ContinuePending",
                    6 => "PausePending",
                    7 => "Paused",
                    _ => Loc.F("ServiceState",st.dwCurrentState),
                };
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }
}

/// <summary>Reading and writing the driver's rule value, and reporting driver health.</summary>
public static class SystemState
{
    private const string ParametersKey =
        @"SYSTEM\CurrentControlSet\Services\kbdralt\Parameters";
    public const string Global = "Rules";
    public static string Target { get; set; } = Global;

    public static string[] Devices()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ParametersKey + @"\Runtime");
        using var stored = Registry.LocalMachine.OpenSubKey(ParametersKey);
        return (key?.GetValueNames() ?? []).Where(id => !id.StartsWith(':')).Concat((stored?.GetValueNames() ?? [])
            .Where(n => n.StartsWith("Device:", StringComparison.OrdinalIgnoreCase)).Select(n => n[7..]))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string? Applied(string instance)
    {
        using var key = Registry.LocalMachine.OpenSubKey(ParametersKey + @"\Runtime");
        if (key?.GetValue(instance) is not byte[] { Length: 16 } b) return null;
        var src = BitConverter.ToUInt32(b);
        var name = (src & 7) switch { 1 => Loc.T("GlobalRules"), 2 => Loc.T("DeviceProfile"), 3 => Loc.T("Passthrough"), _ => Loc.T("DefaultRule") };
        var error = BitConverter.ToUInt32(b, 12);
        return $"{name}{((src & 8) != 0 ? Loc.T("PreviewSuffix") : "")} · {BitConverter.ToUInt32(b,4):X8}"
            + (error != 0 ? Loc.F("CodeRejected",error) : BitConverter.ToUInt32(b,8) != 0 ? Loc.T("WaitRelease") : "");
    }
    public static bool IsBypassed()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ParametersKey);
        return key?.GetValue("Bypass") is int n && n == 1;
    }
    private const string KeyboardLayoutKey =
        @"SYSTEM\CurrentControlSet\Control\Keyboard Layout";
    private const string KeyboardClassKey =
        @"SYSTEM\CurrentControlSet\Control\Class\{4D36E96B-E325-11CE-BFC1-08002BE10318}";

    public static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // ---------------------------------------------------------------- rules

    public static byte[]? ReadBlob()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ParametersKey);
        return key?.GetValue(Target) as byte[];
    }

    public static void Apply(string op, string target, byte[]? blob)
    {
        if (target != Global && !(target.StartsWith("Device:", StringComparison.Ordinal) &&
            target.Length <= 206 && target.Length > 7 && !target.Any(char.IsControl)))
            throw new ArgumentException(Loc.T("InvalidProfile"));
        using var key = Registry.LocalMachine.CreateSubKey(ParametersKey, writable: true)
            ?? throw new InvalidOperationException(Loc.T("NoParams"));
        if (op == "enable" || op == "bypass") {
            key.SetValue("Bypass", op == "bypass" ? 1 : 0, RegistryValueKind.DWord);
            return;
        }
        if (Profiles.ProfileStore.Active != Guid.Empty) throw new InvalidOperationException(Loc.T("UseEditor"));
        if (op == "reset") {
            key.DeleteValue(target, false);
            key.DeleteValue("Trial:" + target, false);
            return;
        }
        if (op != "save" && op != "preview") throw new ArgumentException(Loc.T("UnknownOp"));
        if (blob is null || blob.Length > Limits.HeaderSize + Limits.MaxRules * Limits.RuleSize ||
            BlobSerializer.TryParse(blob, out _) is null) throw new ArgumentException(Loc.T("InvalidTable"));
        if (op == "preview") {
            var expires = BitConverter.GetBytes(DateTime.UtcNow.AddSeconds(15).ToFileTimeUtc());
            key.SetValue("Trial:" + target, expires.Concat(blob).ToArray(), RegistryValueKind.Binary);
        } else {
            key.SetValue(target, blob, RegistryValueKind.Binary);
            key.DeleteValue("Trial:" + target, false);
        }
    }

    public sealed record Status(
        bool ServiceInstalled,
        string ServiceState,
        bool FilterRegistered,
        bool FilterOrderCorrect,
        string UpperFilters,
        bool ScancodeMapPresent,
        bool RulesPresent);

    public static Status Query()
    {
        string? svcState = ServiceQuery.StateOf("kbdralt");
        bool installed = svcState is not null;
        string state = svcState ?? Loc.T("NotInstalled");

        string upper = "";
        bool registered = false, orderOk = false;
        using (var cls = Registry.LocalMachine.OpenSubKey(KeyboardClassKey))
        {
            if (cls?.GetValue("UpperFilters") is string[] filters)
            {
                upper = string.Join(", ", filters);
                int us = Array.FindIndex(filters, f => f.Equals("kbdralt", StringComparison.OrdinalIgnoreCase));
                int cl = Array.FindIndex(filters, f => f.Equals("kbdclass", StringComparison.OrdinalIgnoreCase));
                registered = us >= 0;
                // UpperFilters is ordered bottom-up: we must come BEFORE kbdclass, or the
                // connect IOCTL never reaches us and the driver loads but does nothing.
                orderOk = us >= 0 && (cl < 0 || us < cl);
            }
        }

        bool map;
        using (var kl = Registry.LocalMachine.OpenSubKey(KeyboardLayoutKey))
            map = kl?.GetValue("Scancode Map") is byte[];

        return new Status(installed, state, registered, orderOk, upper, map, ReadBlob() is not null);
    }

    // ------------------------------------------------------------ elevation

    /// <summary>
    /// Relaunches this app elevated, handing over a blob to write via a temp file.
    /// Returns false if the user dismissed the UAC prompt.
    /// </summary>
    public static bool Write(string op, byte[]? blob, out string? error)
    {
        error = null;
        try {
            if (IsElevated()) { Apply(op, Target, blob); return true; }
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException(Loc.T("NoPath"));
            var psi = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
            foreach (var arg in new[] { "--profile", op, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Target)),
                                       blob is null ? "-" : Convert.ToBase64String(blob) })
                psi.ArgumentList.Add(arg);
            using var child = Process.Start(psi);
            child?.WaitForExit();
            if (child?.ExitCode != 0) throw new InvalidOperationException(Loc.T("WriteFailed"));
            return true;
        } catch (Exception ex) { error = ex.Message; return false; }
    }
}
