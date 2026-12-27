"""Compare repeated Aurafall parser measurements. See docs/skydive-comparison.md."""
import argparse
import re
from pathlib import Path
from statistics import median

ROUTE = re.compile(r"ROUTES (\w+) hits=(\d+)/(\d+) median_us=([\d.]+) p95_us=([\d.]+)")
CONTROL = re.compile(r"CONTROL_BYTES body=(\d+) reminder=(\d+)")
EXPECTED = {"common": 6, "chains": 3, "new": 5, "complex": 2}


def read(path):
    text = path.read_text()
    runs = {name: [] for name in EXPECTED}
    for name, hits, count, mid, tail in ROUTE.findall(text):
        if name not in runs or int(count) != EXPECTED[name]:
            raise ValueError(f"{path} has different workloads")
        if int(hits) != (0 if name == "complex" else int(count)):
            raise ValueError(f"{path} has unexpected local routes for {name}")
        runs[name].append((float(mid), float(tail)))
    counts = {len(rows) for rows in runs.values()}
    if len(counts) != 1 or min(counts) < 3:
        raise ValueError(f"{path} needs at least three complete timing runs")
    sizes = {(int(body), int(reminder)) for body, reminder in CONTROL.findall(text)}
    if len(sizes) != 1:
        raise ValueError(f"{path} needs consistent CONTROL_BYTES output")
    return {k: tuple(map(median, zip(*v))) for k, v in runs.items()}, sizes.pop()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--tolerance", type=float, default=0.15, help="Allowed timing increase as a fraction")
    args = parser.parse_args()
    if not 0 <= args.tolerance:
        parser.error("Expected a nonnegative tolerance")
    try:
        old, sizes = read(args.baseline)
        new, current = read(args.candidate)
    except ValueError as error:
        parser.error(str(error))
    failed = current[1] > sizes[1] or current[1] * 50 >= current[0]
    print(f"Control reminder {sizes[1]} → {current[1]} bytes")
    for name in EXPECTED:
        for label, a, b in zip(("median", "p95"), old[name], new[name]):
            slower = b > a * (1 + args.tolerance)
            print(f"{name} {label} {a:.3f} → {b:.3f} µs" + ("  REGRESSION" if slower else ""))
            failed |= slower
    return int(failed)


if __name__ == "__main__":
    raise SystemExit(main())
