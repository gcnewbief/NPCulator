# NPCulator

A laptop soak tester: a scripted **NPC visibly uses the machine** — types documents,
browses, watches video, juggles files and windows, works the craft apps, and applies
compute/disk/memory/network load — to surface the intermittent faults that only show
up under real use (thermal shutdowns, NIC drops, stalls, crashes).

WPF · `net10.0-windows` · self-contained single-file exe — **no .NET install needed**
on the bench machine.

## Quick start

```
NPCulator.exe                          # dashboard — press START
NPCulator.exe --autorun --minutes 480  # hands-off 8-hour soak
```

A real human touching the machine pauses the NPC automatically (clicks/keys/wheel —
mouse moves don't count). Triple-Esc is a panic stop.

Every run drops a stamped folder at
`%LOCALAPPDATA%\NPCulator\runs\<stamp>-seed<N>\` containing:

| File | What it is |
|------|-----------|
| `report.pdf` | Print/hand-off stability certificate — verdict, KPI tiles, tables |
| `report.txt` / `report.json` | Same verdict, text + machine-readable |
| `summary.txt` | Quick counts/uptime |
| `events.jsonl` | Full timestamped journal — correlate a fault with "what was it doing at 14:32" |
| `screenshots\` | Timed desktop captures |

Verdicts: **PASS — stable** / **ATTENTION — activity errors** / **FAIL — findings recorded**.

## Flags

```
--autorun            start immediately
--seed N             seeded RNG — same seed + persona replays the same run
--minutes N          stop after N minutes
--loops N            stop after N actions
--sequence           constant in-order loop (default is seeded weighted-random)
--only <id>          pin the run to one activity (also: dashboard buttons)
--persona <name>     office · browsy · couch · chaos
```

Example: `--autorun --sequence --loops 13` = one pass through every activity.

## Activities

`typing` (Notepad/WordPad/LibreOffice Writer) · `browse` (private-mode tabs, cookie
dismissal, WAN or fake-net) · `video` (bundled mpv, muted) · `craft` (wordcraft /
gridcraft / cadcraft — real files, real drawing) · `pong` (self-playing, real
SendInput) · `holo` (3D planet + spectral wave, real GPU frames) · `files` ·
`windows` · `compute` · `disk` · `balloon` (memory, with an animated steam-pump
balloon) · `download` · `idle`.

## Payload (the fat stuff, not in this repo)

`py fetch-craft.py` pulls the payload into `payload\` (gitignored, ~840 MB):

- `craft\` — wordcraft / gridcraft / cadcraft portable builds
- `player\` — portable mpv
- `pawnio\` — PawnIO driver installer (CPU temps; offered at run start, UAC)
- `assets\test-video.mp4` — manual drop-in

The published exe embeds the whole .NET runtime; `craft\`/`player\`/`assets\`/`pawnio\`
sit beside it. `NPCulator.zip` (~465 MB) = exe + payload — unzip anywhere on a bench
machine and run.

## Build / release

```bash
export PATH="/c/Users/Gcnewbief/tools/dotnet:$PATH"
dotnet build
dotnet publish -c Release -o publish        # self-contained single exe
py release.py                               # tag + GitHub release + zip upload
```

Version lives in `<Version>` in `NPCulator.csproj`.
