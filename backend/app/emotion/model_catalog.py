# SPDX-License-Identifier: AGPL-3.0-or-later
"""LLM プロバイダのモデル一覧取得と「自動（最新の軽量モデル）」の解決。

各社の `/v1/models` から利用可能なモデルを取得し、プロバイダごとの軽量系統
（Claude=Haiku / OpenAI=gpt-N-mini / DeepSeek=Flash）の最新版を選ぶ。
新モデルが出てもアプリ更新なしで追従できるようにするのが目的。

取得に失敗した場合（オフライン・キー未設定・API 変更）は FALLBACK_MODELS を
使い、分析自体は止めない。一覧は API キー単位で 24 時間メモリキャッシュする。
"""
from __future__ import annotations

import hashlib
import logging
import re
import threading
import time

logger = logging.getLogger(__name__)

AUTO_MODEL = "auto"

# 一覧取得に失敗したときの保険（既知の現役軽量モデル）。
FALLBACK_MODELS: dict[str, str] = {
    "claude": "claude-haiku-4-5-20251001",
    "openai": "gpt-5.4-mini",
    "deepseek": "deepseek-v4-flash",
}

# 過去バージョンで「既定値」として保存されていたモデルID。
# これらはユーザーが明示選択したのではなく既定値が書き出されただけなので、
# 読み込み時に AUTO へ移行して新モデルへ自動追従させる。
LEGACY_DEFAULTS: dict[str, set[str]] = {
    "claude": {"claude-haiku-4-5-20251001"},
    "openai": {"gpt-5.4-mini"},
    "deepseek": {"deepseek-v4-flash"},
}

_CACHE_TTL_SECONDS = 24 * 60 * 60
_LIST_TIMEOUT_SECONDS = 15.0
_cache: dict[tuple[str, str], tuple[float, list[dict]]] = {}
_cache_lock = threading.Lock()


def normalize_model_setting(provider: str, value: str | None) -> str:
    """保存値を正規化する。空・旧既定値は AUTO に移行する。"""
    v = (value or "").strip()
    if not v or v in LEGACY_DEFAULTS.get(provider, set()):
        return AUTO_MODEL
    return v


def is_auto(value: str | None) -> bool:
    return (value or "").strip().lower() in ("", AUTO_MODEL)


# ----------------------------------------------------------------------
# 一覧取得
# ----------------------------------------------------------------------
def _key_digest(api_key: str) -> str:
    return hashlib.sha256(api_key.encode("utf-8")).hexdigest()[:16]


def _fetch_models(provider: str, api_key: str) -> list[dict]:
    """プロバイダ API からモデル一覧を取得する。[{id, display_name, created}]。"""
    if provider == "claude":
        import anthropic

        client = anthropic.Anthropic(api_key=api_key, timeout=_LIST_TIMEOUT_SECONDS, max_retries=1)
        out: list[dict] = []
        for m in client.models.list(limit=100):
            created = getattr(m, "created_at", None)
            ts = created.timestamp() if hasattr(created, "timestamp") else 0.0
            out.append({"id": m.id, "display_name": getattr(m, "display_name", None) or m.id, "created": ts})
        return out

    import openai

    base_url = "https://api.deepseek.com" if provider == "deepseek" else None
    client = openai.OpenAI(api_key=api_key, base_url=base_url, timeout=_LIST_TIMEOUT_SECONDS, max_retries=1)
    out = []
    for m in client.models.list():
        out.append({"id": m.id, "display_name": m.id, "created": float(getattr(m, "created", 0) or 0)})
    return out


def list_models(provider: str, api_key: str | None, use_cache: bool = True) -> list[dict]:
    """分析用途に使えるモデル一覧（新しい順）を返す。失敗時は例外を送出する。"""
    if not api_key:
        raise RuntimeError("API キーが未設定です。")
    key = (provider, _key_digest(api_key))
    now = time.time()
    if use_cache:
        with _cache_lock:
            hit = _cache.get(key)
        if hit and now - hit[0] < _CACHE_TTL_SECONDS:
            return hit[1]
    models = [m for m in _fetch_models(provider, api_key) if _is_chat_model(provider, m["id"])]
    models.sort(key=lambda m: (_version_key(provider, m["id"]), m["created"]), reverse=True)
    with _cache_lock:
        _cache[key] = (now, models)
    return models


def clear_cache() -> None:
    with _cache_lock:
        _cache.clear()


# ----------------------------------------------------------------------
# 選択ロジック
# ----------------------------------------------------------------------
_OPENAI_EXCLUDE = ("audio", "realtime", "transcribe", "tts", "image", "search", "embedding",
                   "moderation", "whisper", "dall-e", "codex", "instruct", "computer-use")


def _is_chat_model(provider: str, model_id: str) -> bool:
    mid = model_id.lower()
    if provider == "claude":
        return mid.startswith("claude-")
    if provider == "deepseek":
        return mid.startswith("deepseek-")
    # OpenAI: テキスト対話用の gpt / o 系のみ（音声・画像・埋め込み等は除外）。
    if not (mid.startswith("gpt-") or re.match(r"^o\d", mid)):
        return False
    return not any(x in mid for x in _OPENAI_EXCLUDE)


def _version_key(provider: str, model_id: str) -> tuple:
    """モデルIDに含まれるバージョン番号の比較キー（大きいほど新しい）。"""
    mid = model_id.lower()
    if provider == "claude":
        # claude-haiku-5-5 / claude-3-5-haiku-20241022 / claude-haiku-4-5-20251001
        nums = [int(n) for n in re.findall(r"(?<![0-9])(\d{1,2})(?![0-9])", mid)]
        return tuple(nums[:2]) if nums else (0,)
    if provider == "openai":
        m = re.match(r"^gpt-(\d+)(?:\.(\d+))?", mid)
        if m:
            return (int(m.group(1)), int(m.group(2) or 0))
        return (0,)
    m = re.search(r"v(\d+)(?:\.(\d+))?", mid)
    if m:
        return (int(m.group(1)), int(m.group(2) or 0))
    return (0,)


_DATED_SUFFIX = re.compile(r"-\d{4}-\d{2}-\d{2}$|-\d{8}$")


def pick_light_model(provider: str, models: list[dict]) -> str | None:
    """一覧から最新の軽量モデルを選ぶ。該当なしは None。"""
    ids = [m["id"] for m in models]
    if provider == "claude":
        cands = [i for i in ids if "haiku" in i.lower()]
    elif provider == "openai":
        # gpt-5.4-mini のような別名（日付スナップショットや -nano 等は除外）。
        cands = [i for i in ids if re.match(r"^gpt-\d+(?:\.\d+)?-mini$", i.lower())]
    else:
        cands = [i for i in ids if "flash" in i.lower()] or [i for i in ids if i.lower() == "deepseek-chat"]
    if not cands:
        return None
    order = {m["id"]: (_version_key(provider, m["id"]), m["created"]) for m in models}
    # 同一バージョンなら日付なしの別名を優先（常に最新スナップショットを指すため）。
    cands.sort(key=lambda i: (order[i], not _DATED_SUFFIX.search(i.lower())), reverse=True)
    return cands[0]


def resolve_model(provider: str, setting: str | None, api_key: str | None) -> str:
    """設定値を実際に API へ渡すモデルIDに解決する。AUTO 以外はそのまま返す。"""
    if not is_auto(setting):
        return str(setting).strip()
    try:
        picked = pick_light_model(provider, list_models(provider, api_key))
        if picked:
            return picked
        logger.warning("No light model found for %s; using fallback", provider)
    except Exception as e:  # ネットワーク・認証・SDK 差異など
        logger.warning("Model list fetch failed for %s (%s); using fallback", provider, e)
    return FALLBACK_MODELS[provider]
