"""Combine complete runs under identical task and browser conditions."""

import argparse
from collections import Counter
import json
from pathlib import Path
from statistics import median
from report import render


def combined(folders):
    config = None
    results = {}
    names = []
    for folder in folders:
        spec = json.loads((folder / "config.json").read_text())
        agents = spec.pop("agents")
        if (
            not agents
            or len(set(agents)) != len(agents)
            or set(names).intersection(agents)
        ):
            raise ValueError("Invalid or duplicate agent")
        if config is None:
            config = spec
        elif config != spec:
            raise ValueError("Different fixtures, budgets, or environments")
        data = json.loads((folder / "results.json").read_text())
        if set(data) != set(spec["tasks"]):
            raise ValueError(f"Incomplete task set in {folder}")
        for key, trials in data.items():
            if set(trials) != set(agents) or any(
                type(r.get("success")) is not bool or "error" in r
                for r in trials.values()
            ):
                raise ValueError(f"Incomplete trial in {folder} for {key}")
            results.setdefault(key, {}).update(trials)
        names.extend(agents)
    return dict(config, agents=names), results


def summary(spec, results):
    tasks = spec["tasks"]
    agents = spec["agents"]
    paired = [k for k in tasks if all(results[k][a]["tokens"] for a in agents)]
    scores = {}
    for name in agents:
        rows = [results[k][name] for k in tasks]
        misses = [k for k in tasks if not results[k][name]["success"]]
        times = sorted(r["seconds"] for r in rows)
        scores[name] = dict(
            passed=len(tasks) - len(misses),
            missed=misses,
            failures_by_family=Counter(k.split("-")[0] for k in misses),
            median_seconds=round(median(times), 3),
            p95_seconds=times[(len(times) * 95 + 99) // 100 - 1],
            total_seconds=round(sum(times), 2),
            steps=sum(r["steps"] for r in rows),
            matched_tokens=(
                sum(results[k][name]["tokens"] for k in paired) if paired else None
            ),
            cost=(
                round(sum(r["cost"] for r in rows), 4)
                if all(r.get("cost") for r in rows)
                else None
            ),
            reached_limit=sum(not r["done"] for r in rows),
            versions=sorted({m for r in rows for m in r.get("models", [])}),
        )
    return dict(task_count=len(tasks), matched_token_tasks=len(paired), agents=scores)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("folders", type=Path, nargs="+")
    p.add_argument("--out", type=Path, required=True)
    args = p.parse_args()
    config, results = combined(args.folders)
    args.out.mkdir(parents=True, exist_ok=False)
    for key, data in [
        ("config", config),
        ("results", results),
        ("summary", summary(config, results)),
    ]:
        (args.out / (key + ".json")).write_text(json.dumps(data, indent=2))
    (args.out / "report.html").write_text(render(args.out))


if __name__ == "__main__":
    main()
