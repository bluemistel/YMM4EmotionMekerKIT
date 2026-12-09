// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Update;

namespace Ymm4EmotionMakerKit.Plugin;

[PluginDetails(AuthorName = "EmotionMaker KIT")]
public sealed class KitPlugin : IToolPlugin
{
    public string Name => "EmotionMaker KIT";
    public Type ViewModelType => typeof(KitViewModel);
    public Type ViewType => typeof(KitView);
    public bool AllowMultipleInstances => false;

    // プラグインポータルの更新チェック。GitHub Releases の最新タグ（v1.1.0 等）と、
    // csproj の <Version> を比較する。アプリ版と同じリポジトリ・同じバージョン番号で運用する。
    // IPlugin.Updater は YMM4 側で Beta API 扱い（CS0618）のため警告を抑制する。
#pragma warning disable CS0618
    public IPluginUpdater? Updater { get; } =
        new GitHubReleasesPluginUpdater<KitPlugin>("bluemistel", "YMM4EmotionMekerKIT");
#pragma warning restore CS0618
}

/// <summary>YMM4 が開いているタイムライン情報を受け取る（ITimelineToolViewModel）。</summary>
public sealed class KitViewModel : ITimelineToolViewModel
{
    public TimelineToolInfo? Info { get; private set; }
    public void SetTimelineToolInfo(TimelineToolInfo info) => Info = info;
}

/// <summary>
/// 既存の Next.js UI（frontend/out）を WebView2 で表示するビュー。
/// Electron の preload が公開していた window.electronAPI を同名で差し込み、
/// ファイルダイアログ等は C# 側で実装する（UI 側コードは変更不要）。
/// </summary>
public sealed class KitView : UserControl
{
    private const string VirtualHost = "emotionmaker-kit.example";
    private readonly WebView2 _web = new();
    private readonly TextBlock _status = new()
    {
        Margin = new Thickness(16),
        TextWrapping = TextWrapping.Wrap,
        Foreground = Brushes.Gray,
        Text = "EmotionMaker KIT を起動しています…（初回は感情分析モデルの読み込みに時間がかかります）",
    };
    private KitSettings _settings = new();
    private int _port;
    private Task? _init;

    public KitView()
    {
        MinWidth = 960;
        MinHeight = 640;
        var grid = new Grid();
        grid.Children.Add(_web);
        grid.Children.Add(_status);
        _web.Visibility = Visibility.Hidden;
        Content = grid;
        // Loaded はドッキングの付け替え等で複数回発生する。WebView2 は同じコントロールを
        // 別の環境で再初期化できない（"already initialized with a different
        // CoreWebView2Environment"）ため、初期化は最初の 1 回だけ行う。
        Loaded += async (_, _) => await (_init ??= InitializeAsync());
    }

    private async Task InitializeAsync()
    {
        try
        {
            _settings = KitSettings.Load().Resolve();
            var frontendDir = _settings.FrontendDir;
            if (string.IsNullOrWhiteSpace(frontendDir) || !File.Exists(Path.Combine(frontendDir, "index.html")))
                throw new InvalidOperationException(
                    "画面ファイル（frontend フォルダ）が見つかりません。プラグインを入れ直してください。\n" +
                    $"（開発時は {KitSettings.SettingsPath} の FrontendDir で frontend/out を指定できます）");

            int port = _port = await BackendHost.EnsureStartedAsync(_settings);

            // YMM4 本体の WebView2 と設定が衝突しないよう、専用のユーザーデータフォルダを使う。
            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "YMM4EmotionMakerKIT", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = _settings.DevTools;
            core.Settings.IsStatusBarEnabled = false;
            core.SetVirtualHostNameToFolderMapping(VirtualHost, frontendDir, CoreWebView2HostResourceAccessKind.Allow);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(BridgeScript(port));
            core.WebMessageReceived += OnWebMessage;
            core.NewWindowRequested += (_, e) =>
            {
                // target=_blank 等は既定ブラウザで開く（WebView2 の新規ウィンドウは作らない）。
                e.Handled = true;
                OpenExternal(e.Uri);
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess)
                {
                    _status.Visibility = Visibility.Collapsed;
                    _web.Visibility = Visibility.Visible;
                }
                else
                {
                    _status.Text = $"UI の読み込みに失敗しました（{e.WebErrorStatus}）。";
                }
            };
            core.Navigate($"https://{VirtualHost}/index.html");
        }
        catch (Exception e)
        {
            _status.Foreground = Brushes.IndianRed;
            _status.Text = "EmotionMaker KIT を起動できませんでした。\n\n" + e.Message;
        }
    }

    private static string BridgeScript(int port) => $$"""
        (() => {
          const pending = new Map();
          let seq = 0;
          window.chrome.webview.addEventListener("message", (e) => {
            const m = e.data;
            const p = m && pending.get(m.id);
            if (!p) return;
            pending.delete(m.id);
            if (m.error) p.reject(new Error(m.error)); else p.resolve(m.result ?? null);
          });
          const call = (method, ...args) => new Promise((resolve, reject) => {
            const id = ++seq;
            pending.set(id, { resolve, reject });
            window.chrome.webview.postMessage({ id, method, args });
          });
          window.__API_PORT__ = {{port}};
          window.electronAPI = {
            isElectron: true,
            isYmm4Plugin: true,
            getApiPort: () => Promise.resolve({{port}}),
            openYmmpDialog: () => call("openYmmpDialog"),
            saveYmmpDialog: (p) => call("saveYmmpDialog", p ?? null),
            saveWorkstateDialog: (p) => call("saveWorkstateDialog", p ?? null),
            openWorkstateDialog: () => call("openWorkstateDialog"),
            openExeDialog: () => call("openExeDialog"),
            openExternal: (url) => call("openExternal", url),
            getAppVersion: () => call("getAppVersion"),
            // YMM4 プラグイン専用: 開いているタイムラインの読み込み／表情の直接反映。
            ymm4LoadLive: () => call("ymm4LoadLive"),
            ymm4Apply: () => call("ymm4Apply"),
            ymm4ApplySelection: (indices) => call("ymm4ApplySelection", indices),
            // WebView2 ではドロップしたファイルの絶対パスを同期取得できない（試作では未対応）。
            getPathForFile: () => "",
          };
        })();
        """;

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        int id = 0;
        try
        {
            var msg = JsonNode.Parse(e.WebMessageAsJson)!;
            id = msg["id"]!.GetValue<int>();
            var method = msg["method"]!.GetValue<string>();
            var args = msg["args"] as JsonArray ?? [];
            string? Arg0() => args.Count > 0 ? args[0]?.GetValue<string>() : null;

            object? result = method switch
            {
                "openYmmpDialog" => OpenFile("YMM4 プロジェクトを開く", "YMM4 Project (*.ymmp)|*.ymmp"),
                "saveYmmpDialog" => SaveFile("名前を付けて書き出し", "YMM4 Project (*.ymmp)|*.ymmp", ".ymmp", Arg0()),
                "saveWorkstateDialog" => SaveFile("作業状態を保存", "EmotionMaker 作業状態 (*.ymmemo)|*.ymmemo", ".ymmemo", Arg0()),
                "openWorkstateDialog" => OpenFile("作業状態を読み込む", "EmotionMaker 作業状態 (*.ymmemo)|*.ymmemo"),
                "openExeDialog" => OpenFile("YukkuriMovieMaker.exe を選択", "実行ファイル (*.exe)|*.exe|すべてのファイル (*.*)|*.*"),
                "openExternal" => OpenExternal(Arg0()),
                "getAppVersion" => PluginVersion(),
                "ymm4LoadLive" => LiveTimeline.ExportProject(TimelineInfo),
                "ymm4Apply" => await LiveTimeline.ApplyFaceItemsAsync(TimelineInfo, _port),
                "ymm4ApplySelection" => await LiveTimeline.ApplyFaceItemsAsync(TimelineInfo, _port,
                    (args.Count > 0 ? args[0] as JsonArray : null)?.Select(n => n!.GetValue<int>()).ToList()
                    ?? throw new InvalidOperationException("送る台詞が指定されていません。")),
                _ => throw new InvalidOperationException($"Unknown method: {method}"),
            };
            Reply(new JsonObject { ["id"] = id, ["result"] = result as JsonNode ?? JsonValue.Create(result) });
        }
        catch (Exception ex)
        {
            Reply(new JsonObject { ["id"] = id, ["error"] = ex.Message });
        }
    }

    private void Reply(JsonObject payload) =>
        _web.CoreWebView2?.PostWebMessageAsJson(payload.ToJsonString());

    private Window? Owner => Window.GetWindow(this);

    private TimelineToolInfo? TimelineInfo => (DataContext as KitViewModel)?.Info;

    private string? OpenFile(string title, string filter)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    }

    private string? SaveFile(string title, string filter, string ext, string? defaultPath)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, DefaultExt = ext, AddExtension = true };
        if (!string.IsNullOrWhiteSpace(defaultPath))
        {
            var dir = Path.GetDirectoryName(defaultPath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
            dlg.FileName = Path.GetFileName(defaultPath);
        }
        if (dlg.ShowDialog(Owner) != true) return null;
        var fp = dlg.FileName;
        return fp.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? fp : fp + ext;
    }

    private static bool OpenExternal(string? url)
    {
        if (url is null || !(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                             || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            return false;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        return true;
    }

    private static string PluginVersion() =>
        typeof(KitPlugin).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? "0.0.0";
}
