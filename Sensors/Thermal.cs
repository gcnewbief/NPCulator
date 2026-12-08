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
                IsMotherboardEnabled = true,   // CPU temp often hangs off the board
            };
            _c.Open();
            // give the driver a beat, then do a first update pass — sensors
            // that read once at Open() can otherwise report null/zero
            foreach (var hw in _c.Hardware) hw.Update();
            Available = true;
        }
        catch { _c = null; Available = false; }
    }

    /// <summary>One-line inventory of what the driver sees — log once at run
    /// start so a silent "null temps forever" is diagnosable from the log.</summary>
    public string Describe()
    {
        if (_c is null) return "thermal: closed";
        try
        {
            var parts = new List<string>();
            foreach (var hw in _c.Hardware)
            {
                hw.Update();
                var temps = hw.Sensors
                    .Where(s => s.SensorType == SensorType.Temperature)
                    .Select(s => $"{s.Name}={(s.Value.HasValue ? $"{s.Value:0.#}C" : "null")}")
                    .ToList();
                parts.Add($"{hw.HardwareType}:{hw.Name}[{(temps.Count > 0 ? string.Join(",", temps) : "-")}]");
            }
            return $"thermal hw: {(parts.Count > 0 ? string.Join(" ", parts) : "none")}";
        }
        catch (Exception e) { return $"thermal describe failed: {e.Message}"; }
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
