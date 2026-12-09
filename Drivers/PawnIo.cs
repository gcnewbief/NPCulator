using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace NPCulator.Drivers;

/// <summary>
/// Is-PawnIO-there check + bundled installer runner. Detection mirrors what
/// LibreHardwareMonitor itself does (Uninstall key, both registry views).
/// Installing needs elevation — we shell the setup exe with the "runas" verb
/// so Windows raises the UAC prompt; the operator clicks it through.
/// </summary>
public static class PawnIo
{
    public static bool IsInstalled
    {
        get
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(
                        RegistryHive.LocalMachine, view);
                    using var k = baseKey.OpenSubKey(
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
                    if (k != null) return true;
                }
                catch { }
            // fallback: driver staged in the DriverStore (PawnIO.sys lives under
            // pawnio.inf_* there, NOT System32\drivers) — catches a broken/missing
            // Uninstall entry on a machine where the driver was dropped manually
            try
            {
                var ds = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    @"System32\DriverStore\FileRepository");
                return Directory.Exists(ds)
                    && Directory.GetDirectories(ds, "pawnio.inf_*").Length > 0;
            }
            catch { return false; }
        }
    }

    /// <summary>Bundled installer next to the exe, or null.</summary>
    public static string? BundledInstaller()
    {
        string p = Path.Combine(AppContext.BaseDirectory,
            "pawnio", "PawnIO_setup.exe");
        return File.Exists(p) ? p : null;
    }

    /// <summary>Run the bundled silent installer elevated; returns the exit
    /// code (0 = installed, 3010 = installed-reboot-pending), or null if the
    /// UAC prompt was declined / launch failed.</summary>
    public static async Task<int?> InstallBundledAsync(int timeoutMs = 60_000)
    {
        var exe = BundledInstaller();
        if (exe is null) return null;
        try
        {
            var p = Process.Start(new ProcessStartInfo(exe, "-install -silent")
            {
                UseShellExecute = true,
                Verb = "runas",          // triggers the UAC consent prompt
            });
            if (p is null) return null;
            using var cts = new CancellationTokenSource(timeoutMs);
            await p.WaitForExitAsync(cts.Token);
            return p.ExitCode;
        }
        catch { return null; }
    }
}
