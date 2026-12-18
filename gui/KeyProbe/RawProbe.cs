// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace KbdRAlt.Config.KeyProbe;

// Foreground Raw Input only. Registration lives for one guided measurement.
internal sealed class RawProbe : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Registration { public ushort Page, Usage; public uint Flags; public nint Window; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceEntry { public nint Device; public uint Type; }
    [StructLayout(LayoutKind.Sequential)]
    private struct UsagePair { public ushort Usage, Page; }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(Registration[] devices, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList([Out] DeviceEntry[]? devices, ref uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceInfoW(nint device, uint command, [In, Out] byte[]? data, ref uint size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(nint input, uint command, [Out] byte[]? data, ref uint size, uint headerSize);
    [DllImport("hid.dll")]
    private static extern uint HidP_MaxUsageListLength(int reportType, ushort page, byte[] preparsed);
    [DllImport("hid.dll")]
    private static extern int HidP_GetUsagesEx(int reportType, ushort collection, [Out] UsagePair[] usages,
        ref uint count, byte[] preparsed, byte[] report, uint size);

    private const uint Error = uint.MaxValue;
    private const uint DeviceName = 0x20000007, DeviceInfo = 0x2000000b, Preparsed = 0x20000005;
    private static readonly uint HeaderSize = (uint)(8 + IntPtr.Size * 2);
    private static readonly uint RegistrationSize = (uint)Marshal.SizeOf<Registration>();
    private readonly Action<Signal, Edge>? observe;
    private readonly Action<ReadOnlyMemory<byte>, int>? m4Batch;
    private readonly nint m4Handle;
    public ProbeSource? M4Source { get; }
    private readonly Action<string> warn;
    private readonly List<Registration> registered = new();
    private readonly Dictionary<nint, Device> devices = new();
    private sealed class Device
    {
        public required ProbeSource Source;
        public uint Vendor;
        public ushort Page;
        public byte[]? Descriptor;
        public uint MaxUsages;
        public Dictionary<byte, HashSet<uint>> ActiveByReport = new();
    }

    public RawProbe(nint window, Action<Signal, Edge> observe, Action<string> warn)
    {
        this.observe = observe;
        this.warn = warn;
        try
        {
            var collections = new HashSet<(ushort Page, ushort Usage)> { (1, 6), (1, 0x80), (0x0c, 1) };
            foreach (var entry in Enumerate())
            {
                if (entry.Type != 2) continue;
                var info = Info(entry.Device);
                var page = U16(info, 20);
                if (page == 0x0c || (page >= 0xff00 && U32(info, 8) == 0x0b05))
                    collections.Add((page, U16(info, 22)));
            }
            foreach (var (page, usage) in collections)
            {
                if (!Register(window, page, usage))
                {
                    if (page == 1 && usage == 6) throw new Win32Exception(Marshal.GetLastWin32Error());
                    warn(Loc.F("NoHid",page,usage));
                }
            }
        }
        catch { Dispose(); throw; }
    }

    // The release experiment registers only the one vendor collection from the
    // two GU604VY observations. Bind the capture to its exact device handle.
    public RawProbe(nint window, Action<ReadOnlyMemory<byte>, int> receiveM4, Action<string> warn)
    {
        this.warn = warn;
        m4Batch = receiveM4;
        foreach (var entry in Enumerate())
        {
            if (entry.Type != 2) continue;
            var info = Info(entry.Device);
            if (U32(info, 8) != 0x0b05 || U32(info, 12) != 0x19b6 ||
                U16(info, 20) != 0xff31 || U16(info, 22) != 0x76) continue;
            var source = Resolve(entry.Device, entry.Type).Source;
            if (source.Family != @"HID\VID_0B05&PID_19B6&COL03") continue;
            if (M4Source != null) throw new InvalidOperationException(Loc.T("MultipleM4"));
            M4Source = source;
            m4Handle = entry.Device;
        }
        if (M4Source != null && !Register(window, 0xff31, 0x76))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private bool Register(nint window, ushort page, ushort usage)
    {
        var reg = new Registration { Page = page, Usage = usage, Window = window };
        if (!RegisterRawInputDevices([reg], 1, RegistrationSize)) return false;
        registered.Add(reg);
        return true;
    }

    private IEnumerable<DeviceEntry> Enumerate()
    {
        uint count = 0;
        uint size = (uint)Marshal.SizeOf<DeviceEntry>();
        // The device set can change between the two calls.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (GetRawInputDeviceList(null, ref count, size) == Error || count > 4096) break;
            var items = new DeviceEntry[count];
            var read = GetRawInputDeviceList(items, ref count, size);
            if (read != Error) return items.Take((int)read);
        }
        warn(Loc.T("HidList"));
        return [];
    }

    private static ushort U16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
    private static uint U32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
    private static byte[] Info(nint handle)
    {
        var info = new byte[32];
        uint size = (uint)info.Length;
        info[0] = (byte)size;
        return GetRawInputDeviceInfoW(handle, DeviceInfo, info, ref size) == Error ? new byte[32] : info;
    }

    private static byte[]? ReadProperty(nint handle, uint property)
    {
        uint length = 0;
        if (GetRawInputDeviceInfoW(handle, property, null, ref length) == Error || length is 0 or > 65536)
            return null;
        // RIDI_DEVICENAME counts UTF-16 characters rather than bytes.
        var bytes = new byte[property == DeviceName ? length * 2 : length];
        return GetRawInputDeviceInfoW(handle, property, bytes, ref length) == Error ? null : bytes;
    }

    internal static string Family(string path)
    {
        // Keep only the enumerator and hardware model portion. The next segment
        // can contain a serial number or machine-specific PnP instance identifier.
        var match = Regex.Match(path, @"(?:^|[\\?])(?<bus>HID|ACPI|ROOT|USB|HYPERV|VMBUS)#(?<hardware>[A-Z0-9_&.-]{1,120})#",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? $"{match.Groups["bus"].Value}\\{match.Groups["hardware"].Value}".ToUpperInvariant() : "unidentified";
    }

    private Device Resolve(nint handle, uint type)
    {
        if (devices.TryGetValue(handle, out var known)) return known;
        var info = type == 2 ? Info(handle) : new byte[32];
        var name = handle != 0 ? ReadProperty(handle, DeviceName) : null;
        var page = U16(info, 20);
        var result = new Device {
            Source = new ProbeSource(handle == 0 ? "unknown" : $"device-{devices.Count + 1}",
                name is null ? "unidentified" : Family(Encoding.Unicode.GetString(name)),
                type == 2 ? $"{page:X4}:{U16(info, 22):X4}" : null),
            Vendor = U32(info, 8), Page = page
        };
        if (type == 2 && page < 0xff00)
        {
            result.Descriptor = ReadProperty(handle, Preparsed);
            if (result.Descriptor != null) result.MaxUsages = HidP_MaxUsageListLength(0, 0, result.Descriptor);
        }
        devices.Add(handle, result);
        return result;
    }

    public void Read(nint input)
    {
        uint size = 0;
        const uint command = 0x10000003;
        if (GetRawInputData(input, command, null, ref size, HeaderSize) == Error ||
            size < HeaderSize + 8 || size > 65536) { warn(Loc.T("RawRead")); return; }
        var buffer = new byte[size];
        if (GetRawInputData(input, command, buffer, ref size, HeaderSize) != buffer.Length)
        { warn(Loc.T("RawPartial")); return; }
        var type = U32(buffer, 0);
        if (type is not (1 or 2)) return;
        var handle = (nint)BitConverter.ToInt64(buffer, 8); // the published app is win-x64
        if (m4Batch != null && (handle != m4Handle || type != 2)) return;
        var device = Resolve(handle, type);
        int pos = (int)HeaderSize;
        if (type == 1)
        {
            if (KeyboardEdge(buffer.AsSpan(pos)) is { } key)
                observe!(new Signal(device.Source, "keyboard", key.Code), key.Edge);
            return;
        }
        uint length = U32(buffer, pos), count = U32(buffer, pos + 4);
        if (length == 0 || count == 0 || (ulong)length * count > (ulong)(buffer.Length - pos - 8))
        { warn(Loc.T("BadHid")); return; }
        if (m4Batch != null)
        {
            m4Batch(buffer.AsMemory(pos + 8, (int)(length * count)), (int)length);
            return;
        }
        for (int i = 0; i < count; i++)
            DecodeHid(device, buffer.AsSpan(pos + 8 + i * (int)length, (int)length).ToArray());
    }

    internal static (string Code, Edge Edge)? KeyboardEdge(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 8) return null;
        ushort make = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(payload[2..]);
        if (make == 0xff || BinaryPrimitives.ReadUInt16LittleEndian(payload[6..]) == 0xff) return null;
        var prefix = (flags & 4) != 0 ? "E1:" : (flags & 2) != 0 ? "E0:" : "";
        return ($"{prefix}{make:X2}", (flags & 1) == 0 ? Edge.Down : Edge.Up);
    }

    internal static byte? AsusButton(ReadOnlySpan<byte> report) =>
        report.Length >= 2 && report[0] == 0x5a && report[1] is not (0 or 236) ? report[1] : null;

    private void DecodeHid(Device device, byte[] report)
    {
        if (device.Page >= 0xff00)
        {
            if (device.Vendor == 0x0b05 && AsusButton(report) is byte button)
                observe!(new Signal(device.Source, "asus-hid", $"0x{button:X2}"), Edge.Notification);
            return;
        }
        if (device.Descriptor is null || device.MaxUsages is 0 or > 4096)
        { warn(Loc.T("HidButtons")); return; }
        var usages = new UsagePair[device.MaxUsages];
        uint count = device.MaxUsages;
        if (HidP_GetUsagesEx(0, 0, usages, ref count, device.Descriptor, report, (uint)report.Length) != 0x00110000)
        { warn(Loc.T("HidReport")); return; }
        var active = new HashSet<uint>();
        for (int i = 0; i < count; i++)
            if (usages[i].Page is 0x0c or 1)
                active.Add(((uint)usages[i].Page << 16) | usages[i].Usage);
        if (!device.ActiveByReport.TryGetValue(report[0], out var previous)) previous = [];
        foreach (uint id in active.Except(previous)) HidEdge(device.Source, id, Edge.Down);
        foreach (uint id in previous.Except(active)) HidEdge(device.Source, id, Edge.Up);
        device.ActiveByReport[report[0]] = active;
    }

    private void HidEdge(ProbeSource source, uint id, Edge edge) =>
        observe!(new Signal(source, "hid-usage", $"{id >> 16:X4}:{id & 0xffff:X4}"), edge);

    public void Dispose()
    {
        foreach (var item in registered)
            RegisterRawInputDevices([new Registration { Page = item.Page, Usage = item.Usage, Flags = 1 }], 1, RegistrationSize);
        registered.Clear();
    }
}
