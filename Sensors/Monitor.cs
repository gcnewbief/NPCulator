using System.IO;
using System.Net.NetworkInformation;
using System.Windows.Forms;   // SystemInformation.PowerStatus
using static NPCulator.Drivers.Native;

namespace NPCulator.Sensors;

public readonly record struct Metrics(
    DateTime Ts,
    double CpuPct,
    double RamPct,
    long DiskFreeGb,
    int BatteryPct,          // -1 = no battery
    bool OnAc,
    double NicKbps,          // combined up+down since last snapshot
    int NicUpCount,
    double? CpuTempC);       // null until a thermal source exists

/// <summary>
/// Zero-dependency metric snapshots: CPU from GetSystemTimes deltas, RAM from
/// GlobalMemoryStatusEx, battery via WinForms PowerStatus, NIC throughput from
/// interface counters.
/// TODO(thermal): CPU temps need a driver-level source (LibreHardwareMonitorLib,
/// admin) or WMI MSAcpi which lies on half of laptops — deliberately omitted
/// rather than reporting garbage.
/// </summary>
public sealed class Monitor
{
    private FILETIME _pIdle, _pKer, _pUser;
    private bool _haveTimes;
    private long _pNicBytes;
    private DateTime _pNicTs = DateTime.UtcNow;

    public Metrics Snapshot()
    {
        double cpu = CpuPct();
        var ram = Ram();
        var (kbps, links) = Nic();
        var pw = SystemInformation.PowerStatus;
        return new Metrics(
            DateTime.Now, cpu, ram.load, DiskFree(),
            pw.BatteryLifePercent is >= 0 and <= 1 ? (int)(pw.BatteryLifePercent * 100) : -1,
            pw.PowerLineStatus == PowerLineStatus.Online,
            kbps, links, null);
    }

    private double CpuPct()
    {
        if (!GetSystemTimes(out var idle, out var ker, out var usr)) return -1;
        if (!_haveTimes) { _haveTimes = true; _pIdle = idle; _pKer = ker; _pUser = usr; return -1; }
        ulong di = idle.ToU64() - _pIdle.ToU64();
        ulong dk = ker.ToU64() - _pKer.ToU64();
        ulong du = usr.ToU64() - _pUser.ToU64();
        _pIdle = idle; _pKer = ker; _pUser = usr;
        ulong tot = dk + du;
        return tot == 0 ? 0 : Math.Round(100.0 * (tot - di) / tot, 1);
    }

    private static (double load, ulong availGb) Ram()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? (m.dwMemoryLoad, m.ullAvailPhys >> 30) : (-1, 0UL);
    }

    private static long DiskFree()
    {
        try { return DriveInfo.GetDrives().First(d => d.Name == "C:\\").AvailableFreeSpace >> 30; }
        catch { return -1; }
    }

    private (double kbps, int up) Nic()
    {
        try
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback)
                .ToList();
            long bytes = nics.Sum(n =>
            {
                var s = n.GetIPv4Statistics();
                return s.BytesReceived + s.BytesSent;
            });
            var now = DateTime.UtcNow;
            double dt = (now - _pNicTs).TotalSeconds;
            double kbps = dt > 0 ? (bytes - _pNicBytes) / 1024.0 / dt : 0;
            _pNicBytes = bytes; _pNicTs = now;
            return (Math.Max(0, Math.Round(kbps, 1)), nics.Count);
        }
        catch { return (0, 0); }
    }
}
