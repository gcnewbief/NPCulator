"""Create a GitHub release for the current <Version> in NPCulator.csproj and
upload publish\\NPCulator.exe. Uses GITHUB_TOKEN / GITHUB_REPO from .env (same
as push.py). Usage:  py release.py [tag]   (default tag: v<Version>)
"""
import json
import os
import re
import sys
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
EXE = os.path.join(HERE, "publish", "NPCulator.exe")

env = {}
for line in open(os.path.join(HERE, ".env"), encoding="utf-8"):
    line = line.strip()
    if line and not line.startswith("#") and "=" in line:
        k, v = line.split("=", 1)
        env[k.strip()] = v.strip().strip('"').strip("'")

repo = env.get("GITHUB_REPO", "")
token = env.get("GITHUB_TOKEN", "")
if not repo or not token:
    sys.exit("GITHUB_REPO or GITHUB_TOKEN missing from .env")
repo = repo.strip().rstrip("/")
if "github.com" in repo:
    repo = repo.split("github.com", 1)[1].lstrip("/:")
if repo.endswith(".git"):
    repo = repo[:-4]

tag = sys.argv[1] if len(sys.argv) > 1 else ""
if not tag:
    csproj = open(os.path.join(HERE, "NPCulator.csproj"), encoding="utf-8").read()
    tag = "v" + re.search(r"<Version>([^<]+)</Version>", csproj).group(1)

if not os.path.exists(EXE):
    sys.exit(f"{EXE} not found - run dotnet publish -c Release -o publish first")

# craft payload present (py fetch-craft.py + publish) → ship a zip of the
# whole publish folder; bare exe otherwise
CRAFT_DIR = os.path.join(HERE, "publish", "craft")
ZIP = os.path.join(HERE, "publish", "NPCulator.zip")
if os.path.isdir(CRAFT_DIR):
    import zipfile
    with zipfile.ZipFile(ZIP, "w", zipfile.ZIP_DEFLATED) as z:
        for root, _, files in os.walk(os.path.join(HERE, "publish")):
            for fn in files:
                fp = os.path.join(root, fn)
                if fp == ZIP:
                    continue
                z.write(fp, os.path.relpath(fp, os.path.join(HERE, "publish")))
    ASSET = ZIP
    ASSET_NAME = "NPCulator.zip"
else:
    ASSET, ASSET_NAME = EXE, "NPCulator.exe"


def api(url, method="GET", data=None, headers=None, raw=None):
    req = urllib.request.Request(url, method=method)
    req.add_header("Authorization", f"Bearer {token}")
    req.add_header("Accept", "application/vnd.github+json")
    for k, v in (headers or {}).items():
        req.add_header(k, v)
    try:
        if raw is not None:
            resp = urllib.request.urlopen(req, raw)
        else:
            body = json.dumps(data).encode() if data is not None else None
            req.add_header("Content-Type", "application/json")
            resp = urllib.request.urlopen(req, body)
        return json.loads(resp.read() or b"{}")
    except urllib.error.HTTPError as e:
        print(e.read().decode()[:500])
        raise


base = f"https://api.github.com/repos/{repo}"

# reuse an existing release for this tag, else create one
try:
    rel = api(f"{base}/releases/tags/{tag}")
    print(f"release {tag} already exists - uploading asset to it")
except urllib.error.HTTPError:
    rel = api(f"{base}/releases", "POST", {
        "tag_name": tag,
        "name": f"NPCulator {tag}",
        "body": ("Virtual user / laptop soak tester. Puts a scripted 'NPC' at\n"
                 "the keyboard to surface the faults that only appear in use.\n\n"
                 "- Visible simulation: real typing, browsing, video, file juggling,\n"
                 "  window chaos, cpu/disk/ram/download load bursts, idle breaks\n"
                 "- Personas (office/browsy/couch/chaos) + seeded runs — replay\n"
                 "  exactly what the machine was doing when a fault showed\n"
                 "- Watches for faults: NIC dropouts, Event Log errors\n"
                 "  (WHEA/disk/crashes/thermal), JSONL log + screenshots + summary\n"
                 "- Pauses when a real human touches the machine; triple-Esc = stop\n\n"
                 "Self-contained exe - no .NET install needed. Leave it running\n"
                 "on the bench; the run folder is the evidence."),
        "draft": False,
        "prerelease": False,
    })
    print(f"created release {rel['html_url']}")

upload_url = rel["upload_url"].split("{")[0]
with open(ASSET, "rb") as f:
    asset = api(f"{upload_url}?name={ASSET_NAME}", "POST",
                headers={"Content-Type": "application/octet-stream"},
                raw=f.read())
print(f"uploaded: {asset['browser_download_url']}")
