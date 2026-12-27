"""A tool-free Claude CLI reference using one fresh screenshot request per decision."""

import base64
import io
import json
import subprocess
import tempfile

from PIL import Image
from bridge import translate
from reference import PROMPT


class Claude:
    def __init__(self, model, notes=False):
        self.prompt = PROMPT
        if notes:
            self.prompt += (
                "\nEach request receives only the current screenshot and your recent JSON actions. "
                "Before switching views, preserve needed visible facts in an optional top-level "
                '"note" string of up to 120 characters alongside tool and args.'
            )
        self.model = model
        self.history = []
        self.tokens = 0
        self.cost = 0
        self.actual = set()

    def close(self):
        pass

    def command(self):
        return [
            "claude",
            "-p",
            "--model",
            self.model,
            "--effort",
            "low",
            "--tools",
            "",
            "--strict-mcp-config",
            "--setting-sources",
            "project",
            "--disable-slash-commands",
            "--no-session-persistence",
            "--system-prompt",
            self.prompt,
            "--input-format",
            "stream-json",
            "--output-format",
            "stream-json",
            "--verbose",
        ]

    def count(self, reply):
        if reply.get("is_error"):
            raise RuntimeError("Claude CLI model error")
        self.actual.update(reply.get("modelUsage", {}))
        self.cost += reply.get("total_cost_usd", 0)
        self.tokens += sum(
            reply["usage"].get(k, 0)
            for k in (
                "input_tokens",
                "output_tokens",
                "cache_creation_input_tokens",
                "cache_read_input_tokens",
            )
        )
        return reply["result"].strip()

    def request(self, instruction, obs):
        with Image.open(io.BytesIO(obs["screenshot"])) as image:
            size = image.size
            buf = io.BytesIO()
            image.convert("RGB").save(buf, format="JPEG", quality=85)
        if obs.get("user_response"):
            self.history.append("User: " + obs["user_response"])
        context = (
            instruction
            + f"\nScreen {size}\nRecent steps:\n"
            + "\n".join(self.history[-12:])
        )
        content = [
            {"type": "text", "text": context},
            {
                "type": "image",
                "source": {
                    "type": "base64",
                    "media_type": "image/jpeg",
                    "data": base64.b64encode(buf.getvalue()).decode(),
                },
            },
        ]
        request = dict(type="user", message=dict(role="user", content=content))
        with tempfile.TemporaryDirectory() as work:
            proc = subprocess.run(
                self.command(),
                cwd=work,
                input=json.dumps(request) + "\n",
                text=True,
                capture_output=True,
                timeout=120,
            )
        if proc.returncode:
            raise RuntimeError("Claude CLI request failed")
        reply = next(
            o
            for o in map(json.loads, proc.stdout.splitlines())
            if o.get("type") == "result"
        )
        raw = self.count(reply)
        self.history.append(raw[:1500])
        return raw

    def predict(self, instruction, obs):
        raw = self.request(instruction, obs)
        with Image.open(io.BytesIO(obs["screenshot"])) as image:
            size = image.size
        try:
            msg = json.loads(raw.removeprefix("```json").removesuffix("```"))
            return raw, translate(msg["tool"], msg.get("args", {}), size)
        except (TypeError, ValueError, KeyError, AttributeError, OverflowError):
            self.history.append("Invalid action. Return a single JSON object.")
            return raw, ["WAIT"]
