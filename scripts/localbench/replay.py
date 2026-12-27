"""Audit saved keyboard traces against both Mac key maps, with no provider calls."""

import hashlib
import json
import sys
from pathlib import Path
from runner import chrome, dispatch, hundred, HTML, score, sync_playwright, workspace


def audit(folder):
    settings = json.loads((folder / "config.json").read_text())
    tasks = hundred(settings["seed"])
    if settings["fixture"] != hashlib.sha256((HTML + repr(tasks)).encode()).hexdigest():
        raise ValueError("Unknown task revision")
    results = json.loads((folder / "results.json").read_text())
    rows = []
    with sync_playwright() as pw, chrome(pw) as browser:
        if browser.version != settings["browser"]:
            raise ValueError("Replay requires the same browser version")
        for key, agents in results.items():
            for name, r in agents.items():
                actions = [
                    a for step in r["trace"] for a in step if isinstance(a, dict)
                ]
                if not any(
                    a["action_type"] == "HOTKEY"
                    and "ctrl" in a["parameters"]["keys"]
                    and a["parameters"]["keys"][-1] in ("left", "right")
                    for a in actions
                ):
                    continue
                row = dict(task=key, agent=name, live=r["success"])
                for version in (1, 2):
                    page = workspace(browser, tasks[key])
                    try:
                        for action in actions:
                            dispatch(page, action, version)
                        row[f"replay_{version}"] = score(page, tasks[key])
                        if (
                            version == settings.get("adapter", 1)
                            and page.evaluate("window.events") != r["outcome"]
                        ):
                            raise ValueError(
                                f"Original action replay diverged for {name} on {key}"
                            )
                    finally:
                        page.context.close()
                rows.append(row)
    return rows


if __name__ == "__main__":
    directory = Path(sys.argv[1])
    rows = audit(directory)
    (directory / "replay.json").write_text(json.dumps(rows, indent=2))
    for row in rows:
        print(row)
