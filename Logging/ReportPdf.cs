using System.IO;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace NPCulator.Logging;

/// <summary>Everything the certificate needs — assembled by RunLogger.WriteReport
/// and shared by report.pdf (kept separate so a PDF failure can't break the
/// txt/json cert path).</summary>
public sealed record ReportData(
    string Verdict,
    DateTime Started, DateTime Ended,
    int Seed, string Persona, string Mode,
    int Actions, int Errors, int Findings,
    IReadOnlyList<(string Id, int Count, double Secs, int Errors)> ByActivity,
    double CpuAvgPct, double CpuMaxPct, double RamMaxPct, double NicPeakKbps,
    double? CpuTempMaxC,
    int NicDrops, double NicDowntimeSecs,
    IReadOnlyList<string> FindingList);

/// <summary>Gadget-Centre-style soak certificate: navy header/footer bands with a
/// teal stripe, verdict callout, traffic-light KPI tiles, activity results table,
/// sensor/network summary and the findings list — same visual language as the AI
/// report template's generate_gc_report.py.</summary>
public static class ReportPdf
{
    const string Navy = "#102A43", Teal = "#0F7B6C", Green = "#1B7F4E",
        Orange = "#C45C0C", Red = "#B02020", RowAlt = "#F7FAFC",
        White = "#FFFFFF", Note = "#667A8E", CapFaint = "#D9EBE8";

    public static void Write(string path, ReportData d)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var font = ResolveFont();   // QuestPDF ≥2026.9 ignores system fonts unless registered
        var up = d.Ended - d.Started;
        var stamp = $"{d.Started:HHmm} {d.Started:ddMMyyyy}";
        var ident = $"NPCulator soak — {Environment.MachineName} — {d.Started:yyyy-MM-dd HH:mm:ss} → {d.Ended:HH:mm:ss}";
        var verdictColor = d.Verdict.StartsWith("PASS") ? Green
                         : d.Verdict.StartsWith("FAIL") ? Red : Orange;

        Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(0);
            page.DefaultTextStyle(t => t.FontFamily(font).FontSize(9).FontColor(Navy));

            page.Header().Height(46).Row(row =>
            {
                row.ConstantItem(8).Background(Teal);
                row.RelativeItem().Background(Navy).PaddingHorizontal(10).AlignMiddle().Row(r =>
                {
                    r.RelativeItem().Text("SOAK TEST REPORT").FontColor(White).SemiBold().FontSize(9);
                    r.ConstantItem(140).AlignRight().Text(stamp).FontColor(White).FontSize(8);
                });
            });

            page.Footer().Height(28).Row(row =>
            {
                row.ConstantItem(8).Background(Teal);
                row.RelativeItem().Background(Navy).PaddingHorizontal(10).AlignMiddle().Row(r =>
                {
                    r.RelativeItem().Text(ident).FontColor(White).FontSize(7);
                    r.ConstantItem(90).AlignRight().Text(t =>
                    {
                        t.DefaultTextStyle(x => x.FontColor(White).FontSize(7));
                        t.Span("page ");
                        t.CurrentPageNumber();
                        t.Span(" / ");
                        t.TotalPages();
                    });
                });
            });

            page.Content().PaddingHorizontal(36).PaddingTop(14).PaddingBottom(10).Column(col =>
            {
                col.Spacing(6);

                col.Item().Text("NPCULATOR STABILITY SOAK").FontSize(8).FontColor(Note);
                col.Item().Text($"Soak test certificate — {Environment.MachineName}")
                    .FontSize(16).SemiBold().FontColor(Navy);

                // verdict callout
                col.Item().Background(verdictColor).Padding(10).Column(c =>
                {
                    c.Item().Text(d.Verdict).FontColor(White).SemiBold().FontSize(12);
                    c.Item().PaddingTop(2).Text(
                        $"{d.Actions} actions across {d.ByActivity.Count} activities over " +
                        $"{Fmt(up)} — {d.Findings} findings, {d.Errors} activity errors.")
                        .FontColor(White).FontSize(8.5f);
                });
                col.Item().PaddingTop(4);

                // KPI tiles — 8 across two rows of 4, traffic-light colours
                var tiles = new (string Label, string Value, string Caption, string Color)[]
                {
                    ("verdict", d.Verdict.Split(' ')[0], "overall", verdictColor),
                    ("actions", d.Actions.ToString(), "completed", Navy),
                    ("errors", d.Errors.ToString(), "activity errors", d.Errors == 0 ? Green : Orange),
                    ("findings", d.Findings.ToString(), "faults recorded", d.Findings == 0 ? Green : Red),
                    ("uptime", Fmt(up), "duration", Navy),
                    ("cpu max", $"{d.CpuMaxPct:0}%", "peak load", d.CpuMaxPct >= 90 ? Orange : Green),
                    ("ram max", $"{d.RamMaxPct:0}%", "peak commit", d.RamMaxPct >= 90 ? Orange : Green),
                    ("cpu temp", d.CpuTempMaxC is { } tc ? $"{tc:0}°C" : "n/a", "package max",
                        d.CpuTempMaxC is null ? Navy : d.CpuTempMaxC >= 90 ? Red
                        : d.CpuTempMaxC >= 70 ? Orange : Green),
                };
                for (int r = 0; r < 2; r++)
                {
                    col.Item().Row(row =>
                    {
                        row.Spacing(5);
                        for (int i = r * 4; i < r * 4 + 4; i++)
                        {
                            var t = tiles[i];
                            row.RelativeItem().Background(t.Color).PaddingVertical(6).Column(c =>
                            {
                                c.Item().AlignCenter().Text(t.Label.ToUpperInvariant()).FontColor(White).FontSize(6);
                                c.Item().AlignCenter().Text(t.Value).FontColor(White).SemiBold().FontSize(11);
                                c.Item().AlignCenter().Text(t.Caption).FontColor(CapFaint).FontSize(6);
                            });
                        }
                    });
                }
                col.Item().PaddingTop(4);

                int n = 1;
                col.Item().PaddingTop(6).Text($"{n++}. Scope").FontSize(12).SemiBold().FontColor(Navy);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cd => { cd.RelativeColumn(1); cd.RelativeColumn(3); });
                    bool alt = false;
                    void Kv(string k, string v)
                    {
                        alt = !alt;
                        table.Cell().Element(c => Cell(c, alt)).Text(k).SemiBold();
                        table.Cell().Element(c => Cell(c, alt)).Text(v);
                    }
                    Kv("Machine", Environment.MachineName);
                    Kv("OS", Environment.OSVersion.ToString());
                    Kv("Cores", Environment.ProcessorCount.ToString());
                    Kv("Seed", d.Seed.ToString());
                    Kv("Persona", d.Persona);
                    Kv("Mode", d.Mode);
                    Kv("Started", $"{d.Started:yyyy-MM-dd HH:mm:ss}");
                    Kv("Ended", $"{d.Ended:yyyy-MM-dd HH:mm:ss}");
                    Kv("Uptime", Fmt(up));
                });

                col.Item().PaddingTop(6).Text($"{n++}. Activity results").FontSize(12).SemiBold().FontColor(Navy);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cd =>
                    {
                        cd.RelativeColumn(3); cd.RelativeColumn(1);
                        cd.RelativeColumn(1.5f); cd.RelativeColumn(1.5f);
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(Head).Text("ACTIVITY");
                        h.Cell().Element(Head).Text("RUNS");
                        h.Cell().Element(Head).Text("TOTAL TIME");
                        h.Cell().Element(Head).Text("RESULT");
                        static IContainer Head(IContainer c) =>
                            c.Background(Navy).Padding(4);
                    });
                    bool alt = false;
                    foreach (var a in d.ByActivity)
                    {
                        alt = !alt;
                        table.Cell().Element(c => Cell(c, alt)).Text(a.Id).SemiBold();
                        table.Cell().Element(c => Cell(c, alt)).AlignRight().Text(a.Count.ToString());
                        table.Cell().Element(c => Cell(c, alt)).AlignRight().Text($"{a.Secs:0}s");
                        table.Cell().Element(c => Cell(c, alt)).AlignRight()
                            .Text(a.Errors == 0 ? "ok" : $"{a.Errors} ERR")
                            .FontColor(a.Errors == 0 ? Green : Red).SemiBold();
                    }
                });

                col.Item().PaddingTop(6).Text($"{n++}. Sensors").FontSize(12).SemiBold().FontColor(Navy);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cd => { cd.RelativeColumn(1); cd.RelativeColumn(3); });
                    bool alt = false;
                    void Kv(string k, string v)
                    {
                        alt = !alt;
                        table.Cell().Element(c => Cell(c, alt)).Text(k).SemiBold();
                        table.Cell().Element(c => Cell(c, alt)).Text(v);
                    }
                    Kv("CPU avg / max", $"{d.CpuAvgPct:0}% / {d.CpuMaxPct:0}%");
                    Kv("RAM max", $"{d.RamMaxPct:0}%");
                    Kv("NIC peak", $"{d.NicPeakKbps:0} kB/s");
                    Kv("CPU temp max", d.CpuTempMaxC is { } tc ? $"{tc:0}°C" : "n/a (no PawnIO driver)");
                });
                col.Item().Text(
                    "Sensor extremes are the worst single sample across the run — " +
                    "thermal throttling typically shows as sustained cpu max below expected under load.")
                    .FontSize(7).Italic().FontColor(Note);

                col.Item().PaddingTop(6).Text($"{n++}. Network").FontSize(12).SemiBold().FontColor(Navy);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cd => { cd.RelativeColumn(1); cd.RelativeColumn(3); });
                    bool alt = false;
                    void Kv(string k, string v)
                    {
                        alt = !alt;
                        table.Cell().Element(c => Cell(c, alt)).Text(k).SemiBold();
                        table.Cell().Element(c => Cell(c, alt)).Text(v);
                    }
                    Kv("NIC drops", d.NicDrops.ToString());
                    Kv("Total downtime", TimeSpan.FromSeconds(d.NicDowntimeSecs).ToString(@"hh\:mm\:ss"));
                });

                col.Item().PaddingTop(6).Text($"{n++}. Findings").FontSize(12).SemiBold().FontColor(Navy);
                if (d.FindingList.Count == 0)
                {
                    col.Item().Text("No findings recorded — the machine tolerated the full soak.")
                        .FontColor(Green);
                }
                else
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cd => { cd.ConstantColumn(24); cd.RelativeColumn(); });
                        table.Header(h =>
                        {
                            h.Cell().Element(Head).Text("#");
                            h.Cell().Element(Head).Text("FINDING");
                            static IContainer Head(IContainer c) =>
                                c.Background(Navy).Padding(4);
                        });
                        bool alt = false;
                        for (int i = 0; i < d.FindingList.Count; i++)
                        {
                            alt = !alt;
                            table.Cell().Element(c => Cell(c, alt)).Text((i + 1).ToString());
                            table.Cell().Element(c => Cell(c, alt)).Text(d.FindingList[i]).FontColor(Red);
                        }
                    });
                }

                col.Item().PaddingTop(6).Text($"{n}. Sources").FontSize(12).SemiBold().FontColor(Navy);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cd => { cd.RelativeColumn(1); cd.RelativeColumn(3); });
                    bool alt = false;
                    void Kv(string k, string v)
                    {
                        alt = !alt;
                        table.Cell().Element(c => Cell(c, alt)).Text(k).SemiBold();
                        table.Cell().Element(c => Cell(c, alt)).Text(v);
                    }
                    Kv("Event journal", "events.jsonl — every action/metric/NIC transition, timestamped");
                    Kv("Text cert", "report.txt — same verdict, copy-paste friendly");
                    Kv("Machine cert", "report.json — for tooling");
                    Kv("Screenshots", "screenshots\\ — timed desktop captures");
                });
                col.Item().Text(
                    "Same seed + persona replays this exact run — useful for reproducing a fault found here.")
                    .FontSize(7).Italic().FontColor(Note);
            });
        })).GeneratePdf(path);
    }

    /// <summary>Register Arial (+bold/italic faces) from the Windows Fonts dir,
    /// matching the GC report's look. Falls back to QuestPDF's bundled Lato.</summary>
    static string ResolveFont()
    {
        try
        {
            var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (!File.Exists(Path.Combine(dir, "arial.ttf"))) return "Lato";
            foreach (var f in new[] { "arial.ttf", "arialbd.ttf", "ariali.ttf", "arialbi.ttf" })
            {
                var p = Path.Combine(dir, f);
                if (File.Exists(p))
                    using (var s = File.OpenRead(p))
                        FontManager.RegisterFontFromStream(s);
            }
            return "Arial";
        }
        catch { return "Lato"; }
    }

    static IContainer Cell(IContainer c, bool alt) =>
        c.Background(alt ? RowAlt : White).Padding(4);

    static string Fmt(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m {t.Seconds:00}s";
}
