// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.Win32;

namespace Ymm4EmotionMakerKit.Plugin;

/// <summary>
/// プラグイン設定（%LOCALAPPDATA%\YMM4EmotionMakerKIT\plugin-settings.json）。
/// 通常は空のままでよい（UI はプラグイン同梱、分析エンジンはインストール済みのアプリ版を自動検出）。
/// 自動検出できない場合や開発時に、ここで場所を上書きする。未作成なら既定値で自動生成する。
/// </summary>
internal sealed class KitSettings
{
    /// <summary>PyInstaller 版バックエンド（ymm4-backend.exe）。空ならアプリ版のものを自動検出。</summary>
    public string BackendExe { get; set; } = "";

    /// <summary>開発モード: Python 実行ファイルと backend フォルダ（uvicorn で起動）。</summary>
    public string PythonExe { get; set; } = "python";
    public string BackendDir { get; set; } = "";

    /// <summary>Next.js の静的書き出し（frontend/out）。空ならプラグイン同梱の frontend フォルダ。</summary>
    public string FrontendDir { get; set; } = "";

    /// <summary>設定・学習データの保存先。空なら Electron 版と共有（%APPDATA%\ymm4-emotion-maker-kit\data）。</summary>
    public string DataDir { get; set; } = "";

    /// <summary>true なら WebView2 の開発者ツール（F12）を有効化。</summary>
    public bool DevTools { get; set; } = false;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// 設定ファイルの場所。YMM4 の plugin フォルダ内はプラグイン更新や YMM4 側の処理で
    /// 置き換わる可能性があるため、ユーザー領域（%LOCALAPPDATA%\YMM4EmotionMakerKIT）に置く。
    /// </summary>
    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "YMM4EmotionMakerKIT", "plugin-settings.json");

    /// <summary>設定を読む。無ければ既定値で作成。読めない場合は上書きせず例外で理由を返す。</summary>
    public static KitSettings Load()
    {
        if (File.Exists(SettingsPath))
        {
            try
            {
                return JsonSerializer.Deserialize<KitSettings>(File.ReadAllText(SettingsPath), JsonOptions)
                       ?? throw new JsonException("空の設定ファイルです。");
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"設定ファイルを読み込めませんでした。\n{SettingsPath}\n{e.Message}", e);
            }
        }
        var created = new KitSettings();
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(created, JsonOptions));
        return created;
    }

    /// <summary>
    /// 未設定の項目を、ビルド時に埋め込んだリポジトリの場所から補う（開発用）。
    /// リポジトリが存在しない環境（配布先）では何もしない。
    /// </summary>
    public KitSettings WithDevFallbacks()
    {
        var root = typeof(KitSettings).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "KitRepoRoot")?.Value;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return this;
        if (string.IsNullOrWhiteSpace(BackendExe) && string.IsNullOrWhiteSpace(BackendDir))
        {
            var backend = Path.Combine(root, "backend");
            if (Directory.Exists(Path.Combine(backend, "app"))) BackendDir = backend;
        }
        if (string.IsNullOrWhiteSpace(FrontendDir))
        {
            var outDir = Path.Combine(root, "frontend", "out");
            if (File.Exists(Path.Combine(outDir, "index.html"))) FrontendDir = outDir;
        }
        return this;
    }

    /// <summary>
    /// 実行時の場所を確定する。優先順: 設定ファイル ＞ 開発用リポジトリ ＞ 配布時の既定
    /// （UI: プラグインフォルダ内の frontend、分析エンジン: インストール済みのアプリ版）。
    /// </summary>
    public KitSettings Resolve()
    {
        WithDevFallbacks();
        if (string.IsNullOrWhiteSpace(FrontendDir))
        {
            var pluginDir = Path.GetDirectoryName(typeof(KitSettings).Assembly.Location) ?? "";
            var bundled = Path.Combine(pluginDir, "frontend");
            if (File.Exists(Path.Combine(bundled, "index.html"))) FrontendDir = bundled;
        }
        if (string.IsNullOrWhiteSpace(BackendExe) && string.IsNullOrWhiteSpace(BackendDir))
            BackendExe = FindInstalledAppBackend() ?? "";
        return this;
    }

    private const string AppDisplayName = "YMM4 EmotionMaker KIT";

    /// <summary>
    /// インストール済みのアプリ版（Electron / NSIS）の分析エンジンを探す。
    /// アンインストール情報の InstallLocation → 既定のインストール先（ユーザー単位）の順。
    /// </summary>
    private static string? FindInstalledAppBackend()
    {
        var candidates = new List<string>();
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var root = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (root is null) continue;
                foreach (var name in root.GetSubKeyNames())
                {
                    using var key = root.OpenSubKey(name);
                    if (key?.GetValue("DisplayName") is string dn
                        && dn.StartsWith(AppDisplayName, StringComparison.OrdinalIgnoreCase)
                        && key.GetValue("InstallLocation") is string loc
                        && !string.IsNullOrWhiteSpace(loc))
                        candidates.Add(loc.Trim('"'));
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // 読めないハイブは無視して次へ
            }
        }
        candidates.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppDisplayName));

        foreach (var dir in candidates)
        {
            var exe = Path.Combine(dir, "resources", "backend-dist", "ymm4-backend.exe");
            if (File.Exists(exe)) return exe;
        }
        return null;
    }

    public string ResolveDataDir()
    {
        if (!string.IsNullOrWhiteSpace(DataDir)) return DataDir;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "ymm4-emotion-maker-kit", "data");
    }
}
