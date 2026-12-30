using System.Windows.Media;
using System.Windows.Media.Imaging;
using MsDiff.App.Pdf;
using MsDiff.App.Services;
using MsDiff.Core.Model;

namespace MsDiff.App.FullView;

/// <summary>画像にするページ。大きさは、画面のピクセル。</summary>
/// <param name="Scale">1ポイントを、何ピクセルで描くか。</param>
public readonly record struct PageRequest(Side Side, int Page, int Width, int Height, double Scale);

/// <summary>
/// ページを別のスレッドで画像にし、一定の量まで残しておく。
/// 画面のスレッドから使う。
/// </summary>
public sealed class PageImages(FullViewContent content)
{
    /// <summary>残しておく画像の、合計の大きさ。</summary>
    private const long MaxSize = 200L << 20;

    private readonly Dictionary<(Side Side, int Page), (BitmapSource Image, PageRequest Request, long LastUse)> _images = [];
    private IReadOnlyList<PageRequest> _wanted = [];
    private bool _isRunning;
    private bool _isClosed;
    private long _clock;

    /// <summary>新しい画像ができた。</summary>
    public event Action? Updated;

    /// <summary>頼まれた画像が、まだ揃っていないか。</summary>
    public bool IsPending => _wanted.Any(r => !IsReady(r));

    /// <summary>ページの画像を返す。拡大率を変えた直後は、前の大きさのものを返すことがある。まだなければnull。</summary>
    public BitmapSource? Get(Side side, int page)
    {
        if (!_images.TryGetValue((side, page), out var entry)) return null;
        _images[(side, page)] = entry with { LastUse = ++_clock };
        return entry.Image;
    }

    /// <summary>必要なページを、急ぐ順に頼む。前に頼んだもののうち、まだ描いていないものは取り消す。</summary>
    public void Request(IReadOnlyList<PageRequest> wanted)
    {
        _wanted = wanted;
        if (!_isRunning) _ = RunAsync();
    }

    private bool IsReady(PageRequest request) => _images.TryGetValue((request.Side, request.Page), out var entry) && entry.Request == request;

    private async Task RunAsync()
    {
        _isRunning = true;
        try
        {
            while (!_isClosed && _wanted.Where(r => !IsReady(r)).Select(r => (PageRequest?)r).FirstOrDefault() is { } request)
            {
                var image = await PdfThread.RunAsync(() => Render(request));
                if (_isClosed) return;
                _images[(request.Side, request.Page)] = (image, request, ++_clock);
                RemoveOld();
                Updated?.Invoke();
            }
        }
        catch (Exception ex)
        {
            Log.Error("ページの描画", ex);
            _wanted = []; // 同じページで失敗し続けないように、次に頼まれるまで止める
        }
        finally
        {
            _isRunning = false;
        }
    }

    private BitmapSource Render(PageRequest request)
    {
        var bitmap = new WriteableBitmap(request.Width, request.Height, 96, 96, PixelFormats.Bgr32, null);
        bitmap.Lock();
        content.GetDocument(request.Side).Render(request.Page, request.Scale, bitmap.BackBuffer, request.Width, request.Height, bitmap.BackBufferStride);
        bitmap.AddDirtyRect(new System.Windows.Int32Rect(0, 0, request.Width, request.Height));
        bitmap.Unlock();
        bitmap.Freeze(); // ほかのスレッドから使えるようにする
        return bitmap;
    }

    private void RemoveOld()
    {
        var needed = _wanted.Select(r => (r.Side, r.Page)).ToHashSet();
        var size = _images.Values.Sum(GetSize);
        foreach (var (key, entry) in _images.Where(i => !needed.Contains(i.Key)).OrderBy(i => i.Value.LastUse).ToList())
        {
            if (size <= MaxSize) return;
            _images.Remove(key);
            size -= GetSize(entry);
        }

        static long GetSize((BitmapSource Image, PageRequest, long) entry) => entry.Image.PixelWidth * 4L * entry.Image.PixelHeight;
    }

    /// <summary>画像をすべて捨てる。</summary>
    public void Clear()
    {
        _wanted = [];
        _images.Clear();
    }

    public void Close()
    {
        _isClosed = true;
        Clear();
    }
}
