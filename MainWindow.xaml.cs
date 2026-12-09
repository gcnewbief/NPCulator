using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NPCulator.Config;
using NPCulator.Drivers;
using NPCulator.Engine;
using NPCulator.Logging;
using NPCulator.Net;
using NPCulator.Sensors;
using Brush = System.Windows.Media.Brush;
using static NPCulator.Drivers.Native;

namespace NPCulator;

public partial class MainWindow : Window
{
    private static readonly string Version =
        Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion?.Split('+')[0] ?? "0.0.0";

    private readonly RunConfig _cfg;
    private readonly DispatcherTimer _tick;
    private readonly DateTime _opened = DateTime.Now;

    // run state
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private NpcContext? _ctx;
    private RunLogger? _log;
    private FakeNet? _fakeNet;
    private ConnectivityWatchdog? _wd;
    private EventTail? _tail;
    private HumanInputDetector? _det;
    private Thermal? _thermal;
    private Overlay.StatusOverlay? _overlay;
    private DateTime _runStart;
    private Sensors.Metrics _lastMetrics;
    private volatile bool _paused;
    private volatile bool _stopping;
    private readonly string? _onlyActivity;
    private string? _pin;            // GUI "run one" pin — null = normal mix

    public MainWindow()
    {
        InitializeComponent();
        _cfg = RunConfig.Load();

        VerLbl.Text = $"v{Version}";
        Title = $"NPCulator v{Version} — laptop soak tester";
        foreach (var p in Persona.All.Keys) PersonaBox.Items.Add(p);
        PersonaBox.SelectedItem = _cfg.Persona;
        if (PersonaBox.SelectedIndex < 0) PersonaBox.SelectedIndex = 0;
        if (_cfg.Seed.HasValue) SeedBox.Text = _cfg.Seed.ToString();
        OverlayChk.IsChecked = _cfg.ShowOverlay;
        PauseChk.IsChecked = _cfg.PauseOnHumanInput;
        SleepChk.IsChecked = _cfg.PreventSleep;
        CraftChk.IsChecked = _cfg.AllowCraftInstall;

        StartBtn.Click += async (_, _) => await StartRun();
        StopBtn.Click += async (_, _) => await StopRun("stopped by operator");
        Closing += async (_, e) =>
        {
            if (_runTask is { IsCompleted: false })
            {
                e.Cancel = true;
                await StopRun("window closed");
                Close();
            }
        };

        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => Tick();
        _tick.Start();

        // CLI: --autorun [--seed N] [--minutes N] [--loops N] [--sequence]
        //      [--persona name] [--only id] — auto-starts a run once the
        //      window is up, for remote/bench use.
        var args = Environment.GetCommandLineArgs();
        _onlyActivity = ArgValue(args, "--only");
        _pin = _onlyActivity;
        BuildActivityRow();
        if (args.Contains("--autorun"))
        {
            if (ArgValue(args, "--seed") is { } sv) SeedBox.Text = sv;
            if (ArgValue(args, "--persona") is { } pv &&
                PersonaBox.Items.Contains(pv)) PersonaBox.SelectedItem = pv;
            if (ArgValue(args, "--minutes") is { } mv &&
                int.TryParse(mv, out int mm)) _cfg.MaxRunMinutes = mm;
            if (ArgValue(args, "--loops") is { } lv &&
                int.TryParse(lv, out int ll)) _cfg.MaxLoops = ll;
            if (args.Contains("--sequence")) _cfg.SequenceMode = true;
            Loaded += async (_, _) => await StartRun();
        }

        _ = UpdateCheck.CheckOnceAsync(Version, (ver, url) =>
            Dispatcher.Invoke(() =>
            {
                if (ver is null)
                {
                    UpdateLbl.Text = "✓ up to date";
                    UpdateLbl.Foreground = (Brush)FindResource("Teal");
                }
                else
                {
                    UpdateLbl.Text = $"⬇ new version: v{ver}";
                    UpdateLbl.Foreground = (Brush)FindResource("Orange");
                    UpdateLbl.Cursor = System.Windows.Input.Cursors.Hand;
                    UpdateLbl.MouseLeftButtonDown += (_, _) =>
                        Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true });
                }
            }));
    }

    private static string? ArgValue(string[] args, string flag)
    {
        int i = Array.IndexOf(args, flag);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // ---------------- run lifecycle ----------------

    private async Task StartRun()
    {
        PersistUiToConfig();

        int seed = int.TryParse(SeedBox.Text, out var s) ? s : Environment.TickCount;
        _runCts = _cfg.MaxRunMinutes.HasValue
            ? new CancellationTokenSource(TimeSpan.FromMinutes(_cfg.MaxRunMinutes.Value))
            : new CancellationTokenSource();

        _log = new RunLogger(seed, _cfg.ScreenshotIntervalMin);
        _log.UiLine += (lvl, text) => Dispatcher.Invoke(() => AddLog(lvl, text));
        RunDirLbl.Text = _log.RunDir;

        _fakeNet = new FakeNet(_cfg.FakeNetPort, seed);
        try { _fakeNet.Start(); }
        catch (Exception e) { _log.Info($"fake-net failed to start: {e.Message}", "orange"); }

        _wd = new ConnectivityWatchdog(_cfg.NicProbeSeconds, _cfg.WanProbeUrl);
        _wd.Transition += (from, to) =>
        {
            _log!.NicTransition(from.ToString(), to.ToString());
            Dispatcher.Invoke(() => SetNic(to));
            if (to != NicState.Online)
                _log.Info($"network {from} → {to}", "orange");
            else if (from != NicState.Unknown)
                _log.Info("network back online", "teal");
        };
        _wd.Start();

        _tail = new EventTail();
        _tail.Finding += (prov, msg) => _log.Finding(prov, msg);

        var gate = new ManualResetEventSlim(true);
        _det = new HumanInputDetector();
        _det.HumanInput += () =>
        {
            if (!_cfg.PauseOnHumanInput) return;
            if (gate.IsSet)
            {
                gate.Reset();
                _paused = true;
                _log.Info("real human input detected — pausing", "orange");
                _ = Task.Run(async () =>
                {
                    await Task.Delay(_cfg.HumanPauseSeconds * 1000);
                    gate.Set();
                    _paused = false;
                    _log.Info("resuming after human pause", "dim");
                });
            }
        };
        _det.PanicStop += () =>
        {
            if (_cfg.EscPanicStop)
                Dispatcher.Invoke(async () => await StopRun("triple-Esc panic stop"));
        };
        _det.Start();

        _thermal = new Thermal();
        _thermal.Open();
        // Warn whenever the driver is absent — _thermal.Available only means the
        // LHM library opened, which succeeds with no driver and null sensors, so
        // keying the prompt off it made the warning unreachable.
        if (!PawnIo.IsInstalled)
        {
            var installer = PawnIo.BundledInstaller();
            var r = System.Windows.MessageBox.Show(this,
                "The PawnIO driver isn't installed — without it the NPC can't\n" +
                "read CPU/GPU temperatures (a key thing to watch during a soak).\n\n" +
                (installer is not null
                    ? "Install it now? ~3 MB signed driver, UAC prompt follows."
                    : "The bundled installer (pawnio\\PawnIO_setup.exe) isn't beside\n" +
                      "this exe — re-copy the full package, or install PawnIO yourself."),
                "NPCulator — sensors",
                installer is not null ? MessageBoxButton.YesNo : MessageBoxButton.OK,
                MessageBoxImage.Warning);
            if (r == MessageBoxResult.Yes && installer is not null)
            {
                var rc = await PawnIo.InstallBundledAsync();
                _log.Info(rc is 0 or 3010
                    ? $"pawnio installed (exit {rc})"
                    : $"pawnio install declined/failed (exit {rc?.ToString() ?? "n/a"})",
                    rc is 0 or 3010 ? "teal" : "orange");
                _thermal.Open();       // retry with the driver in place
            }
        }
        else if (_thermal.CpuTempC() is null)
        {
            _log.Info("thermal: PawnIO present but no CPU temp sensor answered — " +
                      "temps will read n/a in the report", "orange");
        }
        _log.Info(_thermal.Available
            ? "thermal: PawnIO/LHM sensor feed up" : "thermal: no PawnIO — temps unavailable", "dim");
        if (_thermal.Available) _log.Info(_thermal.Describe(), "dim");
        var sensors = new Sensors.Monitor(_thermal);
        _ctx = new NpcContext
        {
            Rng = new Random(seed),
            Seed = seed,
            Cfg = _cfg,
            Log = _log,
            Input = new InputDriver((ms, ct) => _ctx!.SleepAsync(ms, ct)),
            Net = _wd,
            Sensors = sensors,
            FakeNet = _fakeNet,
            Gate = gate,
        };
        _ctx.StatusChanged = s => Dispatcher.Invoke(() =>
        {
            StatusLbl.Text = s;
            _overlay?.SetStatus(s);
        });

        if (_cfg.PreventSleep)
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);

        if (_cfg.ShowOverlay)
        {
            _overlay = new Overlay.StatusOverlay();
            _overlay.SetStatus("NPC: starting up");
            _overlay.Show();
        }

        MaybeAskCraftInstall();

        _runStart = DateTime.Now;
        _log.Info($"run dir: {_log.RunDir}", "dim");
        SetNic(NicState.Unknown);
        StartBtn.IsEnabled = false;
        StopBtn.IsEnabled = true;

        var sched = new Scheduler(_ctx, _pin);
        _runTask = Task.Run(async () =>
        {
            try { await sched.RunAsync(_runCts.Token); }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>"run one" buttons — pin the run to a single activity
    /// (restart the run if one's going), or back to the normal mix.</summary>
    private void BuildActivityRow()
    {
        (string id, string label)[] acts =
        {
            ("typing", "typing"), ("browse", "browse"), ("video", "video"),
            ("craft", "craft"), ("game", "pong"), ("holo", "holo"),
            ("files", "files"), ("windows", "windows"), ("compute", "compute"),
            ("disk", "disk"), ("memory", "balloon"), ("download", "download"),
            ("idle", "idle"),
        };
        foreach (var (id, label) in acts)
        {
            var b = new System.Windows.Controls.Button
            {
                Content = label, Tag = id, FontSize = 11,
                Padding = new Thickness(10, 1, 10, 1),
                Margin = new Thickness(0, 4, 6, 4),
            };
            b.Click += async (_, _) => await PinAndRun(id);
            ActRow.Children.Add(b);
        }
        var mix = new System.Windows.Controls.Button
        {
            Content = "« mixed »", FontSize = 11,
            Padding = new Thickness(10, 1, 10, 1),
            Margin = new Thickness(0, 4, 0, 4),
            Foreground = (Brush)FindResource("Teal"),
        };
        mix.Click += async (_, _) => await PinAndRun(null);
        ActRow.Children.Add(mix);
    }

    private async Task PinAndRun(string? id)
    {
        _pin = id;
        if (_stopping) return;                    // a stop is mid-flight
        if (_runTask is { IsCompleted: false })
            await StopRun(id == null ? "switching to mixed" : $"switching to {id}");
        await StartRun();
    }

    private async Task StopRun(string why)
    {
        if (_runCts is null) return;
        _stopping = true;
        StatusLbl.Text = $"stopping — {why}";
        _runCts.Cancel();

        try { await (_runTask ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(15)); }
        catch { }

        // close everything the NPC spawned — graceful first, then kill
        if (_ctx != null)
            foreach (var p in _ctx.Spawned.ToArray())
            {
                try { await Proc.CloseGracefullyAsync(p, 2500); } catch { }
            }

        var last = _ctx?.Sensors.Snapshot() ?? _lastMetrics;
        string mode = (_cfg.SequenceMode ? "sequence" : "weighted-random") +
                      (_cfg.MaxLoops is { } ml ? $" · cap {ml} actions" : "") +
                      (_cfg.MaxRunMinutes is { } mm ? $" · cap {mm}min" : "");
        _log?.WriteSummary(_ctx?.Seed ?? 0, _cfg.Persona, mode,
            _wd?.DropCount ?? 0, _wd?.TotalDowntime ?? TimeSpan.Zero, last);
        _log?.Info($"run ended — {why}. summary in {_log.RunDir}", "teal");

        _det?.Dispose(); _det = null;
        _thermal?.Dispose(); _thermal = null;
        _tail?.Dispose(); _tail = null;
        _wd?.Dispose(); _wd = null;
        _fakeNet?.Dispose(); _fakeNet = null;
        _overlay?.Close(); _overlay = null;
        _log?.Dispose(); _log = null;
        _ctx = null;
        _runCts.Dispose(); _runCts = null;
        _runTask = null;
        _paused = false;

        SetThreadExecutionState(ES_CONTINUOUS);   // release keep-awake
        _stopping = false;
        StartBtn.IsEnabled = true;
        StopBtn.IsEnabled = false;
        StatusLbl.Text = "idle — last run's summary is in the log dir (top right)";
        SetNic(NicState.Unknown);
    }

    /// <summary>"Install with an ask": when craft activities are wanted but
    /// nothing's installed, ask once and open the launcher for a human click.
    /// The NPC never installs silently.</summary>
    private void MaybeAskCraftInstall()
    {
        if (!_cfg.AllowCraftInstall) return;
        var installed = CraftApps.Installed();
        var catalog = CraftApps.Catalog();
        _log!.Info($"craft apps: {installed.Count} installed, {catalog.Count} in catalog", "dim");
        var wanted = new[] { "wordcraft", "gridcraft", "cadcraft" };
        var missing = wanted.Where(w => !installed.ContainsKey(w)).ToList();
        if (missing.Count == 0 || catalog.Count == 0) return;

        var r = System.Windows.MessageBox.Show(this,
            $"These craft apps aren't installed: {string.Join(", ", missing)}\n\n" +
            "Open the ArtCraft Launcher so you can install them?\n" +
            "(The NPC won't install anything itself — you click the buttons.)",
            "NPCulator — craft apps", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r == MessageBoxResult.Yes)
        {
            if (CraftApps.OpenLauncherForInstall())
                _log.Info("opened ArtCraft Launcher for installs", "teal");
            else
                _log.Info("no ArtCraft Launcher found on this machine", "orange");
        }
    }

    // ---------------- UI plumbing ----------------

    private void Tick()
    {
        ClockLbl.Text = DateTime.Now.ToString("HH:mm:ss");
        // a completed run task (timeout, fault) must route through StopRun —
        // otherwise the app idles with a dead scheduler and no summary
        if (_runTask?.IsCompleted == true && !_stopping)
        {
            _stopping = true;
            _ = StopRun("run finished");
        }
        if (_ctx is null) return;

        _lastMetrics = _ctx.Sensors.Snapshot();
        var m = _lastMetrics;
        UptimeLbl.Text = (DateTime.Now - _runStart).ToString(@"hh\:mm\:ss");
        ActionsLbl.Text = _log?.ActionCount.ToString() ?? "0";
        CpuLbl.Text = m.CpuPct < 0 ? "—" : $"{m.CpuPct:0}%";
        RamLbl.Text = $"{m.RamPct}%";
        BattLbl.Text = m.BatteryPct < 0 ? "ac/desk" :
            $"{m.BatteryPct}%{(m.OnAc ? " ⚡" : "")}";
        _overlay?.SetTemp(m.CpuTempC);
        _overlay?.SetStats(
            $"up {(DateTime.Now - _runStart):h\\:mm\\:ss} · act {_log?.ActionCount ?? 0} · " +
            $"cpu {m.CpuPct:0}% ram {m.RamPct}% nic {m.NicKbps:0}kB/s");
        if (_paused) StatusLbl.Text = $"paused — human input detected";
    }

    private void SetNic(NicState s)
    {
        var (txt, brush) = s switch
        {
            NicState.Online => ("online", "Green"),
            NicState.Degraded => ("degraded", "Orange"),
            NicState.Offline => ("OFFLINE", "Red"),
            _ => ("probing…", "Dim"),
        };
        NicLbl.Text = txt;
        NicLbl.Foreground = (Brush)FindResource(brush);
        _overlay?.SetNic(s switch
        {
            NicState.Online => true,
            NicState.Offline => false,
            _ => null,
        });
    }

    private void AddLog(string level, string text)
    {
        // cap the box so hour-long runs don't balloon memory
        if (LogBox.LineCount > 600)
        {
            var lines = LogBox.Text.Split('\n');
            LogBox.Text = string.Join('\n', lines[^400..]);
        }
        LogBox.AppendText($"{DateTime.Now:HH:mm:ss}  {text}\n");
        LogBox.ScrollToEnd();
    }

    private void PersistUiToConfig()
    {
        _cfg.Persona = PersonaBox.SelectedItem as string ?? "office";
        _cfg.Seed = int.TryParse(SeedBox.Text, out var s) ? s : null;
        _cfg.ShowOverlay = OverlayChk.IsChecked == true;
        _cfg.PauseOnHumanInput = PauseChk.IsChecked == true;
        _cfg.PreventSleep = SleepChk.IsChecked == true;
        _cfg.AllowCraftInstall = CraftChk.IsChecked == true;
        _cfg.Save();
    }
}
