"""Rebuilds manifest.json from the DLLs in mods/. Run after changing any mod:  python tools/make_manifest.py"""
import hashlib, json, os
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
order = ["TownshipTextures", "TownshipGlow", "TownshipTuner", "LagFix", "TownshipJump", "TownshipView", "SpriggullForm", "CaveOreVeins", "HolidayHats", "Hearthscreen", "Emberwyrm", "TownshipHunts", "TownshipArmory"]
names = sorted((f for f in os.listdir(os.path.join(root, "mods")) if f.lower().endswith(".dll")),
               key=lambda f: (order.index(f[:-4]) if f[:-4] in order else 99, f.lower()))
files = []
for f in names:
    with open(os.path.join(root, "mods", f), "rb") as fh:
        files.append({"filename": f, "sha256": hashlib.sha256(fh.read()).hexdigest().upper(), "url": "mods/" + f})
with open(os.path.join(root, "manifest.json"), "w", encoding="utf-8") as fh:
    json.dump({"name": "Griffin's ATT Mod Pack", "files": files}, fh, indent=2)
    fh.write("\n")
print(len(files), "mods in manifest.json")
