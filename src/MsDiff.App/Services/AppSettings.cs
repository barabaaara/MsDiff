using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MsDiff.App.Rendering;
using MsDiff.Core.Diff;

namespace MsDiff.App.Services;

/// <summary>ウィンドウの位置と大きさ。</summary>
public sealed record WindowPlacement(double Left, double Top, double Width, double Height, bool IsMaximized);

/// <summary>WordとPowerPointの表示のしかた。</summary>
public enum DocumentViewKind
{
    /// <summary>文字を上から順に並べる（簡易表示）。</summary>
    Simple,

    /// <summary>開いたときと同じ見た目で並べる（実物表示）。</summary>
    Full,
}

/// <summary>実物表示の作り方。</summary>
public enum FullViewMode
{
    /// <summary>Officeが入っていればOfficeモード、なければ互換モード。</summary>
    Auto,
    Office,
    Compatible,
}

/// <summary>
/// 次回の起動に引き継ぐ設定。
/// 項目をinitにすると、設定ファイルにない項目が初期値にならない（JSONの読み込みの制約）ため、setにしている。
/// </summary>
public sealed record AppSettings
{
    public const double MinZoom = 0.5;
    public const double MaxZoom = 3;

    public SplitDirection SplitDirection { get; set; } = SplitDirection.SideBySide;
    public bool IgnoreWhitespace { get; set; }
    public bool IgnoreCase { get; set; }
    public bool IgnoreWidth { get; set; }

    /// <summary>Excelの数式を比べるか。</summary>
    public bool ComparesFormulas { get; set; } = true;

    /// <summary>Excelの書式を表示して比べるか。</summary>
    public bool ComparesFormats { get; set; }

    /// <summary>Excelの図形の中の文字を表示して比べるか。</summary>
    public bool ComparesShapes { get; set; } = true;
    public string DifferenceColor { get; set; } = DifferenceColors.Format(DifferenceColors.Default);
    public double Zoom { get; set; } = 1;

    /// <summary>実物表示の拡大率。1のとき、ページの幅が表示領域に収まる。</summary>
    public double PageZoom { get; set; } = 1;
    public DocumentViewKind WordView { get; set; } = DocumentViewKind.Simple;
    public DocumentViewKind PowerPointView { get; set; } = DocumentViewKind.Simple;
    public FullViewMode FullViewMode { get; set; } = FullViewMode.Auto;
    public bool ShowsDetail { get; set; } = true;
    public double DetailHeight { get; set; } = 110;
    public double SlideListWidth { get; set; } = 200;
    public WindowPlacement? Window { get; set; }

    /// <summary>
    /// リモートデスクトップでも描画支援（GPU）を使うか。
    /// 表示が乱れるPCに備えたもので、設定ファイルでだけ変えられる。
    /// </summary>
    public bool UsesGpuInRemoteSession { get; set; } = true;

    [JsonIgnore]
    public CompareOptions CompareOptions => new(IgnoreWhitespace, IgnoreCase, IgnoreWidth, ComparesFormulas, ComparesFormats, ComparesShapes);

    /// <summary>ファイルを直接書き換えて範囲の外になった値を、使える値に直す。</summary>
    public AppSettings Normalize() => this with
    {
        SplitDirection = Enum.IsDefined(SplitDirection) ? SplitDirection : SplitDirection.SideBySide,
        DifferenceColor = DifferenceColors.TryParse(DifferenceColor, out var color) ? DifferenceColors.Format(color) : DifferenceColors.Format(DifferenceColors.Default),
        Zoom = double.IsFinite(Zoom) ? Math.Clamp(Zoom, MinZoom, MaxZoom) : 1,
        PageZoom = double.IsFinite(PageZoom) ? Math.Clamp(PageZoom, MinZoom, MaxZoom) : 1,
        WordView = Enum.IsDefined(WordView) ? WordView : DocumentViewKind.Simple,
        PowerPointView = Enum.IsDefined(PowerPointView) ? PowerPointView : DocumentViewKind.Simple,
        FullViewMode = Enum.IsDefined(FullViewMode) ? FullViewMode : FullViewMode.Auto,
        DetailHeight = double.IsFinite(DetailHeight) ? Math.Clamp(DetailHeight, 60, 600) : 110,
        SlideListWidth = double.IsFinite(SlideListWidth) ? Math.Clamp(SlideListWidth, 80, 600) : 200,
    };
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>設定をJSONファイルに保存する。</summary>
public sealed class SettingsStore(string path)
{
    public static SettingsStore Default { get; } = new(Path.Combine(DataFolder.Settings, "settings.json"));

    /// <summary>設定を読む。ないか読めないときは初期値を返し、壊れたファイルは別名で残す。</summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            using var stream = File.OpenRead(path);
            return (JsonSerializer.Deserialize(stream, SettingsJson.Default.AppSettings) ?? new AppSettings()).Normalize();
        }
        catch (JsonException)
        {
            TryRun(() => File.Move(path, Path.ChangeExtension(path, ".broken.json"), overwrite: true));
            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    /// <summary>設定を書く。途中で失敗しても、元のファイルは壊さない。</summary>
    public void Save(AppSettings settings) => TryRun(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings));
        File.Move(temporary, path, overwrite: true);
    });

    /// <summary>設定を保存できなくても比較はできるので、失敗は無視する。</summary>
    private static void TryRun(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("設定ファイル", ex);
        }
    }
}
