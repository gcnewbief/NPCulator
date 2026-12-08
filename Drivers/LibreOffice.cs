using System.IO;
using Microsoft.Win32;

namespace NPCulator.Drivers;

/// <summary>Locate LibreOffice and produce launch args with an isolated NPC
/// profile — keeps first-run prompts and crash-recovery state out of the real
/// user profile, and --norestore suppresses the recovery dialog after kills.</summary>
public static class LibreOffice
{
    public static string? FindSoffice()
    {
        string? fromReg = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\LibreOffice\UNO\InstallPath");
            fromReg = key?.GetValue("") as string ?? key?.GetValue("Path") as string;
        }
        catch { }

        var candidates = new[]
        {
            fromReg,
            @"C:\Program Files\LibreOffice\program\soffice.exe",
            @"C:\Program Files (x86)\LibreOffice\program\soffice.exe",
        };
        foreach (var c in candidates)
            if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
        return null;
    }

    /// <summary>Args for an isolated-profile Writer session on a new doc.</summary>
    public static string WriterArgs()
    {
        string profile = Path.Combine(App.DataDir, "lo-profile")
            .Replace('\\', '/');
        return $"--writer --norestore -env:UserInstallation=file:///{profile}";
    }

    public static string WriterArgsFor(string file)
    {
        string profile = Path.Combine(App.DataDir, "lo-profile")
            .Replace('\\', '/');
        string uri = new Uri(file).AbsoluteUri;
        return $"--writer --norestore -env:UserInstallation=file:///{profile} \"{uri}\"";
    }
}
