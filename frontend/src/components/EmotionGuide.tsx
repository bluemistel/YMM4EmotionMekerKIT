"use client";
// SPDX-License-Identifier: AGPL-3.0-or-later

import { useEffect, useState } from "react";
import { api, AnalysisItem, GuideInfo } from "@/lib/api";

const EMOTION_LABEL: Record<string, string> = {
  joy: "喜", anger: "怒", sadness: "哀", happiness: "楽", surprise: "驚き",
  embarrassment: "照れ", disgust: "嫌悪", fear: "恐れ", exasperation: "呆れ",
};
const EMOTION_COLOR: Record<string, string> = {
  joy: "var(--em-joy)", anger: "var(--em-anger)", sadness: "var(--em-sadness)",
  happiness: "var(--em-happiness)", surprise: "var(--em-surprise)",
  embarrassment: "var(--em-embarrassment)", disgust: "var(--em-disgust)",
  fear: "var(--em-fear)", exasperation: "var(--em-exasperation)",
};
const TIER_LABEL: Record<string, string> = { weak: "弱", mid: "中", strong: "強" };
const LABEL_KEYS = Object.keys(EMOTION_LABEL);

interface Props {
  item: AnalysisItem | null;
}

function EmoChip({ k }: { k: string }) {
  return (
    <span
      style={{
        display: "inline-flex", alignItems: "center", padding: "1px 8px",
        borderRadius: "10px", fontSize: "0.78rem", fontWeight: 700, color: "#fff",
        background: EMOTION_COLOR[k] || "var(--text-faint)",
      }}
    >
      {EMOTION_LABEL[k] || k}
    </span>
  );
}

/** 「該当する感情」の表示部分（判定の種類ごとのチップ）。 */
function GuideEmotions({ guide }: { guide: GuideInfo }) {
  return (
    <>
      {guide.kind === "default" && (
        <span style={{ fontSize: "0.8rem", color: "var(--text-faint)" }}>デフォルト（しきい値未満／該当なし）</span>
      )}
      {guide.kind === "preset" && (
        <span style={{ fontSize: "0.8rem", color: "var(--text-secondary)" }}>プリセット直接指定</span>
      )}
      {guide.kind === "gradient" && (
        <>
          <span style={{ fontSize: "0.74rem", color: "var(--text-faint)" }}>感情後処理</span>
          <span style={{ fontSize: "0.76rem", color: "var(--text-secondary)", fontWeight: 700 }}>
            {guide.gradient_type === "sudden" ? "急変" : "徐々"}
          </span>
          {guide.emotions[0] && <EmoChip k={guide.emotions[0]} />}
        </>
      )}
      {(guide.kind === "single") && guide.emotions[0] && (
        <>
          <span style={{ fontSize: "0.74rem", color: "var(--text-faint)" }}>単独</span>
          <EmoChip k={guide.emotions[0]} />
          {guide.tier && (
            <span style={{ fontSize: "0.76rem", color: "var(--text-secondary)", fontWeight: 700 }}>（{TIER_LABEL[guide.tier]}）</span>
          )}
        </>
      )}
      {(guide.kind === "compound2" || guide.kind === "compound3") && (
        <>
          <span style={{ fontSize: "0.74rem", color: "var(--text-faint)" }}>複合</span>
          {guide.emotions.map((k, i) => (
            <span key={k} className="flex items-center gap-1.5">
              {i > 0 && <span style={{ color: "var(--text-faint)" }}>＋</span>}
              <EmoChip k={k} />
            </span>
          ))}
        </>
      )}
      {guide.overridden && (
        <span
          style={{
            marginLeft: "4px", fontSize: "0.68rem", fontWeight: 700, color: "#fff",
            background: "var(--accent)", borderRadius: "8px", padding: "1px 7px",
          }}
          title={guide.override_kind === "preset" ? "プリセットで指定（手動）" : "感情で指定（手動）"}
        >
          ユーザー上書き
        </span>
      )}
    </>
  );
}

/** 台詞を選び直すたびに作り直す（key で状態をリセット）ガイド本体。
 *  「この台詞をラベリング」で、いま表示している「該当する感情」（ユーザー上書き・自動判定。
 *  複合のときは第1感情）を、そのまま個人学習データに追加する。 */
function GuideBody({ item, guide }: { item: AnalysisItem; guide: GuideInfo }) {
  const [stored, setStored] = useState<string | null | undefined>(undefined); // undefined=取得中
  const [busy, setBusy] = useState(false);
  const [msg, setMsg] = useState("");
  const [savedOnce, setSavedOnce] = useState(false);

  useEffect(() => {
    let alive = true;
    api.lookupTrainingLabel(item.serif, item.character_name)
      .then((r) => alive && setStored(r.emotion))
      .catch(() => alive && setStored(null));
    return () => { alive = false; };
  }, [item.serif, item.character_name]);

  // ラベルにする感情。「通常」「プリセット直接指定」は感情が無いため対象外。
  const target = guide.emotions[0] && LABEL_KEYS.includes(guide.emotions[0]) ? guide.emotions[0] : null;

  async function save(emotion: string | null) {
    setBusy(true);
    setMsg("");
    try {
      const r = await api.addTrainingLabels([{ text: item.serif, character: item.character_name, emotion }]);
      const total = Object.values(r.counts || {}).reduce((a, b) => a + b, 0);
      setStored(emotion);
      setSavedOnce(true);
      setMsg(emotion
        ? `「${EMOTION_LABEL[emotion]}」で学習データに追加しました（累計 ${total} 件）。`
        : `この台詞のラベルを取り消しました（累計 ${total} 件）。`);
    } catch (e) {
      setMsg(`保存に失敗しました: ${(e as Error).message}`);
    } finally {
      setBusy(false);
    }
  }

  async function rebuild() {
    setBusy(true);
    setMsg("個人モデルを再学習しています…");
    try {
      const r = await api.rebuildPersonalization();
      if (r.trained) {
        const acc = r.holdout_acc != null ? `、検証精度 ${Math.round(r.holdout_acc * 100)}%` : "";
        setMsg(`再学習しました（学習データ ${r.total} 件${acc}）。ローカル（BERT）分析で、設定の「個人適応学習」が有効なとき、次の分析から反映されます。`);
      } else {
        setMsg(r.reason === "insufficient_data"
          ? "学習に必要なデータが不足しています（各感情に数件以上推奨）。"
          : "再学習をスキップしました。");
      }
    } catch (e) {
      setMsg(`再学習に失敗しました: ${(e as Error).message}`);
    } finally {
      setBusy(false);
    }
  }

  const smallBtn: React.CSSProperties = { fontSize: "0.74rem", padding: "3px 10px" };
  const already = !!target && stored === target;
  const buttonTitle = !target
    ? "「通常」やプリセット直接指定の台詞は、感情がないためラベリングできません"
    : `「該当する感情」の${guide.emotions.length > 1 ? "第1感情" : "感情"}（${EMOTION_LABEL[target]}）で個人学習データに追加します`;

  return (
    <div className="space-y-2.5">
      {/* 該当ラベル */}
      <div className="flex items-center gap-2 flex-wrap">
        <span style={{ width: "92px", fontSize: "0.74rem", color: "var(--text-muted)", flexShrink: 0 }}>該当する感情</span>
        <div className="flex items-center gap-1.5 flex-wrap">
          <GuideEmotions guide={guide} />
        </div>
        <div className="flex items-center gap-1.5" style={{ marginLeft: "auto" }}>
          {stored && (
            <span style={{ fontSize: "0.7rem", color: "var(--text-muted)" }} title="個人学習データに保存済みのラベル">
              学習済み：<span style={{ color: EMOTION_COLOR[stored], fontWeight: 700 }}>{EMOTION_LABEL[stored] || stored}</span>
            </span>
          )}
          <button
            onClick={() => target && save(target)}
            disabled={busy || stored === undefined || !target || already}
            className="btn-secondary"
            style={smallBtn}
            title={buttonTitle}
          >
            {already ? "ラベリング済み" : stored ? "ラベルを更新" : "この台詞をラベリング"}
          </button>
        </div>
      </div>

      {(msg || savedOnce) && (
        <div className="flex items-center gap-2 flex-wrap animate-fadeIn" style={{ marginLeft: "100px" }}>
          {msg && <span style={{ fontSize: "0.74rem", color: "var(--text-secondary)" }}>{msg}</span>}
          {savedOnce && stored && (
            <button onClick={() => save(null)} disabled={busy} className="btn-ghost" style={{ ...smallBtn, color: "var(--text-muted)" }}>
              取り消す
            </button>
          )}
          {savedOnce && (
            <button onClick={rebuild} disabled={busy} className="btn-secondary" style={smallBtn}>
              個人モデルを再学習
            </button>
          )}
        </div>
      )}

      {/* 割り当てプリセット */}
      <div className="flex items-center gap-2">
        <span style={{ width: "92px", fontSize: "0.74rem", color: "var(--text-muted)", flexShrink: 0 }}>プリセット</span>
        {guide.preset_name ? (
          <span className="mono-text" style={{ fontSize: "0.82rem", color: "var(--accent)", fontWeight: 700 }}>{guide.preset_name}</span>
        ) : (
          <span style={{ fontSize: "0.8rem", color: "var(--em-anger)", fontWeight: 600 }}>未設定</span>
        )}
      </div>
    </div>
  );
}

/** カラム3: 選択した台詞が「どの感情の組み合わせ/強弱に該当し、どのプリセットが割り当てられるか」を表示するガイド。 */
export default function EmotionGuide({ item }: Props) {
  const guide = item?.guide ?? null;

  return (
    <div className="panel p-4">
      {!item ? (
        <p style={{ fontSize: "0.8rem", color: "var(--text-muted)", padding: "4px 2px" }}>
          上の一覧から台詞を選ぶと、判定された感情の組み合わせ・強弱と、割り当てられるプリセットを表示します。
        </p>
      ) : !guide ? (
        <p style={{ fontSize: "0.8rem", color: "var(--text-faint)", padding: "4px 2px" }}>
          このキャラクターは未設定のため判定できません。
        </p>
      ) : (
        <GuideBody key={`${item.character_name}|${item.frame}|${item.serif}`} item={item} guide={guide} />
      )}
    </div>
  );
}
