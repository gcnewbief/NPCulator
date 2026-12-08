using LibreHardwareMonitor.Hardware;

namespace NPCulator.Sensors;

/// <summary>
/// CPU/GPU temperatures via LibreHardwareMonitorLib, which talks to the
/// PawnIO driver the machines already ship — signed, sandboxed, and (unlike
/// WinRing0) usable without elevation. Fully optional: if PawnIO or the
/// package surface is missing, Available stays false and temps come back
/// null rather than throwing into the run loop.
/// </summary>
public sealed class Thermal : IDisposable
{
    public bool Available { get; private set; }
    private Computer? _c;

    public void Open()
    {
        try
        {
            _c = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsBatteryEnabled = true,
                IsMemoryEnabled = true,
                // motherboard/storage/fans off — cheap to add later if wanted
            };
            _c.Open();
            Available = true;
        }
        catch { _c = null; Available = false; }
    }

    /// <summary>Hottest CPU package/die sensor in °C, or null.</summary>
    public double? CpuTempC() => Hottest(HardwareType.Cpu);

    /// <summary>Hottest GPU core temp across GPUs, or null.</summary>
    public double? GpuTempC() => new[] { HardwareType.GpuAmd, HardwareType.GpuIntel,
        HardwareType.GpuNvidia }.Select(Hottest).Where(t => t.HasValue)
        .Select(t => t!.Value).DefaultIfEmpty().Max() is { } m && m > 0 ? m : null;

    private double? Hottest(HardwareType type)
    {
        if (_c is null) return null;
        try
        {
            double? best = null;
            foreach (var hw in _c.Hardware.Where(h => h.HardwareType == type))
            {
                hw.Update();
                foreach (var s in hw.Sensors.Where(s =>
                             s.SensorType == SensorType.Temperature && s.Value.HasValue))
                {
                    var v = (double)s.Value!.Value;
                    if (v > 0 && v < 130 && (!best.HasValue || v > best)) best = v;
                }
            }
            return best;
        }
        catch { return null; }
    }

    public void Dispose()
    {
        try { _c?.Close(); } catch { }
    }
}
