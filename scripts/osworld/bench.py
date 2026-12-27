"""Pinned OSWorld 2.1 runner. Only the run subcommand starts provider resources."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import platform
import shlex
import shutil
import statistics
import subprocess
import sys
import time

from bridge import Aurafall, ROOT
from reference import Reference

HOME = ROOT / ".build/benchmark/osworld"
sys.path.insert(0, str(HOME))
REV = "3d778a3c9a34a079316f70df023b166700445792"
TAG = "osworld-v2.1"
EXAMPLES = HOME / "evaluation_examples"
ASSETS = Path(
    os.getenv("OSWORLD_FILE_BASE_URL", str(HOME / "cache/osworld_v2_assets"))
).resolve()


def read(file):
    return json.loads(file.read_text())


def verify():
    if (
        subprocess.check_output(
            ["git", "rev-parse", "HEAD"], cwd=HOME, text=True
        ).strip()
        != REV
    ):
        raise ValueError("Wrong benchmark revision")
    release = read(HOME / "benchmark_releases" / (TAG + ".json"))
    pin = release["task_hash_manifest"]
    data = (HOME / pin["path"]).read_bytes()
    if "sha256:" + hashlib.sha256(data).hexdigest() != pin["sha256"]:
        raise ValueError("Task hash manifest changed")
    files = json.loads(data)["files"]
    full = read(EXAMPLES / "test_v2.json")["tasks"]
    offline = read(EXAMPLES / "test_v2_offline_no_internet.json")["tasks"]
    if (
        len(full) != 108
        or len(offline) != 82
        or len(set(full)) != 108
        or len(set(offline)) != 82
        or not set(offline) < set(full)
    ):
        raise ValueError("Unexpected task split")
    verified = set()
    for task in full:
        path = EXAMPLES / "task_class" / f"task_{task}.py"
        if path.is_file():
            if (
                hashlib.sha256(path.read_bytes()).hexdigest()
                != files[path.name]["sha256"]
            ):
                raise ValueError(f"Task {task} differs from pinned evaluator")
            verified.add(task)
    return {"full": full, "offline": offline}, verified, release


def status():
    from huggingface_hub import get_token

    splits, verified, release = verify()
    size = release["provider_images"]["docker"]["ubuntu"]["artifact_size"]
    print(f"{TAG} {REV} | full {len(splits['full'])}, offline {len(splits['offline'])}")
    print(
        f"Verified task files {len(verified)}/108 | HF login {bool(get_token())} | asset directory {ASSETS.is_dir()}"
    )
    print(
        f"{platform.system()} {platform.machine()} | KVM {Path('/dev/kvm').exists()} | "
        f"free {shutil.disk_usage(HOME).free / 1e9:.1f} GB | compressed VM {size / 1e9:.1f} GB"
    )


def download(which):
    from huggingface_hub import get_token

    verify()
    if not get_token():
        raise ValueError(
            "Accept both dataset gates and use hf auth login on the benchmark host first"
        )
    cmd = [
        sys.executable,
        f"scripts/tools/download_osworld_v2_{which}.py",
        "--benchmark-release",
        TAG,
    ]
    if which == "assets":
        cmd += ["--target-dir", str(ASSETS)]
    subprocess.run(cmd, cwd=HOME, check=True)
    status()


def select(splits, split, tasks):
    ids = tasks.split(",") if tasks else splits[split]
    if len(set(ids)) != len(ids) or not set(ids) <= set(splits[split]):
        raise ValueError("Provide unique three-digit task IDs from the selected split")
    return ids


def run(args):
    splits, verified, _ = verify()
    ids = select(splits, args.split, args.tasks)
    missing = set(ids) - verified
    if missing:
        raise ValueError(f"Missing {len(missing)} gated task files. No VM started.")
    if not ASSETS.is_dir() or not any(ASSETS.iterdir()):
        raise ValueError("Download the pinned gated assets first")
    if args.provider == "docker" and not (
        platform.system() == "Linux"
        and platform.machine() == "x86_64"
        and os.access("/dev/kvm", os.R_OK | os.W_OK)
    ):
        raise ValueError("The Docker runner requires a Linux x86-64 host with KVM")
    if args.steps < 1:
        raise ValueError("Use a positive step limit")
    if (
        not args.tasks
        and args.split == "full"
        and not all(
            os.getenv(k)
            for k in ["WEBSITE_HOST_SUFFIX", "GITLAB_URL", "GITLAB_PRIVATE_TOKEN"]
        )
    ):
        raise ValueError(
            "Configure OSWorld mock websites and private GitLab for the full run"
        )
    vendor, model = args.agent.split(":", 1)
    if vendor == "aurafall" and model in ("sonnet", "opus"):
        if platform.system() != "Darwin" and not args.worker:
            raise ValueError("Supply --worker pointing to the Mac bridge")
        agent = Aurafall(model, shlex.split(args.worker) if args.worker else None)
    elif vendor in ("openai", "anthropic") and model:
        agent = Reference(vendor, model)
    else:
        raise ValueError(
            "Use aurafall:sonnet, aurafall:opus, openai:MODEL or anthropic:MODEL"
        )
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    config = dict(
        revision=REV,
        split=args.split,
        tasks=ids,
        provider=args.provider,
        agent=args.agent,
        steps=args.steps,
        screen=[1920, 1080],
        sleep=0.5,
    )
    manifest = output / "config.json"
    if manifest.exists() and read(manifest) != config:
        raise ValueError("Use a new output directory for a different configuration")
    manifest.write_text(json.dumps(config, indent=2))
    pending = [i for i in ids if not (output / "tasks" / i / "metrics.json").exists()]
    if not pending:
        print("All selected tasks already completed")
        return
    os.environ["OSWORLD_FILE_BASE_URL"] = str(ASSETS)
    os.chdir(HOME)
    from task_loader import load_task_from_file
    from desktop_env.desktop_env import DesktopEnv
    from lib_run_single import run_single_example

    args.result_dir = str(output)
    args.sleep_after_execution = config["sleep"]
    env = DesktopEnv(
        provider_name=args.provider,
        region="us-east-1" if args.provider == "aws" else None,
        action_space="computer_13",
        screen_size=(1920, 1080),
        headless=True,
        os_type="Ubuntu",
        require_a11y_tree=False,
    )
    try:
        for task in pending:
            example = load_task_from_file(
                str(EXAMPLES / "task_class" / f"task_{task}.py")
            )
            folder = output / "tasks" / task
            folder.mkdir(parents=True, exist_ok=True)
            trial = folder / str(time.time_ns())
            trial.mkdir()
            scores = []
            agent.calls = agent.tokens = 0
            start = time.monotonic()
            try:
                run_single_example(
                    agent,
                    env,
                    example,
                    args.steps,
                    example["instruction"],
                    args,
                    str(trial),
                    scores,
                )
            finally:
                if vendor == "aurafall":
                    agent.close()
            if len(scores) != 1 or not 0 <= scores[0] <= 1:
                raise ValueError("Evaluator returned an invalid score")
            row = dict(
                task=task,
                score=scores[0],
                wall_seconds=time.monotonic() - start,
                calls=agent.calls,
                reported_tokens=agent.tokens,
                trial=trial.name,
            )
            (folder / "metrics.tmp").write_text(json.dumps(row))
            (folder / "metrics.tmp").replace(folder / "metrics.json")
            print(json.dumps(row), flush=True)
    finally:
        try:
            agent.close()
        finally:
            env.close()


def report(folder):
    config = read(folder / "config.json")
    rows = {}
    for task in config["tasks"]:
        file = folder / "tasks" / task / "metrics.json"
        if file.exists():
            row = read(file)
            if row["task"] != task or not 0 <= row["score"] <= 1:
                raise ValueError(f"Invalid metrics for {task}")
            rows[task] = row
    return config, rows


def compare(left, right):
    a, x = report(left)
    b, y = report(right)
    if {k: v for k, v in a.items() if k != "agent"} != {
        k: v for k, v in b.items() if k != "agent"
    }:
        raise ValueError("Run settings or task lists differ")
    if not x or set(x) != set(y) or set(x) != set(a["tasks"]):
        raise ValueError("Incomplete pair. Resume missing trials before comparing.")
    print(
        f"{a['split']} selection, {len(x)} matched tasks. Wall time includes setup and scoring."
    )
    delta = []
    for task in x:
        diff = x[task]["score"] - y[task]["score"]
        delta.append(diff)
        print(f"{task} {x[task]['score']:.4f} {y[task]['score']:.4f} {diff:+.4f}")
    for config, rows in [(a, x), (b, y)]:
        score = statistics.mean(r["score"] for r in rows.values())
        seconds = statistics.median(r["wall_seconds"] for r in rows.values())
        print(
            f"{config['agent']} partial credit {score:.2%}, median wall {seconds:.1f}s"
        )
    print(
        f"Left minus right {100*statistics.mean(delta):+.2f} points. "
        f"Wins {sum(d>0 for d in delta)}, ties {delta.count(0)}, losses {sum(d<0 for d in delta)}"
    )


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    commands = cli.add_subparsers(dest="cmd", required=True)
    commands.add_parser("status")
    get = commands.add_parser("download")
    get.add_argument("which", choices=["tasks", "assets"])
    start = commands.add_parser("run")
    start.add_argument("--agent", required=True)
    start.add_argument("--output", required=True, type=Path)
    start.add_argument("--provider", choices=["docker", "aws"], required=True)
    start.add_argument("--split", choices=["full", "offline"], default="offline")
    start.add_argument(
        "--tasks", help="Comma-separated subset. Omit for the complete split."
    )
    start.add_argument("--steps", type=int, default=100)
    start.add_argument("--worker", help="Mac bridge command without tier")
    pair = commands.add_parser("compare")
    pair.add_argument("left", type=Path)
    pair.add_argument("right", type=Path)
    args = cli.parse_args()
    try:
        if args.cmd == "status":
            status()
        if args.cmd == "download":
            download(args.which)
        if args.cmd == "run":
            run(args)
        if args.cmd == "compare":
            compare(args.left, args.right)
    except (ValueError, RuntimeError, OSError) as exc:
        cli.error(str(exc))


if __name__ == "__main__":
    main()
