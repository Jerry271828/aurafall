"""OSWorld computer_13 adapter. No guest actions are executed by this process."""

import argparse
import base64
import io
import json
import os
from pathlib import Path
import re
import select
import shlex
import subprocess
import sys
import tempfile
import time

ROOT = Path(__file__).resolve().parents[2]
WORKER = Path(__file__).resolve()


def answer(proc, action):
    deadline = time.monotonic() + 300
    while not action.exists():
        if proc.poll() is not None and not action.exists():
            raise RuntimeError("Swift worker ended without a response")
        if time.monotonic() >= deadline:
            raise TimeoutError("No response from Aurafall")
        time.sleep(0.01)
    data = action.read_text()
    action.unlink()
    return data


def worker(tier):
    """One fresh, isolated Swift test process per phase. Stdout is JSONL only."""
    with tempfile.TemporaryDirectory(prefix="aurafall-guest-") as temp:
        directory = Path(temp)
        action = directory / "action.json"
        frame = directory / "frame.json"
        env = dict(os.environ, AURAFALL_OSWORLD_DIR=temp, AURAFALL_OSWORLD_TIER=tier)
        # AURAFALL_TEST_RUNNER measures another build, such as an optimized or an older one.
        runner = shlex.split(os.getenv("AURAFALL_TEST_RUNNER", "swift test --skip-build"))
        proc = subprocess.Popen(
            [*runner, "--filter", "osworldGuestBridge"],
            cwd=ROOT,
            env=env,
            stdin=subprocess.DEVNULL,
            stdout=sys.stderr,
        )
        try:
            print(answer(proc, action), flush=True)  # started and ready, like the app in daily use
            for line in sys.stdin:
                tmp = directory / "next"
                tmp.write_text(line)
                tmp.replace(frame)
                data = answer(proc, action)
                print(data, flush=True)
                if json.loads(data)["tool"] == "done":
                    if proc.wait(timeout=30):
                        raise RuntimeError("Swift bridge failed")
                    break
        finally:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=15)


def translate(tool, args, size):
    """Build a closed set of structured guest actions. Never accept executable code."""

    def point(prefix=""):
        x, y = args[prefix + "x"], args[prefix + "y"]
        if any(type(v) not in (float, int) for v in (x, y)):
            raise ValueError("non-numeric point")
        if not (0 <= x < size[0] and 0 <= y < size[1]):
            raise ValueError("point outside guest")
        return dict(x=int(x), y=int(y))

    def act(kind, **params):
        return {"action_type": kind, "parameters": params}

    if tool == "click":
        button, count = args.get("button", "left"), args.get("clicks", 1)
        if (
            button not in ("left", "right")
            or type(count) is not int
            or not 1 <= count <= 3
        ):
            raise ValueError("invalid click")
        return [act("CLICK", **point(), button=button, num_clicks=count)]
    if tool == "move_mouse":
        return [act("MOVE_TO", **point())]
    if tool == "drag":
        return [act("MOVE_TO", **point("from_")), act("DRAG_TO", **point("to_"))]
    if tool == "scroll":
        dx, dy = args.get("dx", 0), args.get("dy", 0)
        if any(type(n) is not int or abs(n) > 1000 for n in (dx, dy)):
            raise ValueError("invalid scroll")
        return [act("MOVE_TO", **point()), act("SCROLL", dx=dx, dy=-dy)]
    if tool == "type_text" and isinstance(args.get("text"), str):
        return [act("TYPING", text=args["text"])]
    if tool == "press_keys":
        aliases = {
            "cmd": "ctrl",
            "command": "ctrl",
            "control": "ctrl",
            "return": "enter",
            "option": "alt",
            "escape": "esc",
            "super": "win",
        }
        keys = [k.strip().lower() for k in args["keys"].split("+")]
        keys = [aliases.get(k, k) for k in keys]
        # Use the same key vocabulary as the upstream guest controller.
        from desktop_env.actions import KEYBOARD_KEYS

        if not all(
            k in KEYBOARD_KEYS and re.fullmatch(r"[a-z0-9]{1,15}|[.,;/=\[\]_-]", k)
            for k in keys
        ):
            raise ValueError("invalid key")
        return [
            act("PRESS", key=keys[0]) if len(keys) == 1 else act("HOTKEY", keys=keys)
        ]
    if tool in ("ask_user", "confirm_action"):
        return []
    if tool in ("done", "screenshot"):
        return ["DONE" if tool == "done" else "WAIT"]
    raise ValueError("unsupported tool")


class Aurafall:
    action_space = "computer_13"

    def __init__(self, tier, command=None):
        self.command = (command or [sys.executable, str(WORKER)]) + [tier]
        self.proc = None
        self.asked = False
        self.startup = 0
        self.tokens = 0
        self.cost = 0
        self.calls = 0

    def reset(self, *args):
        self.close()

    def close(self):
        if self.proc:
            self.proc.stdin.close()
            try:
                self.proc.wait(timeout=20)
            except subprocess.TimeoutExpired:
                self.proc.kill()
                self.proc.wait()
            self.proc.stdout.close()
            self.proc = None
            self.asked = False

    def read(self):
        if not select.select([self.proc.stdout], [], [], 340)[0]:
            raise TimeoutError("No reply from the Mac bridge")
        line = self.proc.stdout.readline()
        if not line:
            raise RuntimeError("Aurafall worker disconnected. Check its stderr.")
        return json.loads(line)

    def start(self):
        """Start Aurafall and Claude ahead of the first request, as the app does when it opens."""
        self.proc = subprocess.Popen(
            self.command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True
        )
        ready = self.read()
        if ready["tool"] != "ready":
            raise RuntimeError("Unexpected first message from the Mac bridge")
        self.startup = ready["tokens"]

    def predict(self, instruction, obs):
        from PIL import Image

        with Image.open(io.BytesIO(obs["screenshot"])) as image:
            buf = io.BytesIO()
            image.convert("RGB").save(buf, format="JPEG", quality=85)
            width, height = image.size
        frame = {
            "size": f"{width}x{height}",
            "jpeg": base64.b64encode(buf.getvalue()).decode(),
        }
        if not self.proc:
            self.start()
        if not self.asked:
            frame["instruction"] = instruction
            self.asked = True
        if "user_response" in obs:
            frame["answer"] = obs["user_response"]
        for _ in range(4):
            self.proc.stdin.write(json.dumps(frame) + "\n")
            self.proc.stdin.flush()
            message = self.read()
            tool, args = message["tool"], message["args"]
            self.calls += 1
            try:
                actions = translate(tool, args, (width, height))
            except (ValueError, KeyError, AttributeError, TypeError, OverflowError):
                frame = {
                    "size": frame["size"],
                    "jpeg": frame["jpeg"],
                    "invalid": "Invalid guest action or coordinates",
                }
                continue
            if tool == "done":
                self.tokens += message["tokens"]
                self.cost += message["cost"]
            return args.get("question") or args.get("description") or tool, actions
        raise RuntimeError("Repeated invalid actions")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("tier", choices=["smoke", "sonnet", "opus"])
    worker(parser.parse_args().tier)
