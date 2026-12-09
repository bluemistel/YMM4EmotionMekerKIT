// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;

namespace Ymm4EmotionMakerKit.Plugin;

/// <summary>
/// Python バックエンドを YMM4 プロセス内で1つだけ起動・管理する。
/// YMM4_PARENT_PID に YMM4 の PID を渡すため、YMM4 が異常終了してもバックエンドは自律終了する。
/// </summary>
internal static class BackendHost
{
    private static readonly object Gate = new();
    private static Task<int>? _starting;
    private static Process? _process;
    private static readonly StringBuilder Log = new();

    public static string RecentLog
    {
        get { lock (Log) return Log.ToString(); }
    }

    /// <summary>起動済みならそのポート、未起動なら起動して準備完了を待つ。</summary>
    public static Task<int> EnsureStartedAsync(KitSettings settings)
    {
        lock (Gate)
        {
            if (_starting is null || _starting.IsFaulted || (_process?.HasExited ?? false))
                _starting = Task.Run(() => StartAsync(settings));
            return _starting;
        }
    }

    private static async Task<int> StartAsync(KitSettings settings)
    {
        int port = FindFreePort();
        var psi = BuildStartInfo(settings, port);
        var dataDir = settings.ResolveDataDir();
        Directory.CreateDirectory(dataDir);
        psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["YMM4_DATA_DIR"] = dataDir;
        psi.Environment["HF_HOME"] = Path.Combine(dataDir, "hf");
        psi.Environment["YMM4_PARENT_PID"] = Environment.ProcessId.ToString();

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => Append(e.Data);
        proc.ErrorDataReceived += (_, e) => Append(e.Data);
        if (!proc.Start())
            throw new InvalidOperationException("バックエンドを起動できませんでした。");
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        _process = proc;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();

        // 初回は BERT モデルの読込で時間がかかるため長めに待つ。
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
                throw new InvalidOperationException($"バックエンドが終了しました（終了コード {proc.ExitCode}）。\n{RecentLog}");
            try
            {
                var res = await http.GetAsync($"http://127.0.0.1:{port}/openapi.json");
                if (res.StatusCode == HttpStatusCode.OK) return port;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            await Task.Delay(500);
        }
        Stop();
        throw new TimeoutException("バックエンドの起動がタイムアウトしました。\n" + RecentLog);
    }

    private static ProcessStartInfo BuildStartInfo(KitSettings s, int port)
    {
        var portArgs = $"--host 127.0.0.1 --port {port}";
        if (!string.IsNullOrWhiteSpace(s.BackendExe) && File.Exists(s.BackendExe))
        {
            return new ProcessStartInfo(s.BackendExe, portArgs)
            {
                WorkingDirectory = Path.GetDirectoryName(s.BackendExe)!,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
        }
        if (!string.IsNullOrWhiteSpace(s.BackendDir) && Directory.Exists(Path.Combine(s.BackendDir, "app")))
        {
            return new ProcessStartInfo(s.PythonExe, $"-m uvicorn app.main:app {portArgs}")
            {
                WorkingDirectory = s.BackendDir,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
        }
        throw new InvalidOperationException(
            "分析エンジンが見つかりません。\n" +
            "プラグイン版は、アプリ版「YMM4 EmotionMaker KIT」（v1.1.0 以上）の分析エンジンを使います。アプリ版をインストールしてください。\n\n" +
            "アプリ版を自動検出できない場所にインストールしている場合は、" +
            $"{KitSettings.SettingsPath} の BackendExe に <インストール先>\\resources\\backend-dist\\ymm4-backend.exe を指定してください。");
    }

    public static void Stop()
    {
        var p = _process;
        _process = null;
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private static void Append(string? line)
    {
        if (line is null) return;
        lock (Log)
        {
            Log.AppendLine(line);
            if (Log.Length > 16_000) Log.Remove(0, Log.Length - 12_000);
        }
    }

    private static int FindFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
