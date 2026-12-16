import csv
import hashlib
import json
import math
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REPORT = ROOT / "docs/test-results/optimization25"


def read_preview(label):
    folder = REPORT / "preview" / label
    text = (folder / "performance.txt").read_text(encoding="utf-8-sig")
    if not text.startswith("PASS "):
        raise ValueError(f"Preview run failed: {label}")
    rows = {}
    for name, values in re.findall(r"((?:native|jiggle)-(?:idle|camera|bones)): (.*)", text):
        rows[name] = {k: float(v) for k, v in re.findall(r"(\w+)=([\d.]+)", values)}
        frames = list(csv.DictReader((folder / f"{name}-frames.csv").open()))
        if len(frames) != 180 or not all(math.isfinite(float(f["total_ms"])) for f in frames):
            raise ValueError("Incomplete preview timing samples")
    if len(rows) != 6:
        raise ValueError("Expected six native preview fixtures")
    return rows


def main():
    before, after = read_preview("reference24"), read_preview("candidate25")
    results = {"preview": [], "shell": [], "game_acceptance": "pending"}
    lines = ["PASS preview.24 vs preview.25; isolated actual Unity preview and both game Mono shell fixtures.",
             "Timings are fixture costs, not game FPS. Material Area mode intentionally changes constraint weighting."]
    for name in before:
        a = (REPORT / "preview/reference24" / f"{name}-surface.bin").read_bytes()
        b = (REPORT / "preview/candidate25" / f"{name}-surface.bin").read_bytes()
        if a != b:
            raise ValueError(f"Final Jiggle/native surface attributes changed: {name}")
        row = {"case": name, "before": before[name], "after": after[name], "byte_identical": True, "sha256": hashlib.sha256(b).hexdigest()}
        results["preview"].append(row)
        if any(after[name][k] != 0 for k in ("input_bakes", "display_bakes", "skin_preparations", "input_bvh_refits", "pick_bvh_refits", "wire_uploads", "body_solves", "follow_solves", "published_normals")):
            raise ValueError(f"Unneeded idle-preview work: {name}")
        lines.append(f"{name}: mean {before[name]['avg_ms']:.3f} -> {after[name]['avg_ms']:.3f} ms; p95 {before[name]['p95_ms']:.3f} -> {after[name]['p95_ms']:.3f}; p99 {before[name]['p99_ms']:.3f} -> {after[name]['p99_ms']:.3f}; complete surface bytes identical.")
    for host in ("KKS", "KK"):
        folders = [REPORT / f"player-{label}-{host}" for label in ("reference24", "candidate25")]
        rows = []
        for folder in folders:
            if not (folder / "player.txt").read_text(encoding="utf-8-sig").startswith("PASS "):
                raise ValueError("Player benchmark incomplete")
            rows.append({r["case"]: r for r in csv.DictReader((folder / "benchmark.csv").open())})
        for name in rows[0]:
            if name.endswith("original"):
                if (folders[0] / f"{name}-positions.bin").read_bytes() != (folders[1] / f"{name}-positions.bin").read_bytes():
                    raise ValueError(f"Output-equivalent optimization changed mesh: {host}/{name}")
            a, b = rows[0][name], rows[1][name]
            row = {"host": host, "case": name, "before": a, "after": b, "original_mode_identical": name.endswith("original")}
            results["shell"].append(row)
            lines.append(f"{host}/{name}: mean {float(a['mean_ms']):.3f} -> {float(b['mean_ms']):.3f} ms; p95 {float(a['p95_ms']):.3f} -> {float(b['p95_ms']):.3f}; query {float(a['query_ms']):.3f} -> {float(b['query_ms']):.3f} ms; attachment {float(a['attachment_mean']):.6g} -> {float(b['attachment_mean']):.6g}.")
        sparse = rows[1]["sparse-original"]
        if sparse["query_vertices"] != sparse["positive_follow"]:
            raise ValueError("Sparse query did not skip zero-follow vertices")
        free = rows[1]["free-original"]
        if float(free["triangle_projections"]) != 0 or float(free["hinge_projections"]) != 0:
            raise ValueError("Zero stiffness projected unused material constraints")
    (REPORT / "comparison.json").write_text(json.dumps(results, indent=2), encoding="utf-8")
    (REPORT / "comparison.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
