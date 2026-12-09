// SPDX-License-Identifier: AGPL-3.0-or-later
/**
 * YMM4 プラグイン版の配布パッケージ（zip）を作る。
 *
 *   npm run build:plugin            （frontend をビルドしてから実行される）
 *   YMM4 の場所は環境変数 YMM4_DIR または --ymm4 <dir> で指定（参照 DLL の取得に使う）。
 *
 * 出力: dist/YMM4EmotionMakerKIT-Plugin-v<version>.zip（手動インストール用）
 *       dist/YMM4EmotionMakerKIT-Plugin-v<version>.ymme（YMM4 のプラグインパッケージ。中身は同じ zip）
 *   YMM4EmotionMakerKIT/
 *     YMM4EmotionMakerKIT.Plugin.dll
 *     frontend/            （frontend/out の静的書き出し）
 *     README.txt / LICENSE / THIRD-PARTY-LICENSES.md
 * 分析エンジンは同梱せず、インストール済みのアプリ版のものを使う。
 */
const { spawnSync } = require("child_process");
const fs = require("fs");
const path = require("path");

const ROOT = path.resolve(__dirname, "..");
const PROJECT_DIR = path.join(ROOT, "plugin", "YMM4EmotionMakerKIT.Plugin");
const FRONTEND_OUT = path.join(ROOT, "frontend", "out");
const DIST = path.join(ROOT, "dist");
const PLUGIN_NAME = "YMM4EmotionMakerKIT";

function fail(msg) {
  console.error("[build-plugin] " + msg);
  process.exit(1);
}

function run(cmd, args, opts = {}) {
  const r = spawnSync(cmd, args, { stdio: "inherit", ...opts });
  if (r.error) fail(`${cmd} を起動できませんでした: ${r.error.message}`);
  if (r.status !== 0) fail(`${cmd} が失敗しました（終了コード ${r.status}）`);
}

const argIdx = process.argv.indexOf("--ymm4");
const ymm4Dir = argIdx >= 0 ? process.argv[argIdx + 1] : process.env.YMM4_DIR;
if (!ymm4Dir || !fs.existsSync(path.join(ymm4Dir, "YukkuriMovieMaker.Plugin.dll"))) {
  fail("YMM4 のフォルダを環境変数 YMM4_DIR または --ymm4 <dir> で指定してください（YukkuriMovieMaker.Plugin.dll があるフォルダ）。");
}
if (!fs.existsSync(path.join(FRONTEND_OUT, "index.html"))) {
  fail("frontend/out がありません。先に npm run build:frontend を実行してください。");
}

const version = require(path.join(ROOT, "package.json")).version;

// 配布ビルド: ビルド環境のパス（リポジトリの場所・PDB パス）は DLL に埋め込まない。
run("dotnet", [
  "build", PROJECT_DIR, "-c", "Release", "--no-incremental",
  `-p:Ymm4Directory=${ymm4Dir}`,
  "-p:EmbedRepoRoot=false",
  "-p:DebugType=none",
  `-p:Version=${version}`,
]);

const dll = path.join(PROJECT_DIR, "bin", "Release", "net11.0-windows", "YMM4EmotionMakerKIT.Plugin.dll");
if (!fs.existsSync(dll)) fail(`ビルド成果物が見つかりません: ${dll}`);

const stageRoot = path.join(DIST, "plugin");
const stage = path.join(stageRoot, PLUGIN_NAME);
fs.rmSync(stageRoot, { recursive: true, force: true });
fs.mkdirSync(stage, { recursive: true });

fs.copyFileSync(dll, path.join(stage, path.basename(dll)));
fs.cpSync(FRONTEND_OUT, path.join(stage, "frontend"), { recursive: true });
for (const f of ["LICENSE", "THIRD-PARTY-LICENSES.md"]) {
  fs.copyFileSync(path.join(ROOT, f), path.join(stage, f));
}
fs.copyFileSync(path.join(PROJECT_DIR, "README.txt"), path.join(stage, "README.txt"));

const zip = path.join(DIST, `${PLUGIN_NAME}-Plugin-v${version}.zip`);
fs.rmSync(zip, { force: true });
// Windows 10 以降に標準搭載の bsdtar で zip を作る（-a: 拡張子から形式を判定）。
// Git Bash 等では PATH 上の tar が GNU tar（zip 非対応）になるため、System32 のものを明示する。
const bsdtar = path.join(process.env.SystemRoot || "C:\\Windows", "System32", "tar.exe");
run(fs.existsSync(bsdtar) ? bsdtar : "tar", ["-a", "-c", "-f", path.relative(stageRoot, zip), PLUGIN_NAME], { cwd: stageRoot });

// .ymme は「プラグインフォルダを最上位に置いた zip」。YMM4 で開くとインストールされ、
// GitHub Releases に添付するとプラグインポータルの更新でも使われる。
const ymme = zip.replace(/\.zip$/, ".ymme");
fs.copyFileSync(zip, ymme);

console.log(`[build-plugin] ${path.relative(ROOT, zip)} / ${path.basename(ymme)} を作成しました。`);
