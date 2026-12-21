import math

import pytest

from learning.train import angular, examples


def test_world_rotation_delta():
    assert angular([0, 0, 0, 1], [0, 0, 0, -1]) == [0, 0, 0]
    assert angular([0, 0, 0, 1], [0, math.sin(0.0125), 0, math.cos(0.0125)]) == pytest.approx(
        [0, 1, 0]
    )


def test_no_future_observation_or_cross_scene():
    prev = {
        "tick": 0,
        "q": [0] * 6,
        "tcp": [0, 0.3, 0.4, 0, 0, 0, 1],
        "op": "move",
        "held": "",
        "cargo": [-0.46, 0.06, 0.4, 0, 0, 0, 1],
    }
    now = {**prev, "tick": 1, "q": [0.1] * 6, "command": [0.006, 0.3, 0.4, 0, 0, 0, 1], "fault": ""}
    clip = {
        "result": {
            "mode": "test",
            "plan_id": "key",
            "success": True,
            "layout": "plain",
            "version": "cell-1",
            "ticks": 2,
        },
        "frames": [prev, now],
    }
    ((obs, delta, label),) = examples(clip, "key", "plain")
    assert obs[:6] == prev["q"] and len(obs) == 21 and label == 0
    assert delta == pytest.approx([1, 0, 0, 0, 0, 0])
    with pytest.raises(ValueError):
        list(examples(clip, "key", "west"))
    clip["result"]["mode"] = "replay"
    with pytest.raises(ValueError):
        list(examples(clip, "key", "plain"))
