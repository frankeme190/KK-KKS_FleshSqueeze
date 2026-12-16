"""Compare isolated preview fixtures; preserve game-FPS and counter limits."""
import csv
import hashlib
import json
import math
import re
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REPORT = ROOT / "docs/test-results/preview-performance"


def read_report(label):
    text = (REPORT / label / "performance.txt").read_text(encoding="utf-8-sig")
    if not text.startswith("PASS ") or re.search(r"^(FAIL|PENDING)\b", text, re.M):
        raise ValueError(f"No completed run: {label}")
    rows = {}
    for line in text.splitlines():
        match = re.match(r"((?:native|jiggle)-(?:idle|camera|bones)): (.*)", line)
        if match:
            values = {k: float(v) for k, v in re.findall(r"(\w+)=([\d.]+)", match[2])}
            timings = list(csv.DictReader((REPORT / label / (match[1] + "-frames.csv")).open()))
            if len(timings) != 180 or any(not math.isfinite(float(x["total_ms"])) for x in timings):
                raise ValueError("Incomplete frame measurements")
            rows[match[1]] = values
    if len(rows) != 6:
        raise ValueError("Expected six preview fixtures")
    return rows


def compare_surface(name):
    a = (REPORT / "preview23" / (name + "-surface.bin")).read_bytes()
    b = (REPORT / "preview24" / (name + "-surface.bin")).read_bytes()
    count = struct.unpack_from("<i", a)[0]
    if count != struct.unpack_from("<i", b)[0] or len(a) != 4 + count * 40 or len(b) != len(a):
        raise ValueError("Surface attributes/count differ")
    errors = {}
    offset = 4
    for field, width in (("position", 3), ("normal", 3), ("tangent", 4)):
        maximum = 0.0
        for i in range(count):
            av = struct.unpack_from("<" + "f" * width, a, offset + i * width * 4)
            bv = struct.unpack_from("<" + "f" * width, b, offset + i * width * 4)
            if not all(math.isfinite(v) for v in av + bv):
                raise ValueError("Nonfinite rendered surface")
            maximum = max(maximum, math.sqrt(sum((x-y)**2 for x, y in zip(av, bv))))
        errors[field] = maximum
        offset += count * width * 4
    if max(errors.values()) > 2e-6:
        raise ValueError(f"Rendered surface changed: {name} {errors}")
    return {"vertices": count, "max_error": errors, "byte_identical": a == b,
            "before_sha256": hashlib.sha256(a).hexdigest(), "after_sha256": hashlib.sha256(b).hexdigest()}


def main():
    before, after = read_report("preview23"), read_report("preview24")
    results = []
    lines = ["PASS preview.23 vs preview.24; six 68015-vertex fixtures, 180 measured frames each.",
             "Isolated native CPU update + camera.Render submission, not game FPS/full GPU frame time.",
             "Legacy skin/BVH/wire-upload counters were unavailable; reported zeros there are not measurements. Bake, geometry-upload and wire-index counters existed."]
    for name in before:
        quality = compare_surface(name)
        improvement = (1 - after[name]["avg_ms"] / before[name]["avg_ms"]) * 100
        results.append({"case": name, "before": before[name], "after": after[name],
                        "average_reduction_percent": improvement, "surface": quality})
        if any(after[name][x] != 0 for x in ("input_bakes", "display_bakes", "skin_preparations", "input_bvh_refits", "pick_bvh_refits", "wire_uploads", "wire_indices", "body_solves", "follow_solves")):
            raise ValueError(f"Unnecessary preview work: {name}")
        lines.append(f"{name}: avg {before[name]['avg_ms']:.3f} -> {after[name]['avg_ms']:.3f} ms ({improvement:.1f}% reduction); "
                     f"p95 {before[name]['p95_ms']:.3f} -> {after[name]['p95_ms']:.3f}; p99 {before[name]['p99_ms']:.3f} -> {after[name]['p99_ms']:.3f}; "
                     f"gen0 {before[name]['gen0']:.0f} -> {after[name]['gen0']:.0f}; surface error {max(quality['max_error'].values()):.9g}; byte_identical={quality['byte_identical']}")
    (REPORT / "comparison.json").write_text(json.dumps({"cases": results, "game_acceptance": "pending", "jiggle_version": "0.11.4.4-fleshsqueeze"}, indent=2), encoding="utf-8")
    (REPORT / "comparison.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
