namespace MsDiff.Core.Diff;

/// <summary>
/// 表の行同士の似ている度合いを、セルごとの点数から求める。
/// 基本は「点数の合計 ÷ セルの数」とし、同点のときだけ、長い文字の一致を優先する。
/// 番号付きの表に行を足すと、「番号だけが同じ行」と「番号だけがずれた行」が同点になるためである。
/// </summary>
internal struct RowScore
{
    /// <summary>長い文字の一致を反映する割合。セル1つ分の点数の差を覆さない大きさにする。</summary>
    private const double TieBreak = 0.001;

    private double _score;
    private double _weightedScore;
    private int _leftCount;
    private int _rightCount;
    private double _leftWeight;
    private double _rightWeight;

    public void AddPair(double score, double leftWeight, double rightWeight)
    {
        _score += score;
        _weightedScore += score * (leftWeight + rightWeight) / 2;
        AddLeft(leftWeight);
        AddRight(rightWeight);
    }

    /// <summary>左だけにあるセルを加える。</summary>
    public void AddLeft(double weight)
    {
        _leftCount++;
        _leftWeight += weight;
    }

    public void AddRight(double weight)
    {
        _rightCount++;
        _rightWeight += weight;
    }

    public readonly double Value
    {
        get
        {
            var count = Math.Max(_leftCount, _rightCount);
            return count == 0 ? 0 : _score / count + TieBreak * _weightedScore / Math.Max(_leftWeight, _rightWeight);
        }
    }

    /// <summary>セルの重み。長い文字ほど大きくする。数値は1とする。</summary>
    public static double GetWeight(int textLength) => Math.Sqrt(Math.Max(1, textLength));
}
