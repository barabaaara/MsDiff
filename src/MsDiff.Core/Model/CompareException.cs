namespace MsDiff.Core.Model;

/// <summary>比較できない理由。画面側で日本語の文にする。</summary>
public enum CompareError
{
    /// <summary>対応していない拡張子。</summary>
    UnsupportedExtension,

    /// <summary>左右でファイルの種類が違う。</summary>
    KindMismatch,

    NotFound,

    /// <summary>開けない（権限がない、ほかのソフトが占有しているなど）。</summary>
    CannotOpen,

    /// <summary>パスワード付きか、中身が旧形式（WordとPowerPoint）。</summary>
    EncryptedOrLegacy,

    /// <summary>パスワード付き（Excel）。</summary>
    Encrypted,

    /// <summary>壊れているか、拡張子と中身が合わない。</summary>
    Corrupted,

    TooLarge,
}

/// <summary>予想できる理由で比較できないことを表す。</summary>
public sealed class CompareException(CompareError error, string? path = null, Exception? inner = null)
    : Exception($"{error}", inner)
{
    public CompareError Error { get; } = error;

    /// <summary>原因になったファイル。</summary>
    public string? Path { get; } = path;
}
