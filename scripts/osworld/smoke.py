"""Exercise the official run loop with a synthetic guest. No scored tasks or API calls."""

import io
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
from unittest.mock import Mock, patch

from PIL import Image
from bridge import Aurafall
from bench import HOME


class FakeGuest:
    controller = Mock()

    def reset(self, task_config):
        self.actions = []

    def _get_obs(self):
        out = io.BytesIO()
        Image.new("RGB", (64, 48), "blue" if self.actions else "red").save(out, "PNG")
        return {"screenshot": out.getvalue()}

    def step(self, action, pause):
        self.actions.append(action)
        return self._get_obs(), 0, action == "DONE", {}

    def evaluate(self):
        expected = [
            {
                "action_type": "CLICK",
                "parameters": {"x": 12, "y": 23, "button": "left", "num_clicks": 1},
            },
            "DONE",
        ]
        assert self.actions == expected
        return {"score": 0.375, "fixture": True}


def smoke(command=None):
    sys.path.insert(0, str(HOME))
    import lib_run_single

    agent = Aurafall("smoke", command)
    try:
        with tempfile.TemporaryDirectory() as folder:
            example = {"id": "synthetic", "instruction": "Simulated click"}
            args = SimpleNamespace(result_dir=folder, sleep_after_execution=0)
            scores = []
            with patch.object(lib_run_single.time, "sleep", return_value=None):
                lib_run_single.run_single_example(
                    agent,
                    FakeGuest(),
                    example,
                    3,
                    example["instruction"],
                    args,
                    folder,
                    scores,
                )
            assert scores == [0.375]
            assert float((Path(folder) / "result.txt").read_text()) == 0.375
            assert len((Path(folder) / "traj.jsonl").read_text().splitlines()) == 2
            print(
                "Official loop OK: two synthetic frames, guest click, DONE, trajectory and fixture score. No benchmark score."
            )
    finally:
        agent.close()


if __name__ == "__main__":
    smoke(sys.argv[1:] or None)
