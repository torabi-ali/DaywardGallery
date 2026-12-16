using System.Runtime.InteropServices;

namespace DaywardGallery.Infrastructure.Windows;

internal static class WindowsBackgroundActivity
{
    internal static bool EnergySaverEnabled() =>
        GetSystemPowerStatus(out var status) && status.SystemStatusFlag == 1;

    internal static bool PauseBingDownloads() => EnergySaverEnabled() || ReadNetworkCost().Defer;

    internal static (bool Defer, bool Metered) ReadNetworkCost()
    {
        try
        {
            var manager = (INetworkCostManager)new NetworkListManager();
            // A null destination selects the default Internet connection.
            var result = manager.GetCost(out var cost, IntPtr.Zero);
            return ClassifyNetworkCost(result, cost);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            // Keep the normal schedule on systems without access to the cost API.
            return default;
        }
    }

    internal static (bool Defer, bool Metered) ClassifyNetworkCost(int result, uint cost)
    {
        const int pending = unchecked((int)0x8000000A);
        const int noNetwork = unchecked((int)0x800704C6);
        const uint costLevelMask = 0xffff;
        const uint unrestricted = 1;
        const uint fixedCost = 2;
        const uint variableCost = 4;
        var level = cost & costLevelMask;
        return (result is pending or noNetwork || (result == 0 && level != unrestricted),
            result == 0 && level is fixedCost or variableCost);
    }

    [ComImport, Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")]
    private class NetworkListManager
    {
    }

    [ComImport, Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INetworkCostManager
    {
        [PreserveSig]
        int GetCost(out uint cost, IntPtr destination);
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }
}
