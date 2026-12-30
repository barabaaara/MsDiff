namespace MsDiff.Core.Marking;

/// <summary>
/// 作業用コピーに付ける色。差分の番号を、見た目ではほとんど区別できない色の違いで表す。
/// PDFにした後でこの色を探せば、どの差分が、どのページのどこにあるかが分かる。
/// </summary>
public sealed class MarkColors
{
    private readonly uint[] _colors;
    private readonly uint[] _anchors;
    private readonly Dictionary<uint, int> _numbers = [];
    private readonly Dictionary<uint, int> _anchorCodes = [];

    /// <param name="baseColor">差分の色（0xRRGGBB）。</param>
    /// <param name="used">元のファイルで使われている色。取り違えないように避ける。</param>
    public MarkColors(uint baseColor, int count, IReadOnlySet<uint> used)
    {
        _anchors = [.. CreateAnchors().Where(c => !used.Contains(c))];
        for (var i = 0; i < _anchors.Length; i++) _anchorCodes[_anchors[i]] = i;

        // 赤・緑・青の下位4ビット（4,096通り）を使う。足りないときだけ5ビットにする
        const int reserved = 256;
        var bits = count + reserved <= 1 << 12 ? 4 : 5;
        var mask = (1u << bits) - 1;
        baseColor &= 0xFFFFFF;
        _colors = new uint[count];
        Array.Fill(_colors, baseColor); // 番号を入れきれない差分にも、色は付ける。位置は分からない
        var next = 0;
        for (var code = 1u; code < 1u << (bits * 3) && next < count; code++)
        {
            // 反転させるビットで番号を表す。番号が小さいほど、元の色に近い
            var color = baseColor ^ (((code >> (bits * 2)) << 16) | (((code >> bits) & mask) << 8) | (code & mask));
            if (used.Contains(color) || _anchorCodes.ContainsKey(color)) continue;
            _numbers[color] = next;
            _colors[next++] = color;
        }
    }

    /// <summary>目印に使える色の数。目印の番号がこれを超えたら、最初の色から繰り返す。</summary>
    public int AnchorCodeCount => _anchors.Length;

    public uint GetColor(int difference) => _colors[difference];

    /// <summary>色から差分の番号を求める。差分の色でなければ-1。</summary>
    public int FindDifference(uint color) => _numbers.GetValueOrDefault(color, -1);

    /// <summary>
    /// 片側にしかない差分の、反対側の位置を知るための目印の色。白とほとんど同じで、画面では見えない。
    /// </summary>
    public uint GetAnchorColor(int number) => _anchors[number % _anchors.Length];

    /// <summary>色から、目印の番号をAnchorCodeCountで割った余りを求める。目印の色でなければ-1。</summary>
    public int FindAnchorCode(uint color) => _anchorCodes.GetValueOrDefault(color, -1);

    /// <summary>赤・緑・青を、白からそれぞれ0から2だけ暗くした色。白そのものは除く。</summary>
    private static IEnumerable<uint> CreateAnchors()
    {
        for (var code = 1u; code < 27; code++) yield return 0xFFFFFF - ((code / 9 << 16) | (code / 3 % 3 << 8) | (code % 3));
    }
}
