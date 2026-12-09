// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YmmJson = YukkuriMovieMaker.Json.Json;

namespace Ymm4EmotionMakerKit.Plugin;

/// <summary>
/// YMM4 で開いているタイムラインとバックエンドの橋渡し。
/// 読み込み: YMM4 自身のシリアライザで .ymmp と同形の JSON を作り、一時ファイルに書き出す
///           （バックエンドの既存の .ymmp 読み込みをそのまま使う）。
/// 反映:     バックエンドが生成した表情アイテム（.ymmp 形式の JSON）を YMM4 のシリアライザで
///           復元し、開いているタイムラインへ追加する（1 回の Undo で戻せる）。
/// </summary>
internal static class LiveTimeline
{
    public static string LiveProjectPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "YMM4EmotionMakerKIT", "live", "YMM4タイムライン.ymmp");

    private static IReadOnlyList<Timeline> Timelines(TimelineToolInfo info)
    {
        var list = info.Scenes?.Timelines;
        if (list is { Count: > 0 }) return list;
        return info.Timeline is null ? [] : [info.Timeline];
    }

    public static string ExportProject(TimelineToolInfo? info)
    {
        if (info is null)
            throw new InvalidOperationException("YMM4 からタイムラインを受け取れていません。ツールを開き直してください。");

        var timelines = Timelines(info);
        if (timelines.Count == 0)
            throw new InvalidOperationException("開いているタイムラインがありません。");

        var timelinesJson = new JsonArray();
        foreach (var tl in timelines)
            timelinesJson.Add(JsonNode.Parse(YmmJson.GetJsonText(tl)));

        // キャラクター定義はボイスアイテムが参照している Character から集める
        // （立ち絵の種類・PSD パス・レイヤー等をバックエンドが .ymmp の Characters として読む）。
        var charactersJson = new JsonArray();
        var seen = new HashSet<string>();
        foreach (var tl in timelines)
        {
            foreach (var v in tl.Items.OfType<VoiceItem>())
            {
                var c = v.Character;
                if (c is null || !seen.Add(v.CharacterName)) continue;
                charactersJson.Add(JsonNode.Parse(YmmJson.GetJsonText(c)));
            }
        }

        var root = new JsonObject
        {
            ["Timelines"] = timelinesJson,
            ["Characters"] = charactersJson,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(LiveProjectPath)!);
        File.WriteAllText(LiveProjectPath, root.ToJsonString(), new UTF8Encoding(true));
        return LiveProjectPath;
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public static async Task<JsonObject> ApplyFaceItemsAsync(TimelineToolInfo? info, int port)
    {
        if (info is null)
            throw new InvalidOperationException("YMM4 からタイムラインを受け取れていません。ツールを開き直してください。");

        using var res = await Http.PostAsync($"http://127.0.0.1:{port}/api/execute/face-items",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
        {
            string detail = body;
            try { detail = JsonNode.Parse(body)?["detail"]?.ToString() ?? body; } catch { }
            throw new InvalidOperationException($"表情アイテムの生成に失敗しました: {detail}");
        }
        var payload = JsonNode.Parse(body)!.AsObject();

        // 別の .ymmp を読み込んでいる場合、その結果を開いているタイムラインに入れると位置がずれる。
        var projectPath = payload["project_path"]?.GetValue<string>() ?? "";
        if (!string.Equals(Path.GetFullPath(projectPath), Path.GetFullPath(LiveProjectPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "現在の分析結果は YMM4 から読み込んだタイムラインのものではありません。\n" +
                "「YMM4 の編集中タイムラインを読み込む」から読み込み直してください。");

        var timelines = Timelines(info);
        var characters = new Dictionary<string, Character>();
        foreach (var v in timelines.SelectMany(t => t.Items.OfType<VoiceItem>()))
            if (v.Character is not null) characters.TryAdd(v.CharacterName, v.Character);

        int removed = 0, added = 0;
        var failures = new JsonArray();
        foreach (var scene in payload["scenes"]?.AsArray() ?? [])
        {
            int index = scene!["timeline_index"]!.GetValue<int>();
            if (index < 0 || index >= timelines.Count)
            {
                failures.Add($"シーン {index + 1} が見つかりません（シーン構成が読み込み時から変わった可能性があります）。");
                continue;
            }
            var timeline = timelines[index];
            var targets = (scene["target_characters"]?.AsArray() ?? [])
                .Select(n => n!.GetValue<string>()).ToHashSet();

            // .ymmp 書き出しと同じく、対象キャラの既存表情アイテムを除いてから追加する。
            var old = timeline.Items.OfType<TachieFaceItem>().Where(f => targets.Contains(f.CharacterName)).ToList<IItem>();
            if (old.Count > 0)
            {
                timeline.DeleteItems(old);
                removed += old.Count;
            }

            foreach (var node in scene["face_items"]?.AsArray() ?? [])
            {
                var item = YmmJson.LoadFromText<IItem>(node!.ToJsonString());
                if (item is null)
                {
                    failures.Add($"シーン {index + 1}: 表情アイテムを復元できませんでした。");
                    continue;
                }
                if (item is TachieFaceItem face && face.Character is null
                    && characters.TryGetValue(face.CharacterName, out var ch))
                {
                    // Character の設定で表情パラメータが既定に戻る場合に備えて退避・復元する。
                    var param = face.TachieFaceParameter;
                    face.Character = ch;
                    if (!ReferenceEquals(face.TachieFaceParameter, param)) face.TachieFaceParameter = param;
                }
                if (timeline.TryAddItems([item], item.Frame, item.Layer, false))
                    added++;
                else
                    failures.Add($"シーン {index + 1}: {item.Frame}f レイヤー{item.Layer} に追加できませんでした（他のアイテムと重なっています）。");
            }
        }

        info.UndoRedoManager?.Record();
        return new JsonObject
        {
            ["face_items_count"] = payload["face_items_count"]?.GetValue<int>() ?? 0,
            ["added"] = added,
            ["removed"] = removed,
            ["failures"] = failures,
        };
    }
}
