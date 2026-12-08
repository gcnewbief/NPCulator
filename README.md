# NPCulator

A virtual user for laptop soak testing. Press START and a scripted "NPC"
visibly uses the machine — typing documents, browsing the web, watching
video, juggling files and windows, and occasionally just sitting there —
because some faults only appear once a real person starts using a laptop.

Leave it running on the bench. Everything it does is logged, so when a
fault surfaces you can see exactly what the machine was doing at the time.

## What it does

- **Visible simulation** — real SendInput keystrokes (with typos and
  backspaces), real apps: Notepad/WordPad/LibreOffice, bundled ArtCraft
  apps (wordcraft/gridcraft/cadcraft), Explorer, the default video player
- **Private browsing** — sites open in the default browser's private
  mode (InPrivate/Incognito), keeping customer profiles clean
- **Personas** — `office`, `browsy`, `couch`, `chaos` weight the activity mix;
  a seeded RNG makes any run exactly replayable (`seed` box)
- **Load events** — CPU bursts, RAM balloon, disk churn, sustained downloads
- **Network smarts** — browses real sites while the WAN is up, falls back to a
  built-in fake internet when it drops, and *logs every dropout as a finding*
- **Fault watching** — polls the Event Log for WHEA/disk/crash/thermal entries,
  snapshots CPU/RAM/battery/NIC metrics plus CPU/GPU temps via PawnIO +
  LibreHardwareMonitor on machines that ship the driver, periodic screenshots
- **Polite** — pauses automatically when a real human touches the machine;
  three real Esc presses = panic stop

## Output

Each run writes `%LOCALAPPDATA%\NPCulator\runs\<stamp>-seed<n>\`:

- `events.jsonl` — every action, metric snapshot, NIC transition, finding
- `screenshots\` — timed captures
- `summary.txt` — uptime, per-activity counts, NIC downtime, findings

## Config

`%LOCALAPPDATA%\NPCulator\config.json` — URL lists, probe intervals,
`FakeNetHost` (browse a fake-net served by *another* machine so loopback
isn't hiding a bad NIC), `MaxRunMinutes`, screenshot cadence.

## Building

.NET 10 SDK, self-contained single file:

```
py fetch-craft.py                       # bundle wordcraft/gridcraft/cadcraft
                                        # (optional; skip for a bare exe)
dotnet publish -c Release -o publish    # → publish\NPCulator.exe [+ craft\]
```

With a fetched payload the release ships `NPCulator.zip` — exe plus the
`craft\` folder alongside it. Without one, the exe runs alone and the craft
activity skips itself.
