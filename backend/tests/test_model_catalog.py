# SPDX-License-Identifier: AGPL-3.0-or-later
import unittest
from unittest import mock

from app.emotion import model_catalog as mc
from app.emotion.llm_analyzer import LlmEmotionAnalyzer


def _m(i, created=0.0):
    return {"id": i, "display_name": i, "created": created}


class PickLightModelTest(unittest.TestCase):
    def test_claude_picks_newest_haiku(self):
        models = [_m("claude-opus-5-5", 5), _m("claude-haiku-4-5-20251001", 3),
                  _m("claude-haiku-5-5", 4), _m("claude-3-5-haiku-20241022", 1)]
        models.sort(key=lambda m: (mc._version_key("claude", m["id"]), m["created"]), reverse=True)
        self.assertEqual(mc.pick_light_model("claude", models), "claude-haiku-5-5")

    def test_openai_picks_highest_mini_alias(self):
        ids = ["gpt-4o-mini", "gpt-5.4-mini", "gpt-5.5-mini", "gpt-5.5-mini-2026-10-01",
               "gpt-5.5", "gpt-5.5-nano", "gpt-4o-mini-realtime-preview"]
        models = [_m(i) for i in ids if mc._is_chat_model("openai", i)]
        self.assertEqual(mc.pick_light_model("openai", models), "gpt-5.5-mini")
        self.assertNotIn("gpt-4o-mini-realtime-preview", [m["id"] for m in models])

    def test_deepseek_flash_then_chat(self):
        self.assertEqual(
            mc.pick_light_model("deepseek", [_m("deepseek-v4-flash"), _m("deepseek-v4.1-flash"), _m("deepseek-chat")]),
            "deepseek-v4.1-flash",
        )
        self.assertEqual(mc.pick_light_model("deepseek", [_m("deepseek-chat"), _m("deepseek-reasoner")]), "deepseek-chat")

    def test_normalize_migrates_legacy_defaults(self):
        self.assertEqual(mc.normalize_model_setting("claude", "claude-haiku-4-5-20251001"), "auto")
        self.assertEqual(mc.normalize_model_setting("openai", ""), "auto")
        self.assertEqual(mc.normalize_model_setting("openai", "gpt-4o"), "gpt-4o")

    def test_resolve_falls_back_on_error(self):
        with mock.patch.object(mc, "_fetch_models", side_effect=RuntimeError("offline")):
            mc.clear_cache()
            self.assertEqual(mc.resolve_model("openai", "auto", "sk-test"), mc.FALLBACK_MODELS["openai"])
        self.assertEqual(mc.resolve_model("claude", "auto", None), mc.FALLBACK_MODELS["claude"])
        self.assertEqual(mc.resolve_model("claude", "claude-sonnet-5-5", None), "claude-sonnet-5-5")

    def test_resolve_auto_uses_list_and_caches(self):
        mc.clear_cache()
        with mock.patch.object(mc, "_fetch_models", return_value=[_m("gpt-5.4-mini"), _m("gpt-6-mini")]) as f:
            self.assertEqual(mc.resolve_model("openai", "auto", "sk-test"), "gpt-6-mini")
            self.assertEqual(mc.resolve_model("openai", "auto", "sk-test"), "gpt-6-mini")
            self.assertEqual(f.call_count, 1)
        mc.clear_cache()


class AnalyzerAutoModelTest(unittest.TestCase):
    def test_auto_model_resolved_lazily(self):
        with mock.patch("app.emotion.llm_analyzer.resolve_model", return_value="claude-haiku-5-5") as r:
            a = LlmEmotionAnalyzer(provider="claude", api_key="k", model="auto")
            r.assert_not_called()
            self.assertEqual(a.model, "claude-haiku-5-5")
            self.assertEqual(a.model, "claude-haiku-5-5")
            self.assertEqual(r.call_count, 1)

    def test_reasoning_detection_future_proof(self):
        cases = {"gpt-5.4-mini": True, "gpt-6-mini": True, "gpt-10": True, "o3-mini": True,
                 "o5": True, "gpt-4o-mini": False, "gpt-4.1": False}
        for mid, expected in cases.items():
            a = LlmEmotionAnalyzer(provider="openai", api_key="k", model=mid)
            self.assertEqual(a._is_openai_reasoning_model(), expected, mid)


if __name__ == "__main__":
    unittest.main()
