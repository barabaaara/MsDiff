using System.Globalization;
using System.Text;
using MsDiff.Core.Tests;

namespace MsDiff.UiTests.Support;

/// <summary>画面のテストで比べるファイル。毎回その場で作り、業務のファイルは使わない。</summary>
internal static class TestData
{
    public const int SampleRowCount = 200;
    public const int SampleColumnCount = 30;

    private static TestFiles? _largeFolder;
    private static (string Left, string Right)? _largeFiles;

    /// <summary>
    /// 標準の見本。シート「一覧」には、上から順に次の4件の差分がある。
    /// 5行目のB列の変更、100行目のZ列の変更、右の151行目の追加、左の190行目の削除。
    /// </summary>
    public static (string Left, string Right) CreateSample(TestFiles files)
    {
        var left = CreateSampleRows();
        var right = CreateSampleRows();
        right[4][1] = "登録005";
        right[99][25] = "変更後";
        right.Insert(150, ["追加した行"]);
        right.RemoveAt(190); // 1行追加した後なので、左の190行目にあたる

        object?[][] same = [["変更なし"]], old = [["名前"], ["同じ行"], ["古い値"]], renamed = [["名前"], ["同じ行"], ["新しい値"]];
        return (new XlsxBuilder().AddSheet("一覧", [.. left]).AddSheet("変更なし", same).AddSheet("旧名", old).Save(files, "左.xlsx"),
            new XlsxBuilder().AddSheet("一覧", [.. right]).AddSheet("変更なし", same).AddSheet("新名", renamed).Save(files, "右.xlsx"));
    }

    /// <summary>見本の「一覧」の、左側の中身。</summary>
    public static List<object?[]> CreateSampleRows() => [.. Enumerable.Range(1, SampleRowCount).Select(row => Enumerable.Range(0, SampleColumnCount)
        .Select(column => (object?)(column switch
        {
            0 => row,
            1 => $"取込{row:000}",
            _ when column % 2 == 0 => row * column,
            _ => $"値{row}-{column}",
        })).ToArray())];

    /// <summary>
    /// Wordの見本。上から順に次の6件の差分がある。
    /// 段落の変更、表のセルの変更、表の行の追加、図形の文字の変更、段落の削除、フッターの変更。
    /// </summary>
    public static (string Left, string Right) CreateDocuments(TestFiles files)
    {
        return (Create("左.docx", isRight: false), Create("右.docx", isRight: true));

        string Create(string name, bool isRight)
        {
            var builder = new DocxBuilder().AddParagraph("取込処理の設計", "1").AddParagraph(isRight ? ChangedParagraph.Right : ChangedParagraph.Left).AddParagraph("入力項目", "2");
            string[][] table = [["番号", "項目", "必須"], ["1", "処理日", "○"], ["2", "取込元", isRight ? "○" : "－"], ["3", "取込先", "○"]];
            builder.AddTable([1000, 4000, 1500], isRight ? [.. table, ["4", "再実行の区分", "－"]] : table);
            builder.AddParagraph("処理の流れ", "2").AddShape("流れを次の図に示す。", "ファイルを読み込む", isRight ? "内容と件数を確認する" : "内容を確認する");
            for (var i = 1; i <= 30; i++) builder.AddParagraph($"補足{i}。同じ名前のファイルが{i + 1}個あるときは、更新日時の新しいほうを使う。");
            if (!isRight) builder.AddParagraph("この段落は見直しの後で消す。");
            for (var i = 31; i <= 60; i++) builder.AddParagraph($"補足{i}。同じ名前のファイルが{i + 1}個あるときは、更新日時の新しいほうを使う。");
            return builder.AddFooter(isRight ? "第2版" : "第1版").Save(files, name);
        }
    }

    /// <summary>自動の段落番号が付いたWordの見本。右には項目が1つ多く、後ろの番号がずれる。最後の項目は「■」の箇条書きにする。</summary>
    public static (string Left, string Right) CreateNumberedDocuments(TestFiles files)
    {
        return (Create("番号_左.docx", "概要", "処理"), Create("番号_右.docx", "概要", "前提", "処理"));

        string Create(string name, params string[] texts)
        {
            const string bullet = "<w:abstractNum w:abstractNumId=\"8\"><w:lvl w:ilvl=\"0\"><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"■\"/></w:lvl></w:abstractNum>"
                + "<w:num w:numId=\"8\"><w:abstractNumId w:val=\"8\"/></w:num>";
            var builder = new DocxBuilder().AddNumbering(DocxBuilder.StandardNumbering + bullet);
            foreach (var text in texts) builder.AddNumbered(text);
            return builder.AddNumbered("補足", 8).Save(files, name);
        }
    }

    /// <summary>付属の見本を、書き換えてもよい場所に写す。WordとPowerPointでも開ける。</summary>
    /// <param name="name">「_旧」「_新」より前の名前。</param>
    /// <param name="extension">拡張子。</param>
    public static (string Left, string Right) CopySamples(TestFiles files, string name, string extension)
    {
        return (Copy("旧"), Copy("新"));

        string Copy(string version)
        {
            var path = files.GetPath($"{name}_{version}{extension}");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", Path.GetFileName(path)), path, overwrite: true);
            return path;
        }
    }

    /// <summary>Wordの見本で、最初の差分になる段落。</summary>
    public static (string Left, string Right) ChangedParagraph => ("取込は日中に行う。結果は一覧画面で確認できる。", "取込は夜間に行う。結果は一覧画面で確認できる。");

    /// <summary>
    /// PowerPointの見本。上から順に次の6件の差分がある。
    /// 3枚目の図形の文字、表のセル、ノートの変更、右の4枚目の追加、左の10枚目（非表示）の削除、最後のスライドの文字の変更。
    /// </summary>
    public static (string Left, string Right) CreateSlides(TestFiles files)
    {
        return (Create("左.pptx", isRight: false), Create("右.pptx", isRight: true));

        string Create(string name, bool isRight)
        {
            var builder = new PptxBuilder().AddSlide("備品予約の説明", PptxBuilder.Shape("字幕 2", "総務部"))
                .AddSlide("目的", PptxBuilder.Shape("本文 2", "紙の台帳をなくす。", "空き状況をすぐ調べられるようにする。"))
                .AddSlide("処理の流れ", isRight ? "30分単位にした理由を補足する。" : "1時間単位にした理由を補足する。", false,
                    PptxBuilder.Shape("四角形 2", "空きの確認", isRight ? "30分単位で調べる" : "1時間単位で調べる"),
                    PptxBuilder.Table("表 3", [1, 1], ["工程", "担当"], ["登録", "利用者"], ["確認", isRight ? "責任者" : "担当者"]));
            if (isRight) builder.AddSlide("取消の手順", PptxBuilder.Shape("本文 2", "一覧で予約を選ぶ。", "取消を押す。"));
            for (var i = 1; i <= 6; i++) builder.AddSlide($"画面の説明 {i}", PptxBuilder.Shape("本文 2", $"{i}番目の画面の項目。", "入力する内容。", "表示する内容。"));
            if (!isRight) builder.AddSlide("以前の手順", null, true, PptxBuilder.Shape("本文 2", "窓口で用紙に記入する。"));
            return builder.AddSlide("まとめ", PptxBuilder.Shape("本文 2", isRight ? "2月から使い始める。" : "1月から使い始める。")).Save(files, name);
        }
    }

    /// <summary>
    /// 性能を測るための、100枚のPowerPointファイルを2つ作る。1枚に、図形が6つ、4行の表が1つ、ノートがある。
    /// 5枚に1枚の割合で図形の文字とセルが違い、途中にスライドの追加がある。
    /// </summary>
    public static (string Left, string Right) CreateLongSlides(TestFiles files)
    {
        return (Create("100枚_左.pptx", isRight: false), Create("100枚_右.pptx", isRight: true));

        string Create(string name, bool isRight)
        {
            var builder = new PptxBuilder();
            for (var slide = 1; slide <= 100; slide++)
            {
                var isChanged = isRight && slide % 5 == 0;
                var shapes = Enumerable.Range(1, 6).Select(i => PptxBuilder.Shape($"四角形 {i + 1}", $"工程{slide}-{i}", $"番号{slide * 31 + i * 7}の内容を確かめて、{(isChanged && i == 2 ? "結果の表" : "一覧")}に出力する。"));
                var rows = Enumerable.Range(1, 3).Select(i => new[] { $"項目{slide}-{i}", i % 2 == 0 ? "数値" : "文字", isChanged && i == 3 ? "省略できない" : "省略できる" });
                builder.AddSlide($"{slide}. 処理{slide}の流れ", $"処理{slide}の説明では、番号{slide}の例を使う。", false, [.. shapes, PptxBuilder.Table("表 9", [2, 1, 3], [["項目", "型", "説明"], .. rows])]);
                if (isRight && slide % 25 == 10) builder.AddSlide($"処理{slide}の補足", PptxBuilder.Shape("四角形 2", $"処理{slide}に新しく加えた説明。"));
            }

            return builder.Save(files, name);
        }
    }

    /// <summary>
    /// 性能を測るための、100ページ程度のWordファイルを2つ作る。200の章があり、それぞれに見出し1つ、段落7つ、7行の表1つがある。
    /// 5章に1つの割合で段落とセルが違い、途中に段落の追加がある。
    /// </summary>
    public static (string Left, string Right) CreateLongDocuments(TestFiles files)
    {
        return (Create("100ページ_左.docx", isRight: false), Create("100ページ_右.docx", isRight: true));

        string Create(string name, bool isRight)
        {
            var builder = new DocxBuilder();
            for (var chapter = 1; chapter <= 200; chapter++)
            {
                var isChanged = isRight && chapter % 5 == 0;
                builder.AddParagraph($"{chapter}. 処理{chapter}の仕様", "1");
                for (var i = 1; i <= 7; i++)
                    builder.AddParagraph($"処理{chapter}の手順{i}では、取引先から受け取ったファイルの内容を確かめ、番号{chapter * 31 + i * 7}の区分ごとに件数を数えて、{(isChanged && i == 3 ? "結果の表" : "一覧画面")}に出力する。");
                if (isRight && chapter % 20 == 10) builder.AddParagraph($"処理{chapter}に新しく加えた段落。");
                builder.AddTable([800, 2500, 1200, 5000], [["番号", "項目", "型", "説明"], .. Enumerable.Range(1, 6).Select(i =>
                    new[] { $"{i}", $"項目{chapter}-{i}", i % 2 == 0 ? "数値" : "文字", $"処理{chapter}で使う{i}番目の値。{(isChanged && i == 4 ? "省略できない。" : "省略できる。")}" })]);
            }

            return builder.Save(files, name);
        }
    }

    /// <summary>シート1枚に、指定した行だけを書いたファイルを作る。</summary>
    public static string Create(TestFiles files, string name, params object?[][] rows) => new XlsxBuilder().AddSheet("表", rows).Save(files, name);

    /// <summary>
    /// 性能を測るための、20列の表を2つ作る。Excelが保存したファイルと同じように、文字列は共有の一覧に入れる。
    /// 1,000行に1つの割合でセルが違い、途中に1行の追加がある。
    /// </summary>
    public static (string Left, string Right) CreateTable(TestFiles files, int rowCount) =>
        (CreateTable(files, $"{rowCount}行_左.xlsx", rowCount, isRight: false), CreateTable(files, $"{rowCount}行_右.xlsx", rowCount, isRight: true));

    /// <summary>50,000行の表。作るのに時間がかかるので、テストの間で使い回す。</summary>
    public static (string Left, string Right) GetLargeFiles() => _largeFiles ??= CreateTable(_largeFolder ??= new TestFiles(), 50_000);

    public static void DeleteLargeFiles() => _largeFolder?.Dispose();

    private static string CreateTable(TestFiles files, string name, int rowCount, bool isRight)
    {
        const int columnCount = 20;
        const int sharedCount = 5000;
        var strings = new StringBuilder();
        for (var i = 0; i < sharedCount; i++) strings.Append(CultureInfo.InvariantCulture, $"<si><t>項目の名前{i}</t></si>");

        var xml = new StringBuilder("<sheetData>");
        var number = 0;
        for (var row = 1; row <= rowCount; row++)
        {
            if (isRight && row == rowCount / 2) AppendRow(rowCount * 2);
            AppendRow(row);
        }

        return new XlsxBuilder { SharedStringsXml = strings.ToString() }.AddSheetXml("表", xml.Append("</sheetData>").ToString()).Save(files, name);

        void AppendRow(int row)
        {
            number++;
            xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{number}\">");
            for (var column = 0; column < columnCount; column++)
            {
                var at = $"{(char)('A' + column)}{number}";
                if (column % 2 == 0)
                {
                    var value = column == 0 ? row : row * 31L % 9973 * column + (isRight && column == 2 && row % 1000 == 0 ? 0.5 : 0);
                    xml.Append(CultureInfo.InvariantCulture, $"<c r=\"{at}\"><v>{value}</v></c>");
                }
                else
                {
                    xml.Append(CultureInfo.InvariantCulture, $"<c r=\"{at}\" t=\"s\"><v>{(row * 7 + column * 13) % sharedCount}</v></c>");
                }
            }

            xml.Append("</row>");
        }
    }
}
