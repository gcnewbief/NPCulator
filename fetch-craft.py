"""Fetch the ArtCraft apps NPCulator bundles: latest *stable* releases of
wordcraft (doc editor), gridcraft (spreadsheet) and cadcraft (CAD), Windows
x64 portable zips -> payload\\craft\\<app>\\. The publish step ships that
folder next to NPCulator.exe; the CraftApps driver prefers bundled copies
over launcher-installed ones.

    py fetch-craft.py            # fetch all three
    py fetch-craft.py wordcraft  # just one
"""
import io
import json
import os
import shutil
import subprocess
import sys
import urllib.request
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
PAYLOAD = os.path.join(HERE, "payload", "craft")
APPS = ["wordcraft", "gridcraft", "cadcraft"]

env = {}
env_path = os.path.join(HERE, ".env")
if os.path.exists(env_path):
    for line in open(env_path, encoding="utf-8"):
        line = line.strip()
        if line and not line.startswith("#") and "=" in line:
            k, v = line.split("=", 1)
            env[k.strip()] = v.strip().strip('"').strip("'")
TOKEN = env.get("GITHUB_TOKEN", "")


def latest_portable_url(app):
    req = urllib.request.Request(
        f"https://api.github.com/repos/storytold/{app}/releases/latest",
        headers={"Accept": "application/vnd.github+json",
                 "User-Agent": "NPCulator-fetch"})
    if TOKEN:
        req.add_header("Authorization", f"Bearer {TOKEN}")
    rel = json.loads(urllib.request.urlopen(req, timeout=20).read())
    for a in rel["assets"]:
        if "windows-x64-portable" in a["name"] and a["name"].endswith(".zip"):
            return rel["tag_name"], a["name"], a["browser_download_url"]
    sys.exit(f"{app}: no windows-x64-portable asset in {rel['tag_name']}")


def fetch(app):
    tag, name, url = latest_portable_url(app)
    dest = os.path.join(PAYLOAD, app)
    marker = os.path.join(dest, ".version")
    if os.path.exists(marker) and open(marker).read().strip() == tag:
        print(f"{app}: already at {tag}")
        return

    print(f"{app}: downloading {name} ...")
    req = urllib.request.Request(url, headers={"User-Agent": "NPCulator-fetch"})
    if TOKEN:
        req.add_header("Authorization", f"Bearer {TOKEN}")
    data = urllib.request.urlopen(req, timeout=300).read()
    print(f"{app}: {len(data) / 1048576:.0f} MB, extracting ...")

    shutil.rmtree(dest, ignore_errors=True)
    os.makedirs(dest, exist_ok=True)
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        # flatten any single top-level folder so exe lands at craft\<app>\...
        tops = {n.split("/")[0] for n in z.namelist() if "/" in n}
        strip = next(iter(tops)) + "/" if len(tops) == 1 else ""
        for m in z.infolist():
            target = m.filename[len(strip):] if strip and m.filename.startswith(strip) else m.filename
            if not target or target.endswith("/"):
                continue
            out = os.path.join(dest, target.replace("/", os.sep))
            os.makedirs(os.path.dirname(out), exist_ok=True)
            with z.open(m) as src, open(out, "wb") as dst:
                shutil.copyfileobj(src, dst)
    exes = [f for f in os.listdir(dest) if f.endswith(".exe")]
    gui = f"{app}.exe"
    if gui not in exes and not exes:
        sys.exit(f"{app}: no exe at top level of payload — zip layout changed?")
    open(marker, "w").write(tag + "\n")
    print(f"{app}: {tag} ready ({gui if gui in exes else exes[0]})")


def fetch_pawnio():
    """PawnIO driver installer -> payload\\pawnio\\. Bundled so a bench
    machine without it gets temps on first run (installs elevated, operator
    consents in-app — nothing happens silently)."""
    dest = os.path.join(HERE, "payload", "pawnio")
    req = urllib.request.Request(
        "https://api.github.com/repos/namazso/PawnIO.Setup/releases/latest",
        headers={"Accept": "application/vnd.github+json",
                 "User-Agent": "NPCulator-fetch"})
    if TOKEN:
        req.add_header("Authorization", f"Bearer {TOKEN}")
    rel = json.loads(urllib.request.urlopen(req, timeout=20).read())
    marker = os.path.join(dest, ".version")
    if os.path.exists(marker) and open(marker).read().strip() == rel["tag_name"]:
        print(f"pawnio: already at {rel['tag_name']}")
        return
    asset = next(a for a in rel["assets"] if a["name"] == "PawnIO_setup.exe")
    os.makedirs(dest, exist_ok=True)
    print(f"pawnio: downloading {rel['tag_name']} ...")
    req = urllib.request.Request(asset["browser_download_url"],
                                 headers={"User-Agent": "NPCulator-fetch"})
    if TOKEN:
        req.add_header("Authorization", f"Bearer {TOKEN}")
    with urllib.request.urlopen(req, timeout=60) as r, \
            open(os.path.join(dest, "PawnIO_setup.exe"), "wb") as f:
        shutil.copyfileobj(r, f)
    open(marker, "w").write(rel["tag_name"] + "\n")
    print(f"pawnio: {rel['tag_name']} ready")


def fetch_mpv():
    """Portable mpv player -> payload\\player\\. Bundled so video playback
    doesn't depend on the bench machine's codecs or default player.
    Shinchiro's build ships as .7z — extracted with the inbox bsdtar."""
    dest = os.path.join(HERE, "payload", "player")
    req = urllib.request.Request(
        "https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases/latest",
        headers={"Accept": "application/vnd.github+json",
                 "User-Agent": "NPCulator-fetch"})
    if TOKEN:
        req.add_header("Authorization", f"Bearer {TOKEN}")
    rel = json.loads(urllib.request.urlopen(req, timeout=20).read())
    marker = os.path.join(dest, ".version")
    if os.path.exists(marker) and open(marker).read().strip() == rel["tag_name"]:
        print(f"mpv: already at {rel['tag_name']}")
        return
    asset = next(a for a in rel["assets"]
                 if a["name"].startswith("mpv-x86_64-") and a["name"].endswith(".7z"))
    tmp = os.path.join(dest, "mpv.7z")
    os.makedirs(dest, exist_ok=True)
    print(f"mpv: downloading {asset['name']} ...")
    req = urllib.request.Request(asset["browser_download_url"],
                                 headers={"User-Agent": "NPCulator-fetch"})
    if TOKEN:
        req.add_header("Authorization", f"Bearer {TOKEN}")
    with urllib.request.urlopen(req, timeout=300) as r, open(tmp, "wb") as f:
        shutil.copyfileobj(r, f)
    print("mpv: extracting ...")
    tar = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"),
                       "System32", "tar.exe")
    subprocess.run([tar, "-xf", tmp, "-C", dest], check=True)
    # keep just the player bits
    for junk in ("doc", "installer", "mpv-register.bat", "mpv-unregister.bat",
                 "updater.bat", tmp):
        p = os.path.join(dest, junk)
        if os.path.isdir(p):
            shutil.rmtree(p)
        elif os.path.exists(p):
            os.remove(p)
    open(marker, "w").write(rel["tag_name"] + "\n")
    print(f"mpv: {rel['tag_name']} ready")


def notice():
    os.makedirs(PAYLOAD, exist_ok=True)
    with open(os.path.join(PAYLOAD, "NOTICE.txt"), "w") as f:
        f.write("Bundled applications from the ArtCraft suite\n"
                "https://github.com/storytold — Apache-2.0 / MIT licenses.\n"
                "Versions: see .version file in each app folder.\n"
                "These apps are the NPC's workload targets, not its runtime.\n"
                "\n"
                "..\\pawnio\\PawnIO_setup.exe is the PawnIO driver installer\n"
                "(https://github.com/namazso/PawnIO.Setup) used for hardware\n"
                "temperature sensors — installed only with operator consent.\n"
                "\n"
                "..\\player\\mpv.exe is the mpv media player (GPL-2.0,\n"
                "https://mpv.io, shinchiro's winbuild) — bundled so video\n"
                "playback never depends on bench-machine codecs.\n"
                "..\\assets\\test-video.* is the clip it plays.\n")


if __name__ == "__main__":
    for a in sys.argv[1:] or APPS:
        fetch(a)
    fetch_pawnio()
    fetch_mpv()
    notice()
