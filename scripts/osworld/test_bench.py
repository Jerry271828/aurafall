import json
from types import SimpleNamespace
from unittest.mock import Mock
import io

from PIL import Image
import pytest
import bench
from bridge import translate
from reference import Reference


def test_release():
    splits, _, _ = bench.verify()
    assert [len(splits[k]) for k in ("full", "offline")] == [108, 82]
    assert bench.select(splits, "offline", "001") == ["001"]
    with pytest.raises(ValueError):
        bench.select(splits, "offline", "001,001")
    with pytest.raises(ValueError):
        bench.select(splits, "offline", "006")


@pytest.mark.parametrize(
    "tool,args",
    [
        ("click", {"x": -1, "y": 5}),
        ("move_mouse", {"x": 128, "y": 1}),
        ("click", {"x": 0, "y": 1, "button": "other"}),
        ("click", {"x": 1, "y": True}),
        ("press_keys", {"keys": "cmd+"}),
        ("open_app", {"name": "Notes"}),
        ("scroll", {"x": 1, "y": 1, "dy": 1.5}),
        ("execute", {}),
    ],
)
def test_invalid(tool, args):
    with pytest.raises(ValueError):
        translate(tool, args, (128, 96))


def test_motion_and_keys():
    def actions(tool, **kw):
        return translate(tool, kw, (128, 96))

    drag = actions("drag", from_x=1, from_y=2, to_x=3, to_y=4)
    assert [d["action_type"] for d in drag] == ["MOVE_TO", "DRAG_TO"]
    assert actions("scroll", x=127, y=95, dy=3)[1]["parameters"]["dy"] == -3
    assert actions("press_keys", keys="cmd+shift+t")[0]["parameters"]["keys"] == [
        "ctrl",
        "shift",
        "t",
    ]
    assert actions("type_text", text="a'b")[0]["parameters"]["text"] == "a'b"
    assert actions("ask_user", question="Which?") == []


@pytest.mark.parametrize("vendor", ["openai", "anthropic"])
def test_reference(vendor):
    ref = Reference.__new__(Reference)
    ref.client = Mock()
    ref.vendor, ref.model, ref.tokens, ref.calls = vendor, "fixture", 0, 0
    ref.reset()
    reply = '{"tool":"click","args":{"x":2,"y":3}}'
    ref.client.responses.create.return_value = SimpleNamespace(
        output_text=reply, usage=SimpleNamespace(total_tokens=21)
    )
    ref.client.messages.create.return_value = SimpleNamespace(
        content=[SimpleNamespace(type="text", text=reply)],
        usage=SimpleNamespace(input_tokens=18, output_tokens=3),
    )
    out = io.BytesIO()
    Image.new("RGB", (40, 40)).save(out, "PNG")
    _, actions = ref.predict("test", {"screenshot": out.getvalue()})
    assert actions[0]["action_type"] == "CLICK" and ref.tokens == 21


def test_comparison(tmp_path, capsys):
    a, b = tmp_path / "a", tmp_path / "b"
    for path, score in [(a, 0.8), (b, 0.6)]:
        trial = path / "tasks" / "001"
        trial.mkdir(parents=True)
        (path / "config.json").write_text(
            json.dumps(dict(agent=path.name, split="offline", tasks=["001"], steps=50))
        )
        (trial / "metrics.json").write_text(
            json.dumps(dict(task="001", score=score, wall_seconds=100))
        )
    bench.compare(a, b)
    assert "+20.00 points" in capsys.readouterr().out
    config = bench.read(b / "config.json")
    (b / "config.json").write_text(json.dumps(dict(config, steps=100)))
    with pytest.raises(ValueError, match="differ"):
        bench.compare(a, b)
    (b / "config.json").write_text(json.dumps(config))
    (b / "tasks/001/metrics.json").unlink()
    with pytest.raises(ValueError, match="Incomplete"):
        bench.compare(a, b)
