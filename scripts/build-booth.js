// SPDX-License-Identifier: AGPL-3.0-or-later
/**
 * Booth 配布用の zip（アプリ版インストーラー＋プラグイン版 .ymme）を作る。
 * 先に npm run build（インストーラー）と npm run build:plugin（.ymme）を実行しておくこと。
 *
 * 出力: dist/YMM4EmotionMakerKIT-v<version>.zip
 *   YMM4EmotionMakerKIT-v<version>/
 *     README.txt
 *     1_アプリ版/YMM4 EmotionMaker KIT Setup <version>.exe
 *     2_プラグイン版/YMM4EmotionMakerKIT-Plugin-v<version>.ymme
 *     LICENSE / THIRD-PARTY-LICENSES.md
 */
const { spawnSync } = require("child_process");
const fs = require("fs");
const path = require("path");

const ROOT = path.resolve(__dirname, "..");
const DIST = path.join(ROOT, "dist");
const version = require(path.join(ROOT, "package.json")).version;

function fail(msg) {
  console.error("[build-booth] " + msg);
  process.exit(1);
}

const installer = path.join(DIST, `YMM4 EmotionMaker KIT Setup ${version}.exe`);
const ymme = path.join(DIST, `YMM4EmotionMakerKIT-Plugin-v${version}.ymme`);
if (!fs.existsSync(installer)) fail(`インストーラーがありません（npm run build）: ${installer}`);
if (!fs.existsSync(ymme)) fail(`プラグインがありません（npm run build:plugin）: ${ymme}`);

const name = `YMM4EmotionMakerKIT-v${version}`;
const stageRoot = path.join(DIST, "booth");
const stage = path.join(stageRoot, name);
fs.rmSync(stageRoot, { recursive: true, force: true });
fs.mkdirSync(path.join(stage, "1_アプリ版"), { recursive: true });
fs.mkdirSync(path.join(stage, "2_プラグイン版"), { recursive: true });

fs.copyFileSync(installer, path.join(stage, "1_アプリ版", path.basename(installer)));
fs.copyFileSync(ymme, path.join(stage, "2_プラグイン版", path.basename(ymme)));
for (const f of ["LICENSE", "THIRD-PARTY-LICENSES.md"]) {
  fs.copyFileSync(path.join(ROOT, f), path.join(stage, f));
}
// メモ帳等で確実に UTF-8 と判定されるよう BOM 付き・CRLF で書く。
const readme = fs.readFileSync(path.join(__dirname, "README-booth.txt"), "utf8")
  .replace(/\{\{VERSION\}\}/g, version)
  .replace(/\r?\n/g, "\r\n");
fs.writeFileSync(path.join(stage, "README.txt"), "﻿" + readme, "utf8");

const zip = path.join(DIST, `${name}.zip`);
fs.rmSync(zip, { force: true });
// Windows 標準の PowerShell で zip 化する（日本語のフォルダ名を UTF-8 で格納する）。
const ps = spawnSync("powershell", [
  "-NoProfile", "-NonInteractive", "-Command",
  `Compress-Archive -LiteralPath '${stage.replace(/'/g, "''")}' -DestinationPath '${zip.replace(/'/g, "''")}' -CompressionLevel Optimal`,
], { stdio: "inherit" });
if (ps.error || ps.status !== 0) fail("zip の作成に失敗しました。");

console.log(`[build-booth] ${path.relative(ROOT, zip)} を作成しました。`);
