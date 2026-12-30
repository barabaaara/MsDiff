using System.IO.Compression;
using System.Xml;
using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>
/// .xlsx / .docx / .pptx の入れ物（ZIP）を開き、中の部品を安全に読む。
/// 元のファイルは読み取り専用で開き、Officeで開いたままでも読める。
/// </summary>
public sealed class OfficePackage : IDisposable
{
    /// <summary>展開後の大きさの上限。異常に大きく膨らむファイルで、メモリを使い切るのを防ぐ。</summary>
    private const long MaxPartSize = 2L << 30;
    private const long MaxTotalSize = 4L << 30;

    private static readonly byte[] OleSignature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    private static readonly XmlReaderSettings XmlSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit, // 外部の定義を読みに行かない
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = true,
    };

    private readonly string _path;
    private readonly ZipArchive _archive;
    private readonly Dictionary<string, ZipArchiveEntry> _parts;
    private long _totalSize;

    private OfficePackage(string path, ZipArchive archive)
    {
        _path = path;
        _archive = archive;
        _parts = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries) _parts.TryAdd(entry.FullName.Replace('\\', '/').TrimStart('/'), entry);
    }

    /// <summary>ファイルを開いて読み、失敗したときは理由の分かる例外に直す。</summary>
    public static T Read<T>(string path, Func<OfficePackage, T> read)
    {
        try
        {
            using var package = Open(path);
            return read(package);
        }
        catch (Exception ex) when (IsBroken(ex))
        {
            throw new CompareException(CompareError.Corrupted, path, ex);
        }
        catch (IOException ex)
        {
            throw new CompareException(CompareError.CannotOpen, path, ex);
        }
    }

    /// <summary>中身が壊れていることを示す例外か。</summary>
    public static bool IsBroken(Exception exception) => exception is XmlException or InvalidDataException or FormatException or OverflowException;

    /// <summary>最初に読む部品（<c>xl/workbook.xml</c> など）の名前。</summary>
    public string GetMainPart(string fallback) => ReadRelationships("").Values.FirstOrDefault(r => r.Type == "officeDocument").Target ?? fallback;

    public static OfficePackage Open(string path)
    {
        var stream = OpenFile(path);
        try
        {
            if (IsOle(stream)) throw new CompareException(CompareError.EncryptedOrLegacy, path);
            return new OfficePackage(path, new ZipArchive(stream, ZipArchiveMode.Read));
        }
        catch (InvalidDataException ex)
        {
            stream.Dispose();
            throw new CompareException(CompareError.Corrupted, path, ex);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>旧形式の入れ物（OLE）で始まるか。調べた後は、先頭に戻す。</summary>
    internal static bool IsOle(Stream stream)
    {
        Span<byte> head = stackalloc byte[OleSignature.Length];
        var length = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        return head[..length].SequenceEqual(OleSignature);
    }

    internal static FileStream OpenFile(string path)
    {
        try
        {
            // Officeが開いているファイルも読めるように、ほかのソフトの読み書きを妨げない指定で開く
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new CompareException(CompareError.NotFound, path, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CompareException(CompareError.CannotOpen, path, ex);
        }
    }

    /// <summary>すべての部品の名前。入れ物に書かれた順に並ぶ。</summary>
    public IEnumerable<string> PartNames => _parts.Keys;

    /// <summary>部品をXMLとして開く。なければnullを返す。</summary>
    public XmlReader? OpenPart(string name) => _parts.ContainsKey(name) ? XmlReader.Create(OpenStream(name), XmlSettings) : null;

    /// <summary>部品をそのまま開く。</summary>
    public Stream OpenStream(string name)
    {
        var entry = _parts[name];
        if (entry.Length > MaxPartSize || Interlocked.Add(ref _totalSize, entry.Length) > MaxTotalSize)
            throw new CompareException(CompareError.TooLarge, _path);
        return entry.Open();
    }

    public XmlReader OpenRequiredPart(string name) =>
        OpenPart(name) ?? throw new CompareException(CompareError.Corrupted, _path);

    /// <summary>部品同士のつながり（関係）を読む。キーは関係のID、値は相手の部品の名前。</summary>
    public Dictionary<string, Relationship> ReadRelationships(string partName)
    {
        var slash = partName.LastIndexOf('/');
        var folder = partName[..(slash + 1)];
        var result = new Dictionary<string, Relationship>();
        using var reader = OpenPart($"{folder}_rels/{partName[(slash + 1)..]}.rels");
        while (reader?.Read() == true)
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Relationship") continue;
            if (reader.GetAttribute("TargetMode") == "External") continue; // 外部のリンクはたどらない
            if (reader.GetAttribute("Id") is not { } id || reader.GetAttribute("Target") is not { } target) continue;
            var type = reader.GetAttribute("Type") ?? "";
            result[id] = new Relationship(type[(type.LastIndexOf('/') + 1)..], Resolve(folder, target));
        }

        return result;
    }

    private static string Resolve(string folder, string target)
    {
        if (target.StartsWith('/')) return target[1..];
        var parts = new List<string>(folder.Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var part in target.Split('/'))
        {
            if (part == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
            }
            else if (part is not ("." or "")) parts.Add(part);
        }

        return string.Join('/', parts);
    }

    public void Dispose() => _archive.Dispose();
}

/// <param name="Type">種類（worksheet、stylesなど）。</param>
/// <param name="Target">相手の部品の名前。</param>
public readonly record struct Relationship(string Type, string Target);
