using System.IO;
using NPCulator.Engine;

namespace NPCulator.Activities;

/// <summary>
/// Real file churn in the scratch dir — create/copy/rename/delete a pile of
/// files while an Explorer window watches. Exercises the disk stack, indexer,
/// and AV scanner all at once.
/// </summary>
public sealed class FileJuggleActivity : IActivity
{
    public string Id => "files";
    public string Title => "juggling files in explorer";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        string dir = ctx.ScratchDir;
        Directory.CreateDirectory(dir);

        // open the folder so it's visible on screen
        var exp = ctx.Track(Drivers.Proc.ShellOpen(dir));
        await ctx.SleepAsync(1200, ct);

        int ops = ctx.Rng.Next(12, 40);
        for (int i = 0; i < ops; i++)
        {
            ct.ThrowIfCancellationRequested();
            try { OneOp(dir, ctx.Rng); }
            catch (Exception e) { ctx.Log.Info($"file op: {e.Message}", "dim"); }
            if (i % 6 == 5) await ctx.SleepAsync(ctx.Rng.Next(400, 1500), ct);
        }
        await ctx.SleepAsync(800, ct);
        if (exp != null) await Drivers.Proc.CloseGracefullyAsync(exp);
        if (exp != null) ctx.Spawned.Remove(exp);
    }

    private static void OneOp(string dir, Random rng)
    {
        string A() => Path.Combine(dir, $"npc-{rng.Next(0, 400):x4}.dat");
        switch (rng.Next(4))
        {
            case 0:   // create random-size file
                var buf = new byte[rng.Next(1024, 4 * 1024 * 1024)];
                rng.NextBytes(buf);
                File.WriteAllBytes(A(), buf);
                break;
            case 1:   // copy an existing file
                var srcs = Directory.GetFiles(dir, "npc-*");
                if (srcs.Length > 0) File.Copy(srcs[rng.Next(srcs.Length)], A(), true);
                break;
            case 2:   // rename
                var mv = Directory.GetFiles(dir, "npc-*");
                if (mv.Length > 0) File.Move(mv[rng.Next(mv.Length)], A(), true);
                break;
            case 3:   // delete
                var del = Directory.GetFiles(dir, "npc-*");
                if (del.Length > 0) File.Delete(del[rng.Next(del.Length)]);
                break;
        }
        // keep the pile bounded
        var all = Directory.GetFiles(dir, "npc-*");
        if (all.Length > 120)
            foreach (var f in all.OrderBy(File.GetCreationTimeUtc).Take(all.Length - 120))
                try { File.Delete(f); } catch { }
    }
}
