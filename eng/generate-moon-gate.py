"""Generate original, simple source geometry for the normal-hero authority test."""
from pathlib import Path
import json

root = Path(__file__).resolve().parent.parent
sample = root / "samples/MoonGate"
models = sample / "Models"
models.mkdir(exist_ok=True)
cube = (root / "samples/CrystalArena/Models/block.obj").read_text()
for name, color in {"stone": (.24, .28, .35), "blue": (.12, .65, .95),
                    "gold": (.95, .65, .16), "gate": (.7, .18, .1)}.items():
    (models / (name + ".obj")).write_text(cube.replace("block.mtl", name + ".mtl"), encoding="utf-8")
    (models / (name + ".mtl")).write_text("newmtl stone\nKd " + " ".join(map(str, color)) + "\n", encoding="utf-8")
props = []
def box(model, at, scale, solid=True):
    props.append({"model": model, "at": at, "scale": scale, "solid": solid})
box("stone", [800, 0, 0], [16, 10, .2])
for y in (-500, 500):
    box("stone", [800, y, 100], [16, .2, 2])
for y in (-400, 400):
    box("stone", [800, y, 120], [.2, 2, 2.4])
for x in (0, 1600):
    for y in (-350, 350):
        box("blue", [x, y, 150], [.5, .5, 3])
    box("blue", [x, 0, 320], [.5, 7.5, .4])
for i in range(3):
    box("stone", [300 + i * 100, 200, 20 + i * 20], [1, 2, .2])
box("stone", [600, 200, 50], [1, 2, .4])
for model, point in (("blue", [400, -250, 17]), ("gold", [1200, 250, 17]), ("blue", [1500, 0, 17])):
    box(model, point, [1.5, 1.5, .12], False)
maps = sample / "Maps"
maps.mkdir(exist_ok=True)
(maps / "moon-gate.json").write_text(json.dumps({"version": 1, "title": "Moon Gate",
    "level": "Overworld", "entry": [0, 0, 80], "player": {"mode": "native"},
    "props": props, "enemies": [], "navigation": {"nodes": [], "edges": []}}, indent=2), encoding="utf-8")
print(f"Moon Gate: {len(props)} original geometry placements, native player mode")
