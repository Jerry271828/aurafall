"""Render complete runs as one self-contained, shareable report."""

import json
from html import escape
from pathlib import Path
from statistics import median
import sys

LABELS = {
    "research": "Compare delivered prices",
    "document": "Edit one word",
    "sheet": "Calculate an order total",
    "files": "Archive the signed file",
    "handoff": "Copy a code across views",
    "popup": "Decline an upgrade",
    "dictation": "Preserve exact dictation",
    "interrupt": "Honor the interruption",
    "stock": "Supplier availability",
    "calendar": "Calendar availability",
}


def render(folder):
    config = json.loads((folder / "config.json").read_text())
    results = json.loads((folder / "results.json").read_text())
    agents = config["agents"]
    tasks = config["tasks"]
    if set(results) != set(tasks) or any(
        set(r) != set(agents) or any("error" in v for v in r.values())
        for r in results.values()
    ):
        raise ValueError("Incomplete comparison")
    paired = [t for t in tasks if all(results[t][agent]["tokens"] for agent in agents)]
    cards, rows = [], []
    for agent in agents:
        trials = [results[t][agent] for t in tasks]
        wins = sum(r["success"] for r in trials)
        elapsed = sum(r["seconds"] for r in trials)
        latency = median(r["seconds"] for r in trials)
        steps = sum(r["steps"] for r in trials)
        tokens = [results[t][agent]["tokens"] for t in paired]
        usage = f"{sum(tokens):,}" if tokens else "Incomplete"
        costs = [r.get("cost") for r in trials]
        cost = f" · ${sum(costs):.2f}" if all(costs) else ""
        versions = sorted({m for r in trials for m in r.get("models", [])})
        version = ", ".join(versions) or "Model alias only"
        print(
            agent,
            f"{wins}/{len(tasks)}",
            f"{elapsed:.2f}s total",
            f"{latency:.2f}s median",
            steps,
            "steps",
            usage,
            "reported tokens" + cost,
        )
        cards.append(
            f"""<section><h2>{escape(agent)}</h2><small>{escape(version)}</small>
            <p><b>{wins}/{len(tasks)}</b> passed</p><meter min="0" max="{len(tasks)}" value="{wins}"></meter>
            <p>{elapsed:.2f}s total · {latency:.2f}s median<br>{steps} steps · {usage} reported tokens{cost}</p></section>"""
        )
    families = sorted({t.split("-")[0] for t in tasks})
    groups = []
    for family in families:
        subset = [t for t in tasks if t.split("-")[0] == family]
        cells = []
        for a in agents:
            passed = sum(results[t][a]["success"] for t in subset)
            color = "Pass" if passed == len(subset) else "Miss"
            cells.append(f'<td class="{color}">{passed}/{len(subset)}</td>')
        groups.append(
            f'<tr><th scope="row">{escape(LABELS.get(family,family))}</th>{"".join(cells)}</tr>'
        )
    audit = folder / "replay.json"
    replays = json.loads(audit.read_text()) if audit.exists() else []
    changed = [
        (r["agent"], r["task"]) for r in replays if r["replay_1"] != r["replay_2"]
    ]
    guest_note = ""
    if any(a.startswith("aurafall:") for a in agents):
        guest_note = "<p><strong>Simulator configuration</strong> · aurafall:sonnet and aurafall:opus use a short guest prompt and the 11 simulator actions. The installed Mac app uses a longer prompt and all its actions. The optional aurafall-full runner keeps that prompt and catalog, with actions still confined to the simulator.</p>"
    warning = ""
    if changed:
        warning = (
            "<p><strong>Keyboard replay</strong> · The corrected Mac word-selection shortcut changed these outcomes in offline replay. Live scores below are unchanged.</p><ul>"
            + "".join(f"<li>{escape(a)} · {escape(t)}</li>" for a, t in changed)
            + "</ul>"
        )
    for task in tasks:
        row = '<th scope="row">' + escape(LABELS.get(task, task)) + "</th>"
        for agent in agents:
            r = results[task][agent]
            status = "Pass" if r["success"] else "Miss"
            trace = escape(json.dumps(r["trace"], indent=2, ensure_ascii=False))
            tokens = format(r["tokens"], ",") if r["tokens"] else "Unknown"
            end = "Reported done" if r["done"] else "Step limit reached"
            row += f"""<td><details><summary class="{status}">{status} · {r['seconds']:.2f}s</summary>
                <small>{r['steps']} steps · {tokens} tokens<br>{end}</small><pre>{trace}</pre></details></td>"""
        passed = all(results[task][a]["success"] for a in agents)
        rows.append(
            f'<tr data-pass="{int(passed)}" data-family="{escape(task.split("-")[0])}">'
            + row
            + "</tr>"
        )
    header = "".join(f"<th>{escape(agent)}</th>" for agent in agents)
    options = "".join(
        f'<option value="{escape(f)}">{escape(LABELS.get(f,f))}</option>'
        for f in families
    )
    controls = (
        """<label>Task family <select id="group" onchange="filterRows()"><option value="">All</option>"""
        + options
        + """</select></label>
    <label><input type="checkbox" id="miss" onchange="filterRows()"> Show misses only</label>
    <script type="text/javascript">
    function filterRows() {
        const family=document.getElementById('group').value;
        const miss=document.getElementById('miss').checked;
        for(const row of document.querySelectorAll('tr[data-family]'))
            row.hidden = (family && row.dataset.family!==family) || (miss && row.dataset.pass==='1');
    }
    </script>"""
    )
    timing = (
        "Assistants that stay open (Aurafall, claude-warm) are timed once they have started. Time includes network delays."
        if config.get("start") == "ready"
        else "Time includes local startup and network delays."
    )
    style = """body{background:#f5f6f3;color:#152d33;font:16px/1.55 system-ui;margin:auto;max-width:1024px;padding:5vw}
    h1{font-size:clamp(29px,5vw,48px);letter-spacing:-.045em;line-height:1.1;margin:12px 0}
    h2,p{margin:8px 0}header,.Pass{color:#056753}.Miss{color:#b43520}summary{cursor:pointer;font-weight:600}
    article{display:grid;grid-template-columns:repeat(auto-fit,minmax(245px,1fr));gap:16px;margin:26px 0}
    section,table{background:white;border-radius:14px}section{padding:20px}small,footer{color:#516369}
    b{font-size:36px}meter{width:100%;height:14px}div{overflow:auto}table{width:100%;text-align:left;border-spacing:0}
    td,th{padding:14px;border-bottom:1px solid #e9edea;vertical-align:top}pre{max-width:300px;overflow:auto;font-size:12px}
    h2,th{overflow-wrap:anywhere}select{font:inherit;margin:8px;padding:6px}label{display:inline-block;margin-bottom:12px}thead th{background:#183942;color:white}tr[hidden]{display:none}
    footer{margin:22px 0;font-size:14px}"""
    return f"""<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
    <title>Aurafall local benchmark</title><style>{style}</style><header>AURAFALL &nbsp; / &nbsp; LOCAL BENCHMARK</header>
    <h1>Desktop task comparison</h1>
    <p>Seed {config['seed']} · {config['steps']} steps per task · Chromium {escape(config['browser'])} · One trial per agent per task</p>
    {guest_note}<article>{''.join(cards)}</article>
    <p>Token totals cover the {len(paired)} of {len(tasks)} tasks where every agent reported usage. A task can pass at the step limit if the final state is correct.</p>
    {warning}<h2>By task family</h2>
    <div><table><thead><tr><th>Family</th>{header}</tr></thead><tbody>{''.join(groups)}</tbody></table></div>
    <h2>Task results</h2><p>Open a result to inspect its actions.</p>{controls}
    <div><table><thead><tr><th>Task</th>{header}</tr></thead><tbody>{''.join(rows)}</tbody></table></div>
    <footer>Each task scores the final state in a simulated browser workspace. Voice cases use text.
    These custom tasks have no official OSWorld score. {timing}
    Aurafall keeps a planner session per task. CLI references start a fresh process per plan. Plans may contain multiple actions. Concurrent trials share host resources.
    Reported tokens include cached input where available and do not measure cost. The cost is what Claude Code reports, at API prices and without the start of a session.</footer></html>"""


if __name__ == "__main__":
    directory = Path(sys.argv[1])
    (directory / "report.html").write_text(render(directory))
