"use client";
// SPDX-License-Identifier: AGPL-3.0-or-later

import { useEffect, useState } from "react";
import { api, pickSavePath, isYmm4Plugin, ymm4Apply, type Ymm4ApplyResult } from "@/lib/api";

interface Props {
  projectPath: string;
  hasAnalysis: boolean;
}

/** Force a path to end with .ymmp (append if missing, replace other ext). */
function ensureYmmp(p: string): string {
  const t = p.trim();
  if (!t) return t;
  if (/\.ymmp$/i.test(t)) return t;
  if (/\.[^\\/.]+$/.test(t)) return t.replace(/\.[^\\/.]+$/, ".ymmp");
  return t + ".ymmp";
}

/** 書き出しダイアログ。ヘッダーの「書き出し実行」ボタンが dispatch する
 *  window イベント "open-execute" で開く（設定モーダルと同方式）。書き出しの
 *  流れ（出力先設定→生成・書き出し）は従来と同じ。 */
export default function ExecuteModal({ projectPath, hasAnalysis }: Props) {
  const defaultOutput = projectPath ? projectPath.replace(/\.ymmp$/i, "") + "_emotion.ymmp" : "";

  const [open, setOpen] = useState(false);
  const [outputPath, setOutputPath] = useState(defaultOutput);
  const [backup, setBackup] = useState(true);
  const [executing, setExecuting] = useState(false);
  const [result, setResult] = useState<{ status: string; output_path: string; face_items_count: number; scene_count?: number } | null>(null);
  const [error, setError] = useState("");
  const [applying, setApplying] = useState(false);
  const [applyResult, setApplyResult] = useState<Ymm4ApplyResult | null>(null);

  useEffect(() => {
    setOutputPath(defaultOutput);
  }, [defaultOutput]);

  useEffect(() => {
    function onOpen() {
      setResult(null);
      setApplyResult(null);
      setError("");
      setOutputPath(defaultOutput);
      setOpen(true);
    }
    window.addEventListener("open-execute", onOpen);
    return () => window.removeEventListener("open-execute", onOpen);
  }, [defaultOutput]);

  async function handleBrowse() {
    const picked = await pickSavePath(outputPath || defaultOutput);
    if (picked) setOutputPath(ensureYmmp(picked));
  }

  async function handleExecute() {
    setExecuting(true);
    setError("");
    setResult(null);
    try {
      const target = ensureYmmp(outputPath || defaultOutput);
      const res = await api.execute(0, target || undefined, backup);
      setResult(res);
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setExecuting(false);
    }
  }

  async function handleApplyToYmm4() {
    setApplying(true);
    setError("");
    setApplyResult(null);
    try {
      setApplyResult(await ymm4Apply());
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setApplying(false);
    }
  }

  if (!open) return null;
  // モーダルはクライアントでのみ開くため、ここでの判定はプリレンダーと食い違わない。
  const inPlugin = isYmm4Plugin();

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center p-6"
      style={{ background: "#000000b0", backdropFilter: "blur(8px)" }}
      onClick={(e) => e.target === e.currentTarget && setOpen(false)}
    >
      <div className="panel w-full max-w-xl p-7 animate-fadeIn" style={{ background: "var(--bg-panel)" }}>
        <div className="flex justify-between items-center mb-5">
          <h2 className="display-text" style={{ fontFamily: "var(--font-display)", fontSize: "1.1rem", fontWeight: 600, color: "var(--accent)" }}>
            書き出し実行
          </h2>
          <button onClick={() => setOpen(false)} className="btn-ghost" style={{ fontSize: "1.25rem", color: "var(--text-muted)" }}>
            &times;
          </button>
        </div>

        <div className="space-y-3">
          {inPlugin && (
            <div style={{ border: "1px solid var(--border-dim)", borderRadius: "8px", padding: "14px", marginBottom: "8px" }}>
              <p style={{ fontSize: "0.875rem", fontWeight: 700, color: "var(--text-primary)", marginBottom: "4px" }}>YMM4 に直接反映</p>
              <p style={{ fontSize: "0.72rem", color: "var(--text-faint)", marginBottom: "10px" }}>
                開いているタイムラインに表情アイテムを追加します（対象キャラの既存の表情アイテムは置き換え）。YMM4 の Ctrl+Z で1回で元に戻せます。
                「YMM4 の編集中タイムラインを読み込む」で読み込んだ場合のみ使えます。
              </p>
              <button
                onClick={handleApplyToYmm4}
                disabled={applying || executing || !hasAnalysis}
                className="btn-primary w-full"
                style={{ opacity: applying ? 0.5 : 1 }}
              >
                {applying ? "反映中..." : !hasAnalysis ? "先に感情分析を実行してください" : "YMM4 のタイムラインに反映"}
              </button>
              {applyResult && (
                <div className="animate-fadeIn" style={{ marginTop: "10px", fontSize: "0.8125rem", color: "var(--text-secondary)" }}>
                  <p style={{ color: "var(--em-happiness)", fontWeight: 700 }}>反映しました</p>
                  <p>
                    追加: <span className="mono-text" style={{ color: "var(--accent)", fontWeight: 700 }}>{applyResult.added}</span> / {applyResult.face_items_count} 件
                    （置き換えた既存アイテム: {applyResult.removed} 件）
                  </p>
                  {applyResult.failures.length > 0 && (
                    <ul style={{ color: "var(--em-anger)", marginTop: "4px", paddingLeft: "1.2em", listStyle: "disc" }}>
                      {applyResult.failures.slice(0, 10).map((f, i) => <li key={i}>{f}</li>)}
                      {applyResult.failures.length > 10 && <li>ほか {applyResult.failures.length - 10} 件</li>}
                    </ul>
                  )}
                </div>
              )}
            </div>
          )}

          <div>
            <label className="label-text" style={{ display: "block", marginBottom: "4px" }}>出力ファイルパス</label>
            <div className="flex gap-2">
              <input
                type="text"
                value={outputPath}
                onChange={(e) => setOutputPath(e.target.value)}
                onBlur={() => outputPath.trim() && setOutputPath(ensureYmmp(outputPath))}
                placeholder={defaultOutput || "出力先パスを入力..."}
                className="input-field flex-1"
              />
              <button onClick={handleBrowse} className="btn-secondary" style={{ fontSize: "0.78rem", padding: "5px 12px", whiteSpace: "nowrap" }}>
                名前を付けて保存…
              </button>
            </div>
            <p style={{ fontSize: "0.72rem", color: "var(--text-faint)", marginTop: "4px" }}>
              既定は読み込んだプロジェクトと同じ場所に「_emotion」を付けた名前です。拡張子は常に <span className="mono-text">.ymmp</span> で出力されます。
            </p>
          </div>

          <label className="flex items-center gap-2 cursor-pointer" style={{ fontSize: "0.875rem" }}>
            <input type="checkbox" checked={backup} onChange={(e) => setBackup(e.target.checked)} className="checkbox-custom" />
            <span style={{ color: "var(--text-secondary)" }}>バックアップを作成 (.ymmp.bak)</span>
          </label>

          <p style={{ fontSize: "0.72rem", color: "var(--text-faint)" }}>
            複数シーンのプロジェクトでは、<span style={{ color: "var(--text-muted)" }}>解析済みの全シーン</span>をまとめて1ファイルに書き出します（未分析のシーンは対象外です）。
          </p>

          <button
            onClick={handleExecute}
            disabled={executing || !hasAnalysis}
            className="w-full"
            style={{
              background: hasAnalysis ? "var(--accent)" : "var(--bg-elevated)",
              color: hasAnalysis ? "#ffffff" : "var(--text-faint)",
              fontWeight: 700,
              border: hasAnalysis ? "none" : "1px solid var(--border-dim)",
              borderRadius: "8px",
              padding: "10px 20px",
              fontSize: "0.9rem",
              cursor: hasAnalysis && !executing ? "pointer" : "not-allowed",
              opacity: executing ? 0.5 : 1,
              boxShadow: hasAnalysis ? "0 2px 10px #1f8a8233" : "none",
              transition: "all 0.2s",
              fontFamily: "var(--font-body)",
            }}
          >
            {executing ? "書き出し中..." : !hasAnalysis ? "先に感情分析を実行してください" : "表情アイテムを生成して書き出し"}
          </button>

          {error && <p style={{ color: "var(--em-anger)", fontSize: "0.8125rem" }}>{error}</p>}
          {result && (
            <div className="animate-fadeIn" style={{ background: "var(--em-happiness-bg)", border: "1px solid #48c87830", borderRadius: "8px", padding: "14px", fontSize: "0.875rem" }}>
              <p style={{ color: "var(--em-happiness)", fontWeight: 700 }}>書き出し完了</p>
              <p className="mono-text" style={{ color: "var(--text-secondary)", marginTop: "6px", fontSize: "0.8rem" }}>{result.output_path}</p>
              <p style={{ color: "var(--text-secondary)", marginTop: "2px" }}>
                生成: <span className="mono-text" style={{ color: "var(--accent)", fontWeight: 700 }}>{result.face_items_count}</span> 件
                {result.scene_count != null && result.scene_count > 1 && (
                  <span> / <span className="mono-text" style={{ color: "var(--accent)", fontWeight: 700 }}>{result.scene_count}</span> シーン</span>
                )}
              </p>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
