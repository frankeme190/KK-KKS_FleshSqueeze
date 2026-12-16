import math
import argparse
import re
import struct
from pathlib import Path


root = Path(__file__).resolve().parent.parent
reports = root / "docs/test-results/jiggle-performance"
parser = argparse.ArgumentParser()
parser.add_argument("--before", default="before")
parser.add_argument("--after", default="after")
parser.add_argument("--output", default="comparison.txt")
parser.add_argument("--scenarios", nargs="+", default=["unprocessed", "weight-smoothed"])
args = parser.parse_args()
for name in (args.before, args.after, *args.scenarios):
    assert re.fullmatch(r"[a-zA-Z0-9-]+", name), "Invalid report directory/scenario"
assert re.fullmatch(r"[a-zA-Z0-9-]+\.txt", args.output), "Invalid comparison filename"
lines = []
for scenario in args.scenarios:
    old = (reports / args.before / (scenario + "-surface.bin")).read_bytes()
    new = (reports / args.after / (scenario + "-surface.bin")).read_bytes()
    count, = struct.unpack_from("<i", old)
    assert struct.unpack_from("<i", new)[0] == count
    assert len(old) == len(new) == 4 + count * 40
    offset = 4
    errors = []
    for name, width, tolerance in (("position", 3, 1e-6), ("normal", 3, 3e-6), ("tangent", 4, 3e-6)):
        maximum = 0.0
        for i in range(count):
            a = struct.unpack_from("<" + "f" * width, old, offset + i * width * 4)
            b = struct.unpack_from("<" + "f" * width, new, offset + i * width * 4)
            assert all(math.isfinite(v) for v in a + b), (scenario, name, i, "nonfinite")
            maximum = max(maximum, math.sqrt(sum((x - y) ** 2 for x, y in zip(a, b))))
            if name == "tangent":
                assert a[3] == b[3], (scenario, "tangent handedness", i)
        assert maximum <= tolerance, (scenario, name, maximum)
        errors.append(f"{name}_max_error={maximum:.9g}")
        offset += count * width * 4
    stages = []
    for label in (args.before, args.after):
        report = (reports / label / "performance.txt").read_text(encoding="utf-8-sig")
        assert report.startswith("PASS "), label
        row = next(line for line in report.splitlines() if line.startswith(scenario + ":"))
        stages.append(dict(re.findall(r"(\w+)=([\d.]+)", row)))
    before, after = stages
    for field in ("input", "display", "affected"):
        assert before[field] == after[field], (scenario, field, "workload mismatch")
    improvement = (1 - float(after["avg_ms"]) / float(before["avg_ms"])) * 100
    lines.append(f"{scenario}: before_avg_ms={before['avg_ms']} after_avg_ms={after['avg_ms']} reduction_percent={improvement:.1f} "
                 f"before_p95_ms={before['p95_ms']} after_p95_ms={after['p95_ms']} "
                 f"before_p99_ms={before['p99_ms']} after_p99_ms={after['p99_ms']} " + " ".join(errors))
text = "PASS old/new complete native positions/normals/tangents; tangent handedness preserved\n" + "\n".join(lines) + "\n"
(reports / args.output).write_text(text, encoding="utf-8")
print(text, end="")
