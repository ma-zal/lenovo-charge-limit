using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace mazal.LenovoChargingLimit;

internal sealed class DeviceException(string message) : Exception(message);

/// <summary>Conservation Mode via the Lenovo EnergyDrv driver (Lenovo ACPI VPC).</summary>
internal sealed class LenovoEnergyDrv : IConservationDevice
{
    private const string DevicePath = @"\\.\EnergyDrv";
    private const uint Access = 3;
    private const uint Share = 3;
    private const uint OpenExisting = 3;
    private const uint IoctlCode = 0x831020F8;

    private const uint CmdReadState = 0xFF;
    private const uint CmdRapidChargeOff = 0x8;
    private const uint CmdConservationOn = 0x3;
    private const uint CmdConservationOff = 0x5;

    private const int ConservationBit = 29; // bit 26 = Rapid Charge (not used)

    private const string VantageKey = @"Software\Lenovo\VantageService\AddinData\IdeaNotebookAddin";

    public bool ReadConservationMode()
    {
        using var handle = Open();
        uint state = BinaryPrimitives.ReverseEndianness(Send(handle, CmdReadState));
        return (state & (1u << ConservationBit)) != 0;
    }

    public void SetConservationMode(bool enabled)
    {
        using (var handle = Open())
        {
            if (enabled)
            {
                Send(handle, CmdRapidChargeOff);
                Send(handle, CmdConservationOn);
            }
            else
            {
                Send(handle, CmdConservationOff);
            }
        }
        TryUpdateVantage(enabled);
    }

    private static void TryUpdateVantage(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(VantageKey, writable: true);
            key?.SetValue("BatteryChargeMode", enabled ? "Storage" : "Normal");
        }
        catch
        {
            // Registry is only a hint for Vantage; the device result stands.
        }
    }

    private static SafeFileHandle Open()
    {
        var handle = CreateFileW(DevicePath, Access, Share, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new DeviceException($"EnergyDrv unavailable: {new Win32Exception(error).Message}");
        }
        return handle;
    }

    private static uint Send(SafeFileHandle handle, uint command)
    {
        if (!DeviceIoControl(handle, IoctlCode, ref command, sizeof(uint), out uint output, sizeof(uint), out _, IntPtr.Zero))
        {
            int error = Marshal.GetLastPInvokeError();
            throw new DeviceException($"EnergyDrv command 0x{command:X} failed: {new Win32Exception(error).Message}");
        }
        return output;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice, uint dwIoControlCode, ref uint lpInBuffer, uint nInBufferSize,
        out uint lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);
}

internal sealed class SystemBattery : IBatterySensor
{
    public int? ReadPercent() => ReadStatus()?.BatteryPercent;

    /// <summary>Windows power status for display, null when the query failed. Does not use the Lenovo driver.</summary>
    public static PowerStatus? ReadStatus() => GetSystemPowerStatus(out var status)
        ? new PowerStatus(status.ACLineStatus, status.BatteryFlag, status.BatteryLifePercent)
        : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
