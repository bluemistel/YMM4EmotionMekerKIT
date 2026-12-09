# SPDX-License-Identifier: AGPL-3.0-or-later
import tempfile
import unittest
from collections import Counter
from pathlib import Path
from unittest import mock

from app.config import CharacterConfig
from app.emotion.base import EmotionResult
from app.expression_mapper import ExpressionMapper


class _Presets:
    def __init__(self, names):
        self.presets = {n: object() for n in names}

    def get_preset_names(self):
        return list(self.presets)


def _mapper(default="通常", extra=(), names=("通常", "通常B", "通常C", "喜び")):
    cfg = CharacterConfig(emotion_presets={"default": default, "joy": "喜び"},
                          default_presets_extra=list(extra))
    return ExpressionMapper(cfg, _Presets(names))


NEUTRAL = EmotionResult()  # 全感情 0 → 「通常」


class DefaultPoolTest(unittest.TestCase):
    def test_without_extras_behaves_as_before(self):
        m = _mapper()
        for i in range(20):
            self.assertEqual(m.resolve_slot(NEUTRAL, 0.3, seed=f"s{i}"), ("default", "通常"))

    def test_pick_is_deterministic_per_seed(self):
        m = _mapper(extra=["通常B", "通常C"])
        first = m.resolve_slot(NEUTRAL, 0.3, seed="あかり|120|こんにちは")
        for _ in range(5):
            self.assertEqual(m.resolve_slot(NEUTRAL, 0.3, seed="あかり|120|こんにちは"), first)

    def test_spreads_over_pool_and_duplicates_weight(self):
        m = _mapper(extra=["通常B", "通常B", "通常B"])  # 通常:通常B = 1:3
        picks = Counter(m.resolve_slot(NEUTRAL, 0.3, seed=f"line{i}")[1] for i in range(4000))
        self.assertEqual(set(picks), {"通常", "通常B"})
        ratio = picks["通常B"] / picks["通常"]
        self.assertTrue(2.4 < ratio < 3.7, ratio)

    def test_unknown_extras_are_ignored(self):
        m = _mapper(extra=["存在しない"])
        self.assertEqual(m.default_pool(), ["通常"])

    def test_extras_used_when_main_default_unset(self):
        m = _mapper(default="", extra=["通常C"])
        self.assertEqual(m.resolve_slot(NEUTRAL, 0.3, seed="x")[1], "通常C")

    def test_emotional_lines_unaffected(self):
        m = _mapper(extra=["通常B"])
        self.assertEqual(m.resolve_slot(EmotionResult(joy=0.7), 0.3, seed="x"), ("emotion:joy", "喜び"))

    def test_no_seed_returns_main_default(self):
        m = _mapper(extra=["通常B", "通常C"])
        self.assertEqual(m.resolve_slot(NEUTRAL, 0.3)[1], "通常")


class FindLabelTest(unittest.TestCase):
    def test_latest_label_wins_and_cancel_clears(self):
        from app import training_store
        with tempfile.TemporaryDirectory() as d, \
                mock.patch.object(training_store, "training_dir", return_value=Path(d)):
            training_store.append_labels([{"text": "やったね！", "character": "あかり", "emotion": "joy"}])
            self.assertEqual(training_store.find_label("やったね！", "あかり"), "joy")
            self.assertIsNone(training_store.find_label("やったね！", "ゆかり"))
            training_store.append_labels([{"text": "やったね！", "character": "あかり", "emotion": "surprise"}])
            self.assertEqual(training_store.find_label("やったね！", "あかり"), "surprise")
            training_store.append_labels([{"text": "やったね！", "character": "あかり", "emotion": None}])
            self.assertIsNone(training_store.find_label("やったね！", "あかり"))


if __name__ == "__main__":
    unittest.main()
