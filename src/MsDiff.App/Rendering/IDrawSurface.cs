namespace MsDiff.App.Rendering;

public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;

    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>
/// 描く相手。配置の計算をWPFから切り離し、画面がなくてもテストできるようにするための境目。
/// 色は0xAARRGGBBで表す。
/// </summary>
public interface IDrawSurface
{
    void Fill(uint color, Box box);

    /// <summary>画面の1ピクセル幅の縦線または横線を引く。</summary>
    void Line(uint color, double x1, double y1, double x2, double y2);

    /// <summary>斜めの線を引く。</summary>
    void Slash(uint color, double x1, double y1, double x2, double y2, double thickness);

    /// <summary>1行の文字を、指定した高さの範囲の中央に描く。</summary>
    void Text(string text, double x, double top, double height, double size, uint color, bool italic = false, bool bold = false);

    /// <summary>1文字の幅を、文字の大きさに対する比率で返す。</summary>
    double GetAdvance(int codePoint, bool bold = false);

    void PushClip(Box box);

    void PopClip();
}
