using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YukkuriMovieMaker.ItemEditor;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Plugin.Tachie;
using YukkuriMovieMaker.Project.Items;

namespace Ymm4EmotionMakerKit.Plugin;

// 検証用: ITimelineToolViewModel 経由で開いているタイムラインを読み取れるかの最小テスト。
// 読み取りボタンは書き込みを行わない。書き込みは「表情を貼り付け」ボタンのみ。
public sealed class TimelineProbePlugin : IToolPlugin
{
    public string Name => "EmotionMaker KIT タイムライン読取テスト";
    public Type ViewModelType => typeof(TimelineProbeViewModel);
    public Type ViewType => typeof(TimelineProbeView);
    public bool AllowMultipleInstances => false;
}

public sealed class TimelineProbeViewModel : ITimelineToolViewModel
{
    public TimelineToolInfo? Info { get; private set; }
    public int SetCount { get; private set; }

    public void SetTimelineToolInfo(TimelineToolInfo info)
    {
        Info = info;
        SetCount++;
    }
}

public sealed class TimelineProbeView : UserControl
{
    private readonly TextBox _output;

    public TimelineProbeView()
    {
        MinWidth = 640;
        MinHeight = 420;

        var selectedButton = new Button { Content = "選択中のアイテムを読む", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var allButton = new Button { Content = "全ボイスアイテムを読む", Padding = new Thickness(10, 4, 10, 4) };
        selectedButton.Click += (_, _) => Dump(selectedOnly: true);
        allButton.Click += (_, _) => Dump(selectedOnly: false);

        var copyButton = new Button { Content = "表情をコピー（選択1件）", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(16, 0, 8, 0) };
        var pasteButton = new Button { Content = "表情を貼り付け（選択中へ書き込み）", Padding = new Thickness(10, 4, 10, 4) };
        copyButton.Click += (_, _) => CopyFace();
        pasteButton.Click += async (_, _) => await PasteFaceAsync();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
        buttons.Children.Add(selectedButton);
        buttons.Children.Add(allButton);
        buttons.Children.Add(copyButton);
        buttons.Children.Add(pasteButton);

        _output = new TextBox
        {
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas, MS Gothic"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(8, 0, 8, 8),
            Text = "ボタンを押すと、開いているタイムラインの内容を表示します（読み取りのみ）。",
        };

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Top);
        root.Children.Add(buttons);
        root.Children.Add(_output);
        Content = root;
    }

    private void Dump(bool selectedOnly)
    {
        var sb = new StringBuilder();
        try
        {
            if (DataContext is not TimelineProbeViewModel vm)
            {
                sb.AppendLine($"DataContext が ViewModel ではありません: {DataContext?.GetType().FullName ?? "null"}");
                _output.Text = sb.ToString();
                return;
            }
            sb.AppendLine($"SetTimelineToolInfo 呼び出し回数: {vm.SetCount}");
            var timeline = vm.Info?.Timeline;
            if (timeline is null)
            {
                sb.AppendLine("Timeline が渡されていません。");
                _output.Text = sb.ToString();
                return;
            }

            var vi = timeline.VideoInfo;
            sb.AppendLine($"Timeline: {timeline.Name}  FPS={vi?.FPS}  Length={timeline.Length}  CurrentFrame={timeline.CurrentFrame}  MaxLayer={timeline.MaxLayer}");
            sb.AppendLine($"全アイテム数: {timeline.Items.Count}  選択中: {timeline.SelectedItems.Count}");
            sb.AppendLine(new string('-', 60));

            IEnumerable<IItem> items = selectedOnly ? timeline.SelectedItems : timeline.Items.Where(i => i is VoiceItem);
            int n = 0;
            foreach (var item in items.OrderBy(i => i.Frame).ThenBy(i => i.Layer))
            {
                n++;
                sb.Append($"[{item.Frame,6}f L{item.Layer,2} len{item.Length,5}] {item.GetType().Name}");
                switch (item)
                {
                    case VoiceItem v:
                        sb.AppendLine($"  {v.CharacterName}: {v.Serif}");
                        AppendFace(sb, v.TachieFaceParameter);
                        break;
                    case TachieFaceItem f:
                        sb.AppendLine($"  {f.CharacterName}  remark={f.Remark}");
                        AppendFace(sb, f.TachieFaceParameter);
                        break;
                    default:
                        sb.AppendLine();
                        break;
                }
            }
            if (n == 0)
                sb.AppendLine(selectedOnly ? "（選択中のアイテムがありません）" : "（ボイスアイテムがありません）");
        }
        catch (Exception ex)
        {
            sb.AppendLine();
            sb.AppendLine("例外: " + ex);
        }
        _output.Text = sb.ToString();
    }

    // ---- 書き込みテスト ----
    // コピー: 選択中の1件から表情パラメータの「型」と「書き込み可能なプロパティ値」を控える。
    // 貼り付け: 同じ型の新しいインスタンスを生成して値を設定し、選択中アイテムの
    // TachieFaceParameter を差し替える（実機能で分析結果から表情を組み立てる経路の検証）。
    private Type? _copiedFaceType;
    private Dictionary<PropertyInfo, object?>? _copiedFaceValues;
    private string _copiedFrom = "";

    private static readonly HashSet<string> SkipFaceProps = new() { "PresetDummy", "HasErrors" };

    private static ITachieFaceParameter? GetFace(IItem item) => item switch
    {
        VoiceItem v => v.TachieFaceParameter,
        TachieFaceItem f => f.TachieFaceParameter,
        _ => null,
    };

    private static string? CharName(IItem item) => item switch
    {
        VoiceItem v => v.CharacterName,
        TachieFaceItem f => f.CharacterName,
        _ => null,
    };

    private static void SetFace(IItem item, ITachieFaceParameter face)
    {
        switch (item)
        {
            case VoiceItem v: v.TachieFaceParameter = face; break;
            case TachieFaceItem f: f.TachieFaceParameter = face; break;
        }
    }

    private void CopyFace()
    {
        var sb = new StringBuilder();
        try
        {
            var timeline = (DataContext as TimelineProbeViewModel)?.Info?.Timeline;
            if (timeline is null) { _output.Text = "Timeline が渡されていません。"; return; }
            var faceItems = timeline.SelectedItems.Where(i => GetFace(i) is not null).ToList();
            if (faceItems.Count != 1)
            {
                _output.Text = $"ボイスまたは表情アイテムを1件だけ選択してください（現在 {faceItems.Count} 件）。";
                return;
            }
            var src = faceItems[0];
            var face = GetFace(src)!;
            var type = face.GetType();
            var values = new Dictionary<PropertyInfo, object?>();
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || p.SetMethod is not { IsPublic: true } || p.GetIndexParameters().Length > 0) continue;
                if (SkipFaceProps.Contains(p.Name)) continue;
                try { values[p] = p.GetValue(face); }
                catch { /* 読めないプロパティ（AlwaysCloseEye 等）は既定値のまま */ }
            }
            _copiedFaceType = type;
            _copiedFaceValues = values;
            _copiedFrom = $"{src.Frame}f L{src.Layer} {CharName(src)}";
            sb.AppendLine($"コピーしました: {_copiedFrom}  型={type.Name}  プロパティ {values.Count} 件");
            AppendFace(sb, face);
        }
        catch (Exception ex)
        {
            sb.AppendLine("例外: " + ex);
        }
        _output.Text = sb.ToString();
    }

    private async Task PasteFaceAsync()
    {
        var sb = new StringBuilder();
        try
        {
            var vm = DataContext as TimelineProbeViewModel;
            var timeline = vm?.Info?.Timeline;
            var undo = vm?.Info?.UndoRedoManager;
            if (timeline is null) { _output.Text = "Timeline が渡されていません。"; return; }
            if (_copiedFaceType is null || _copiedFaceValues is null) { _output.Text = "先に「表情をコピー」してください。"; return; }

            var targets = timeline.SelectedItems.Where(i => GetFace(i) is not null).ToList();
            if (targets.Count == 0) { _output.Text = "書き込み先のボイスまたは表情アイテムを選択してください。"; return; }

            sb.AppendLine($"コピー元: {_copiedFrom}  型={_copiedFaceType.Name}");
            int written = 0;
            foreach (var item in targets.OrderBy(i => i.Frame))
            {
                var label = $"[{item.Frame}f L{item.Layer} {CharName(item)}]";
                var current = GetFace(item)!;
                if (current.GetType() != _copiedFaceType)
                {
                    sb.AppendLine($"{label} スキップ: 立ち絵の種類が違います（{current.GetType().Name}）");
                    continue;
                }

                var newFace = (ITachieFaceParameter)Activator.CreateInstance(_copiedFaceType)!;
                foreach (var (p, v) in _copiedFaceValues)
                {
                    try { p.SetValue(newFace, v); }
                    catch (Exception ex) { sb.AppendLine($"{label}   {p.Name} の設定に失敗: {ex.GetBaseException().Message}"); }
                }

                if (item is IEditable editable) editable.BeginEdit();
                SetFace(item, newFace);
                if (item is IEditable editable2) await editable2.EndEditAsync();
                written++;
                sb.AppendLine($"{label} 書き込みました。書き込み後の値:");
                AppendFace(sb, GetFace(item));
            }

            if (written > 0)
            {
                undo?.Record();
                sb.AppendLine();
                sb.AppendLine($"{written} 件書き込み、Undo ポイントを記録しました（UndoRedoManager={(undo is null ? "なし" : "あり")}, IsUndoable={undo?.IsUndoable}）。");
                sb.AppendLine("YMM4 のプレビューで表情が変わったか、Ctrl+Z で元に戻るかを確認してください。");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine();
            sb.AppendLine("例外: " + ex);
        }
        _output.Text = sb.ToString();
    }

    // 表情パラメータの型とプロパティ値をそのまま表示（PNG/PSD で型が異なるはずなので調査用）
    private static void AppendFace(StringBuilder sb, object? face)
    {
        if (face is null)
        {
            sb.AppendLine("      face: null");
            return;
        }
        var t = face.GetType();
        sb.AppendLine($"      face: {t.FullName} ({t.Assembly.GetName().Name})");
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0) continue;
            string value;
            try
            {
                var v = p.GetValue(face);
                value = v switch
                {
                    null => "null",
                    string s => $"\"{s}\"",
                    System.Collections.IEnumerable e => "[" + string.Join(", ", e.Cast<object?>().Take(10).Select(x => x?.ToString())) + "]",
                    _ => v.ToString() ?? "",
                };
            }
            catch (Exception ex)
            {
                value = "<" + ex.GetType().Name + ">";
            }
            if (value.Length > 200) value = value[..200] + "…";
            sb.AppendLine($"        {p.Name} ({p.PropertyType.Name}) = {value}");
        }
    }
}
