using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NPCulator;

/// <summary>
/// One-shot GitHub latest-release check per app-conventions/update-check.md:
/// fires once shortly after launch, silent on any failure, "⬇ new version"
/// (orange, clickable) / "✓ up to date" (teal) / blank (failed).
/// </summary>
public static class UpdateCheck
{
    private const string Repo = "gcnewbief/NPCulator";

    public static async Task CheckOnceAsync(string runningVersion,
        Action<string?, string?> onResult)   // (newVersion|null, releaseUrl|null)
    {
        await Task.Delay(1500);              // never on the startup path
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"NPCulator/{runningVersion}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            var json = await http.GetStringAsync(
                $"https://api.github.com/repos/{Repo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            string tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            string? url = doc.RootElement.TryGetProperty("html_url", out var u)
                ? u.GetString() : $"https://github.com/{Repo}/releases";
            string ver = tag.TrimStart('v', 'V');
            if (ver.Length > 0 && VerTuple(ver) > VerTuple(runningVersion))
                onResult(ver, url);
            else
                onResult(null, null);          // up to date
        }
        catch { /* silent by design */ }
    }

    private static Version VerTuple(string s)
    {
        var m = Regex.Matches(s, @"\d+");
        var p = m.Select(x => int.Parse(x.Value)).Take(3).ToArray();
        return new Version(
            p.ElementAtOrDefault(0), p.ElementAtOrDefault(1), p.ElementAtOrDefault(2));
    }
}
