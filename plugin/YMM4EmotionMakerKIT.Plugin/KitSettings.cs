// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace Ymm4EmotionMakerKit.Plugin;

/// <summary>
/// プラグイン設定（%LOCALAPPDATA%\YMM4EmotionMakerKIT\plugin-settings.json）。
/// 試作段階ではバックエンド・UI の場所をここで指定する。未作成なら既定値で自動生成する。
/// </summary>
internal sealed class KitSettings
{
    /// <summary>PyInstaller 版バックエンド（ymm4-backend.exe）。存在すればこちらを優先。</summary>
    public string BackendExe { get; set; } = "";

    /// <summary>開発モード: Python 実行ファイルと backend フォルダ（uvicorn で起動）。</summary>
    public string PythonExe { get; set; } = "python";
    public string BackendDir { get; set; } = "";

    /// <summary>Next.js の静的書き出し（frontend/out）。</summary>
    public string FrontendDir { get; set; } = "";

    /// <summary>設定・学習データの保存先。空なら Electron 版と共有（%APPDATA%\ymm4-emotion-maker-kit\data）。</summary>
    public string DataDir { get; set; } = "";

    /// <summary>true なら WebView2 の開発者ツール（F12）を有効化。</summary>
    public bool DevTools { get; set; } = true;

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

    public string ResolveDataDir()
    {
        if (!string.IsNullOrWhiteSpace(DataDir)) return DataDir;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "ymm4-emotion-maker-kit", "data");
    }
}
