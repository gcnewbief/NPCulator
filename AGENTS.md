# NPCulator — agent notes

Laptop soak tester: a scripted "NPC" visibly uses the machine (types, browses,
watches video, juggles files/windows, applies load) to surface the
intermittent faults that only show up under real use. WPF, `net10.0-windows`,
C#. Dark/green house theme — shared conventions in `..\app-conventions\`.

## Build / run / release

```bash
export PATH="/c/Users/Gcnewbief/tools/dotnet:$PATH"   # SDK is per-user
dotnet build
dotnet publish -c Release -o publish                 # ~self-contained single exe
```

Version lives in `<Version>` in `NPCulator.csproj` only. Release flow:
`bump → publish → commit → tag → py push.py → py release.py` (`.env` holds
GITHUB_TOKEN/GITHUB_REPO=gcnewbief/NPCulator, gitignored; repo may not exist
on GitHub yet — `gh repo create gcnewbief/NPCulator --private` first if so).
Git identity via `-c user.name/-c user.email` flags — no global identity.

## Architecture

```
Engine/     Scheduler (seeded weighted pick + repeat-penalty + chaos picks,
            think-time), Persona weight tables, NpcContext (services passed to
            every activity), IActivity
Activities/ Typing (Notepad/WordPad/LibreOffice), Browse (WAN or fake-net),
            Video, FileJuggle, WindowDance, LoadActivities (ComputeBurst,
            DiskChurn, MemoryBalloon, DownloadFlood), Idle, Corpus
Drivers/    Native.cs (all P/Invoke), InputDriver (SendInput w/ typos+cadence),
            HumanInputDetector (LL hooks, injected-vs-real), Proc (spawn/focus/
            close), LibreOffice, CraftApps
Net/        FakeNet (HttpListener loopback fake sites), ConnectivityWatchdog
Sensors/    Monitor (CPU/RAM/disk/batt/NIC), EventTail (Event Log fault poll)
Logging/    RunLogger (events.jsonl + screenshots + summary.txt), Screenshot
Overlay/    StatusOverlay — always-on-top "NPC: doing X" strip
```

## Design decisions (don't regress)

- **Seeded RNG everywhere.** Every random choice flows through `ctx.Rng` —
  same seed + persona = same run. That's what makes a 2 a.m. fault replayable.
- **Real input, not automation APIs.** Activities drive the visible desktop
  via SendInput so watching testers see a person. `ctx.Input` delays all go
  through `ctx.SleepAsync` — it honours both cancel and the human-pause gate.
- **Injected vs human input** is split by the LLMHF_INJECTED/LLKHF_INJECTED
  hook flags (SendInput sets them). Real input → pause; 3× real Esc = panic
  stop. Mouse-move events are ignored — too noisy; clicks/wheel/keys count.
- **Loopback fake-net does NOT exercise the NIC** — it's for browser/HTTP-stack
  realism when WAN is down. For NIC-over-fake-net, run a second machine with
  `FakeNetHost` set and browse its server.
- **LibreOffice gets an isolated profile** (`-env:UserInstallation`) and is
  hard-killed at activity end — the kill + `--norestore` pair is deliberate
  (unclean-shutdown coverage without recovery-dialog stalls).
- **Craft apps are never silently installed.** `AllowCraftInstall` = ask the
  operator once at run start, open the launcher, human clicks Install. The
  launcher is GUI-only — no install CLI exists (checked v0.14.0).
- **No NuGet deps on purpose** — offline-safe build. Thermal is a stub:
  CPU temps need LibreHardwareMonitorLib (admin + driver) — add as an
  optional path later, never a hard requirement.

## Traps already hit

- `UseWindowsForms` + ImplicitUsings makes `Brush`/`Timer`/`Monitor`/
  `Orientation`/`FontFamily` ambiguous (System.Drawing/Forms vs WPF).
  Use `using X = System.Windows.Media.X` aliases — already in place.
- `System.Threading.Timer` ctor is (callback, state, due, period) — 4 args.
- Event-log XPath: use `TimeCreated[timediff(@SystemTime) <= N]`, not
  `SystemTime >= '...'` — fractional-second formats are rejected.
- `EventLogReader` IS inbox for net10.0-windows — no package needed.
- `MSLLHOOKSTRUCT`/`KBDLLHOOKSTRUCT` flag checks: read `flags`, not
  `dwExtraInfo` (extra info is what our *own* injected input could carry,
  but the flag is the reliable discriminator).
