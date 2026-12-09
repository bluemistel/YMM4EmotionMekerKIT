"use client";
// SPDX-License-Identifier: AGPL-3.0-or-later

import { useEffect, useState } from "react";
import { AnalysisItem, isYmm4Plugin, ymm4ApplySelection } from "@/lib/api";
import { frameToTime } from "@/lib/utils";

const EMOTION_BADGE_CLASS: Record<string, string> = {
  joy: "badge-joy",
  anger: "badge-anger",
  sadness: "badge-sadness",
  happiness: "badge-happiness",
  surprise: "badge-surprise",
  embarrassment: "badge-embarrassment",
  disgust: "badge-disgust",
  fear: "badge-fear",
  exasperation: "badge-exasperation",
};

const EMOTION_LABELS: Record<string, string> = {
  joy: "喜",
  anger: "怒",
  sadness: "哀",
  happiness: "楽",
  surprise: "驚",
  embarrassment: "照",
  disgust: "嫌",
  fear: "恐",
  exasperation: "呆",
};

const GROUP_COLORS = [
  "var(--em-sadness)",
  "var(--em-happiness)",
  "var(--em-joy)",
  "var(--em-surprise)",
  "var(--em-embarrassment)",
  "var(--cyan)",
  "var(--gradient-sudden)",
  "var(--em-anger)",
];

interface Props {
  analysisResults: Record<string, AnalysisItem> | null;
  fps: number;
  onSelectVoice?: (voiceIndex: number) => void;
  onReanalyze?: () => void;
  onReanalyzeGroup?: (groupId: number) => void;
  analyzing?: boolean;
  groupAnalyzing?: boolean;
  selectedVoiceIndex?: number | null;
}

export default function DialogueList({
  analysisResults,
  fps,
  onSelectVoice,
  onReanalyze,
  onReanalyzeGroup,
  analyzing,
  groupAnalyzing,
  selectedVoiceIndex,
}: Props) {
  const [filter, setFilter] = useState("");
  // 複数選択（Ctrl=追加/解除、Shift=範囲）。selectedVoiceIndex は「主選択」（詳細表示の対象）。
  const [multi, setMulti] = useState<number[]>([]);
  const [anchor, setAnchor] = useState<number | null>(null);
  const [inPlugin, setInPlugin] = useState(false);
  const [sending, setSending] = useState(false);
  const [sendMsg, setSendMsg] = useState<{ ok: boolean; text: string } | null>(null);

  useEffect(() => setInPlugin(isYmm4Plugin()), []);
  // 外部（タイムライン等）から主選択が変わったら、複数選択をその 1 件に合わせる。
  useEffect(() => {
    if (selectedVoiceIndex == null) {
      setMulti([]);
      return;
    }
    setMulti((prev) => (prev.includes(selectedVoiceIndex) ? prev : [selectedVoiceIndex]));
  }, [selectedVoiceIndex]);

  const items = analysisResults
    ? Object.entries(analysisResults)
        .map(([idx, item]) => ({ ...item, voiceIndex: parseInt(idx) }))
        .sort((a, b) => a.frame - b.frame)
    : [];

  const filtered = filter
    ? items.filter(
        (item) =>
          item.serif.includes(filter) || item.character_name.includes(filter)
      )
    : items;

  // 選択中の台詞が属するグループID（未選択・グループ未検出時は null）。
  const selectedItem =
    selectedVoiceIndex != null
      ? items.find((it) => it.voiceIndex === selectedVoiceIndex)
      : undefined;
  const selectedGroupId =
    selectedItem?.group_id !== undefined && selectedItem?.group_id !== null
      ? selectedItem.group_id
      : null;

  const selection = multi.length ? multi : selectedVoiceIndex != null ? [selectedVoiceIndex] : [];
  const selectionSet = new Set(selection);

  function handleRowClick(e: React.MouseEvent, idx: number) {
    const ids = filtered.map((it) => it.voiceIndex);
    if (e.shiftKey) {
      const from = anchor ?? selectedVoiceIndex ?? idx;
      const a = ids.indexOf(from);
      const b = ids.indexOf(idx);
      if (a >= 0 && b >= 0) {
        const [lo, hi] = a < b ? [a, b] : [b, a];
        setMulti(ids.slice(lo, hi + 1));
      } else {
        setMulti([idx]);
      }
    } else if (e.ctrlKey || e.metaKey) {
      if (selection.includes(idx)) {
        const next = selection.filter((x) => x !== idx);
        if (next.length === 0) return; // 最後の 1 件は外さない
        setMulti(next);
        setAnchor(idx);
        setSendMsg(null);
        onSelectVoice?.(next[next.length - 1]);
        return;
      }
      setMulti([...selection, idx]);
      setAnchor(idx);
    } else {
      setMulti([idx]);
      setAnchor(idx);
    }
    setSendMsg(null);
    onSelectVoice?.(idx);
  }

  async function sendSelection() {
    const indices = items.filter((it) => selectionSet.has(it.voiceIndex)).map((it) => it.voiceIndex);
    if (indices.length === 0) return;
    setSending(true);
    setSendMsg(null);
    try {
      const r = await ymm4ApplySelection(indices);
      if (r.face_items_count === 0) {
        setSendMsg({ ok: false, text: "送れる表情がありません（キャラクター未設定、または未分析の台詞です）。" });
      } else {
        const fail = r.failures.length ? `／追加できなかったもの ${r.failures.length} 件: ${r.failures[0]}` : "";
        setSendMsg({ ok: r.failures.length === 0, text: `選択した ${indices.length} 台詞の表情を YMM4 に送りました（追加 ${r.added} 件）${fail}` });
      }
    } catch (err) {
      setSendMsg({ ok: false, text: err instanceof Error ? err.message : String(err) });
    } finally {
      setSending(false);
    }
  }

  let lastGroupId: number | null | undefined = undefined;

  return (
    <div className="panel p-5">
      <div className="flex items-center justify-between mb-3">
        <div className="flex items-center gap-2">
          <span style={{ color: "var(--accent)", fontSize: "0.68rem" }}>&#9670;</span>
          <h2 className="section-title">感情分析結果</h2>
          <button
            type="button"
            onClick={() => window.dispatchEvent(new CustomEvent("open-settings", { detail: { section: "analysis" } }))}
            className="btn-ghost"
            title="感情分析の詳細設定を開く"
            style={{ color: "var(--text-muted)", padding: "2px 4px", lineHeight: 1 }}
          >
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" style={{ verticalAlign: "-2px" }}>
              <circle cx="12" cy="12" r="3" />
              <path d="M19.4 15a1.65 1.65 0 00.33 1.82l.06.06a2 2 0 11-2.83 2.83l-.06-.06a1.65 1.65 0 00-1.82-.33 1.65 1.65 0 00-1 1.51V21a2 2 0 01-4 0v-.09A1.65 1.65 0 009 19.4a1.65 1.65 0 00-1.82.33l-.06.06a2 2 0 11-2.83-2.83l.06-.06a1.65 1.65 0 00.33-1.82 1.65 1.65 0 00-1.51-1H3a2 2 0 010-4h.09A1.65 1.65 0 004.6 9a1.65 1.65 0 00-.33-1.82l-.06-.06a2 2 0 112.83-2.83l.06.06a1.65 1.65 0 001.82.33H9a1.65 1.65 0 001-1.51V3a2 2 0 014 0v.09a1.65 1.65 0 001 1.51 1.65 1.65 0 001.82-.33l.06-.06a2 2 0 112.83 2.83l-.06.06a1.65 1.65 0 00-.33 1.82V9a1.65 1.65 0 001.51 1H21a2 2 0 010 4h-.09a1.65 1.65 0 00-1.51 1z" />
            </svg>
          </button>
        </div>
        <div className="flex items-center gap-3">
          {items.length > 0 && (
            <span style={{ fontSize: "0.72rem", color: "var(--text-faint)" }}>
              {items.length} 件 (表示 {filtered.length})
              {selection.length > 1 && (
                <span style={{ color: "var(--accent)", fontWeight: 600, marginLeft: "6px" }}>{selection.length} 件選択中</span>
              )}
            </span>
          )}
          {analyzing && (
            <span
              className="flex items-center gap-1.5"
              style={{ fontSize: "0.72rem", color: "var(--accent)", fontWeight: 600 }}
            >
              <span className="spinner" />
              分析中...
            </span>
          )}
          {onReanalyzeGroup && selectedGroupId !== null && (
            <button
              onClick={() => onReanalyzeGroup(selectedGroupId)}
              disabled={groupAnalyzing || analyzing}
              className="btn-secondary flex items-center gap-1.5"
              style={{ fontSize: "0.76rem", padding: "5px 14px" }}
              title="選択中の台詞が属するグループ（文脈単位）だけを再評価します。手動で確定した感情ラベルは、しきい値ベースの疑似スコアで確定表示されます（LLMではその確定感情を手がかりに前後の精度も高めます）。"
            >
              {groupAnalyzing && <span className="spinner" />}
              グループ再評価
            </button>
          )}
          {onReanalyze && (
            <button
              onClick={onReanalyze}
              disabled={analyzing || groupAnalyzing}
              className="btn-secondary"
              style={{ fontSize: "0.76rem", padding: "5px 14px" }}
            >
              再分析
            </button>
          )}
        </div>
      </div>

      {items.length > 0 && (
        <input
          type="text"
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
          placeholder="台詞・キャラ名で検索..."
          className="input-field w-full mb-3"
          style={{ fontSize: "0.8125rem" }}
        />
      )}

      <div className="space-y-0 overflow-y-auto" style={{ maxHeight: "300px" }}>
        {filtered.map((item) => {
          const showGroupDivider =
            item.group_id !== undefined &&
            item.group_id !== null &&
            lastGroupId !== undefined &&
            item.group_id !== lastGroupId;
          lastGroupId = item.group_id;

          const groupColor =
            item.group_id !== undefined && item.group_id !== null
              ? GROUP_COLORS[item.group_id % GROUP_COLORS.length]
              : "transparent";

          const isPrimary = selectedVoiceIndex === item.voiceIndex;
          const isSelected = isPrimary || selectionSet.has(item.voiceIndex);
          // YMM4 プラグイン版のみ: 主選択の行に「タイムラインへ送る」アイコンを重ねて表示。
          const showSend = inPlugin && isPrimary;

          return (
            <div key={item.voiceIndex}>
              {showGroupDivider && <div className="group-divider" />}
              <div
                onClick={(e) => handleRowClick(e, item.voiceIndex)}
                onMouseDown={(e) => {
                  if (e.shiftKey) e.preventDefault(); // Shift 範囲選択で文字が選択されないように
                }}
                className="flex items-center gap-3 cursor-pointer transition-all duration-100"
                style={{
                  position: "relative",
                  padding: showSend ? "7px 44px 7px 11px" : "7px 11px",
                  borderRadius: "7px",
                  fontSize: "0.85rem",
                  borderLeft: `3px solid ${groupColor}`,
                  background: isSelected ? "var(--accent-soft)" : "transparent",
                  boxShadow: isSelected ? "inset 0 0 0 1px var(--accent-ring)" : "none",
                }}
                onMouseEnter={(e) => {
                  if (!isSelected) (e.currentTarget as HTMLElement).style.background = "var(--bg-surface)";
                }}
                onMouseLeave={(e) => {
                  if (!isSelected) (e.currentTarget as HTMLElement).style.background = "transparent";
                }}
              >
                <span className="mono-text flex-shrink-0 text-right" style={{ width: "64px", fontSize: "0.68rem", color: "var(--text-faint)" }}>
                  {frameToTime(item.frame, fps)}
                </span>
                <span className="flex-shrink-0 truncate" style={{ width: "60px", fontSize: "0.8rem", color: "var(--accent)", fontWeight: 600 }}>
                  {item.character_name.split("_")[0]}
                </span>
                <span
                  className="flex-1 truncate"
                  style={{ color: "var(--text-primary)", minWidth: 0, whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}
                  title={item.serif}
                >
                  {item.serif}
                </span>
                <div className="flex gap-1 flex-shrink-0 items-center">
                  {Object.entries(item.emotion)
                    .filter(([, score]) => score >= 0.3)
                    .sort(([, a], [, b]) => b - a)
                    .slice(0, 3)
                    .map(([emotion, score]) => (
                      <span
                        key={emotion}
                        className={`badge ${EMOTION_BADGE_CLASS[emotion] || "badge-default"}`}
                        title={`${emotion}: ${(score * 100).toFixed(0)}%`}
                      >
                        {EMOTION_LABELS[emotion] || emotion}
                        <span style={{ opacity: 0.75, marginLeft: "3px", fontFamily: "var(--font-mono)", fontSize: "0.58rem" }}>
                          {(score * 100).toFixed(0)}
                        </span>
                      </span>
                    ))}
                  {Object.entries(item.emotion).every(([, s]) => s < 0.3) && (
                    <span className="badge badge-default">通常</span>
                  )}
                  {item.gradient?.type === "sudden" && (
                    <span className="badge badge-sudden" title="急激な感情変化">急変</span>
                  )}
                  {item.gradient?.type === "gradual" && (
                    <span className="badge badge-gradual" title="徐々に変化">徐々</span>
                  )}
                  {item.resolution?.source === "override" && (
                    <span
                      className="badge"
                      style={{ background: "#d2683a16", color: "var(--gradient-sudden)", border: "1px solid #d2683a40" }}
                      title={`個別設定: ${item.resolution.preset_name}`}
                    >
                      個別
                    </span>
                  )}
                </div>
                {showSend && (
                  <button
                    type="button"
                    onClick={(e) => {
                      e.stopPropagation();
                      void sendSelection();
                    }}
                    disabled={sending || analyzing}
                    title={`選択中の ${selection.length} 台詞の表情を YMM4 のタイムラインに送る（Ctrl・Shift+クリックで複数選択）`}
                    className="flex items-center justify-center animate-fadeIn"
                    style={{
                      position: "absolute", right: "8px", top: "50%", transform: "translateY(-50%)",
                      height: "26px", minWidth: "26px", padding: selection.length > 1 ? "0 7px" : 0, gap: "3px",
                      borderRadius: "13px", border: "none", cursor: sending ? "wait" : "pointer",
                      background: "var(--accent)", color: "#fff", boxShadow: "0 2px 8px #1f8a8240",
                      opacity: sending ? 0.6 : 1, fontSize: "0.7rem", fontWeight: 700,
                    }}
                  >
                    {sending ? (
                      <span className="spinner" />
                    ) : (
                      <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round">
                        <path d="M4 12h12M12 6l6 6-6 6" />
                        <path d="M20 4v16" />
                      </svg>
                    )}
                    {selection.length > 1 && !sending && <span>{selection.length}</span>}
                  </button>
                )}
              </div>
            </div>
          );
        })}
        {items.length === 0 && (
          <div className="text-center" style={{ padding: "32px 0", color: "var(--text-faint)", fontSize: "0.85rem" }}>
            プロジェクトを読み込むと感情分析が自動実行されます
          </div>
        )}
      </div>
      {sendMsg && (
        <p
          className="animate-fadeIn"
          style={{ marginTop: "8px", fontSize: "0.76rem", color: sendMsg.ok ? "var(--text-secondary)" : "var(--em-anger)" }}
        >
          {sendMsg.text}
        </p>
      )}
    </div>
  );
}
