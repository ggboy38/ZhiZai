import json

import pytest

from checks.pico_session import summarize


def test_no_xr_measurement_is_not_zero_or_desktop_success():
    result = summarize('Unity: VR_LESSON {"source":"desktop"}')
    assert result["vrLessonEvents"] == []
    assert result["minimumWindowFps"] is None
    assert result["peakSampledAllocatedMiB"] is None


def test_capture_reports_events_and_recovery_without_inventing_missing_reconnect():
    result = summarize(
        """I Unity : VR_SAMPLE fps=71.2 allocatedMiB=150 boxes=0
Unity: DOCK_INPUT_GAP
Unity: DOCK_REACQUIRED ms=318
Unity: VR_SAMPLE fps=68,4 allocatedMiB=201 boxes=1
Unity: VR_LESSON {"source":"vr","box":"K","decision":"人工示教","points":12,"rejections":1}
Unity: DOCK_INPUT_GAP"""
    )
    assert result["inputGaps"] == 2
    assert result["reacquiredMs"] == [318]
    assert result["minimumWindowFps"] == 68.4
    assert result["peakSampledAllocatedMiB"] == 201
    assert [event["box"] for event in result["vrLessonEvents"]] == ["K"]


def test_incomplete_lesson_json_is_visible():
    with pytest.raises(json.JSONDecodeError):
        summarize("VR_LESSON {")
