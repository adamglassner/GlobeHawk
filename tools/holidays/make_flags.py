"""Renders the flags for GlobeHawk's World holidays section from the flag-icons SVGs (MIT, lipis/flag-icons).

    git clone --depth 1 https://github.com/lipis/flag-icons <folder>
    python tools/holidays/make_flags.py <folder>/flags/4x3      (needs rsvg-convert)

Writes src/GlobeHawk.Desktop/Assets/Holidays/Flags/<code>.png (96 x 72) for every place in holidays.json.gz that has
a flag in the set. Somaliland and Northern Cyprus come from tools/holidays/extra-flags; the few territories without a flag show their code.
"""
import gzip
import json
import os
import subprocess
import sys

root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
src = sys.argv[1]
data = json.load(gzip.open(os.path.join(root, "src/GlobeHawk.Desktop/Assets/Holidays/holidays.json.gz")))
out = os.path.join(root, "src/GlobeHawk.Desktop/Assets/Holidays/Flags")
os.makedirs(out, exist_ok=True)
made, missing = 0, []
for c in data["countries"]:
    code = c["code"].lower()
    svg = os.path.join(src, code + ".svg")
    if not os.path.exists(svg):
        missing.append(c["key"])
        continue
    subprocess.run(["rsvg-convert", "-w", "96", "-h", "72", "-o", os.path.join(out, code + ".png"), svg], check=True)
    made += 1
extra = os.path.join(os.path.dirname(os.path.abspath(__file__)), "extra-flags")
for name in sorted(os.listdir(extra)):
    code = name[:-4]
    subprocess.run(["rsvg-convert", "-w", "96", "-h", "72", "-o", os.path.join(out, code + ".png"), os.path.join(extra, name)], check=True)
    missing = [k for k in missing if k.lower() != code]
    made += 1
print(made, "flags;", "no flag for", ", ".join(missing))
