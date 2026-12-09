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

    /// <summary>The real app binary, not the launcher stub. soffice.exe just
    /// spawns soffice.bin and the tracked Process never owns the window —
    /// bench symptom: Writer visibly opened but WaitMainWindowAsync timed out
    /// and the activity killed the tree ("never showed a window"). Launch the
    /// .bin directly so window-wait, dialog dismissal and the kill all target
    /// the window-owning PID. Same args as soffice.exe.</summary>
    public static string? FindSofficeBin()
    {
        var exe = FindSoffice();
        if (exe is null) return null;
        var bin = Path.Combine(Path.GetDirectoryName(exe)!, "soffice.bin");
        return File.Exists(bin) ? bin : exe;
    }

    /// <summary>Seed the isolated profile so LO's first-run wizard, Tip of the
    /// Day and the online-update check never hijack a scripted session —
    /// the updater dialog is exactly what blocked the bench machine.</summary>
    private static string ProfileDir()
    {
        string dir = Path.Combine(App.DataDir, "lo-profile", "user");
        const string marker = "ShowTipOfTheDay";
        string xcu = Path.Combine(dir, "registrymodifications.xcu");
        if (File.Exists(xcu) && File.ReadAllText(xcu).Contains(marker))
            return Path.Combine(App.DataDir, "lo-profile");
        Directory.CreateDirectory(dir);
        File.WriteAllText(xcu, """
        <?xml version="1.0" encoding="UTF-8"?>
        <oor:items xmlns:oor="http://openoffice.org/2001/registry"
                   xmlns:xs="http://www.w3.org/2001/XMLSchema">
         <item oor:path="/org.openoffice.Office.Common/Misc"><prop oor:name="FirstRun" oor:op="fuse"><value>false</value></prop></item>
         <item oor:path="/org.openoffice.Office.Common/Misc"><prop oor:name="ShowTipOfTheDay" oor:op="fuse"><value>false</value></prop></item>
         <item oor:path="/org.openoffice.Office.Update/UpdateCheck"><prop oor:name="AutoCheckEnabled" oor:op="fuse"><value>false</value></prop></item>
        </oor:items>
        """);
        return Path.Combine(App.DataDir, "lo-profile");
    }

    /// <summary>Args for an isolated-profile Writer session on a new doc.</summary>
    public static string WriterArgs()
    {
        string profile = ProfileDir().Replace('\\', '/');
        return $"--writer --norestore -env:UserInstallation=file:///{profile}";
    }

    public static string WriterArgsFor(string file)
    {
        string profile = ProfileDir().Replace('\\', '/');
        string uri = new Uri(file).AbsoluteUri;
        return $"--writer --norestore -env:UserInstallation=file:///{profile} \"{uri}\"";
    }
}
