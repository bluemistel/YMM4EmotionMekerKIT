# SPDX-License-Identifier: AGPL-3.0-or-later
import unittest

from app.timing_engine import compute_face_placements
from app.ymmp_parser import VoiceItem


def _v(index, frame, length=50):
    return VoiceItem(character_name="あかり", serif=f"台詞{index}", frame=frame,
                     length=length, layer=2, index=index, raw={})


class PlacementVoiceIndicesTest(unittest.TestCase):
    def test_each_placement_lists_its_voices(self):
        voices = [_v(1, 0), _v(2, 60), _v(3, 120), _v(4, 180)]
        results = {
            1: ("通常", {"Eye": "a"}),
            2: ("通常", {"Eye": "a"}),   # 1 と同じ表情 → 1 つのアイテムに結合
            3: ("喜び", {"Eye": "b"}),
            4: ("通常", {"Eye": "a"}),
        }
        placements = compute_face_placements(voices, results)
        self.assertEqual([p.voice_indices for p in placements], [[1, 2], [3], [4]])

    def test_hold_previous_voice_is_attributed_to_extended_item(self):
        voices = [_v(1, 0), _v(2, 60)]
        results = {1: ("喜び", {"Eye": "b"}), 2: ("通常", {"Eye": "a"})}
        placements = compute_face_placements(voices, results, hold_indices={2})
        self.assertEqual([p.voice_indices for p in placements], [[1, 2]])


if __name__ == "__main__":
    unittest.main()
