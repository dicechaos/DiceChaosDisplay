using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace DiceChaosDisplay.Services;

public sealed record MapImageTile(
    Rect SourcePixelRect,
    Rect DestMapRect,
    BitmapSource Bitmap,
    Rect? ExactClipMapRect = null)
{
    /// <summary>
    /// Strict non-overlapping destination rectangle used when compositing semi-transparent alpha plates
    /// so adjacent 2px overlap strips never double-blend translucent shadows or seams.
    /// </summary>
    public Rect ClipMapRect => ExactClipMapRect ?? DestMapRect;
}

public sealed class LoadedMapAsset
{
    public required int PixelWidth { get; init; }
    public required int PixelHeight { get; init; }
    public required BitmapSource Thumbnail { get; init; }
    public required BitmapSource OverviewBitmap { get; init; }
    public required IReadOnlyList<MapImageTile> HighResTiles { get; init; }
    public required bool UsesTiledHighRes { get; init; }
    public int CulledEmptyTileCount { get; init; }
    public long TrimmedTransparentPixels { get; init; }
    public bool IsResolutionCapped { get; init; }
}

public static class MapAssetService
{
    public const int OverviewMaxDimension = 2048;
    public const int ThumbnailMaxDimension = 256;
    public const int TileSize = 2048;
    public const int TileOverlap = 2;

    public static Task<LoadedMapAsset> LoadFromFileAsync(
        string filePath,
        CancellationToken ct = default,
        int maxPlateDimension = 0,
        bool createThumbnail = true)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var skBitmap = DecodeSkBitmap(stream);
            return BuildPyramid(skBitmap, ct, maxPlateDimension, createThumbnail);
        }, ct);
    }

    public static Task<LoadedMapAsset> LoadFromBytesAsync(
        byte[] encodedBytes,
        CancellationToken ct = default,
        int maxPlateDimension = 0,
        bool createThumbnail = true)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var ms = new MemoryStream(encodedBytes, writable: false);
            using var skBitmap = DecodeSkBitmap(ms);
            return BuildPyramid(skBitmap, ct, maxPlateDimension, createThumbnail);
        }, ct);
    }

    public static LoadedMapAsset LoadFromStreamSync(
        Stream stream,
        CancellationToken ct = default,
        int maxPlateDimension = 0,
        bool createThumbnail = true)
    {
        ct.ThrowIfCancellationRequested();
        using var skBitmap = DecodeSkBitmap(stream);
        return BuildPyramid(skBitmap, ct, maxPlateDimension, createThumbnail);
    }

    public static BitmapSource? LoadSimpleFrozenBitmap(string? filePath, int maxDim = 2048)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var sk = DecodeSkBitmap(stream);
            return CreateScaledFrozenBitmap(sk, maxDim);
        }
        catch
        {
            return null;
        }
    }

    public static BitmapSource? LoadFrozenBitmapFromBytes(byte[]? encodedBytes, int maxDim = 512)
    {
        if (encodedBytes is null || encodedBytes.Length == 0)
            return null;

        try
        {
            using var ms = new MemoryStream(encodedBytes, writable: false);
            using var sk = DecodeSkBitmap(ms);
            return CreateScaledFrozenBitmap(sk, maxDim);
        }
        catch
        {
            return null;
        }
    }

    private static SKBitmap DecodeSkBitmap(Stream stream)
    {
        using var codec = SKCodec.Create(stream)
            ?? throw new InvalidDataException("Unsupported or corrupted image format.");

        var info = new SKImageInfo(
            codec.Info.Width,
            codec.Info.Height,
            SKColorType.Bgra8888,
            SKAlphaType.Premul);

        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
        {
            bitmap.Dispose();
            throw new InvalidDataException($"Failed to decode image pixels: {result}");
        }

        return bitmap;
    }

    private static LoadedMapAsset BuildPyramid(
        SKBitmap source,
        CancellationToken ct,
        int maxPlateDimension = 0,
        bool createThumbnail = true)
    {
        int logicalW = source.Width;
        int logicalH = source.Height;

        // Allow small 64px margin above display cap so e.g. 3845x2163 on a 3840x2160 4K TV stays 100% native!
        bool shouldCap = maxPlateDimension > 0 &&
                         (logicalW > maxPlateDimension + 64 || logicalH > maxPlateDimension + 64);

        SKBitmap working = source;
        SKBitmap? downscaled = null;
        try
        {
            if (shouldCap)
            {
                double capScale = Math.Min((double)maxPlateDimension / logicalW, (double)maxPlateDimension / logicalH);
                int capW = Math.Max(1, (int)Math.Round(logicalW * capScale));
                int capH = Math.Max(1, (int)Math.Round(logicalH * capScale));
                var capInfo = new SKImageInfo(capW, capH, SKColorType.Bgra8888, SKAlphaType.Premul);
                downscaled = new SKBitmap(capInfo);
                source.ScalePixels(downscaled, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                working = downscaled;
            }

            int w = working.Width;
            int h = working.Height;
            double mapScaleX = (double)logicalW / Math.Max(1, w);
            double mapScaleY = (double)logicalH / Math.Max(1, h);

            ct.ThrowIfCancellationRequested();
            bool needsTiles = w > TileSize || h > TileSize;

            if (!needsTiles)
            {
                BitmapSource single = CopyRegionToFrozenBitmap(working, 0, 0, w, h);
                BitmapSource thumbnail = createThumbnail ? CreateScaledFrozenBitmap(working, ThumbnailMaxDimension) : single;
                var logicalRect = new Rect(0, 0, logicalW, logicalH);
                var singleTile = new MapImageTile(new Rect(0, 0, w, h), logicalRect, single, logicalRect);
                return new LoadedMapAsset
                {
                    PixelWidth = logicalW,
                    PixelHeight = logicalH,
                    Thumbnail = thumbnail,
                    OverviewBitmap = single,
                    HighResTiles = [singleTile],
                    UsesTiledHighRes = false,
                    CulledEmptyTileCount = 0,
                    IsResolutionCapped = shouldCap
                };
            }

            BitmapSource overview = CreateScaledFrozenBitmap(working, OverviewMaxDimension);
            BitmapSource thumb = createThumbnail ? CreateScaledFrozenBitmap(working, ThumbnailMaxDimension) : overview;
            var tiles = new List<MapImageTile>();
            int culledEmpty = 0;
            long trimmedPixels = 0;

            for (int y = 0; y < h; y += TileSize)
            {
                for (int x = 0; x < w; x += TileSize)
                {
                    ct.ThrowIfCancellationRequested();

                    // Expand by TileOverlap where possible to prevent subpixel GPU bilinear seams
                    int srcX = Math.Max(0, x - TileOverlap);
                    int srcY = Math.Max(0, y - TileOverlap);
                    int srcRight = Math.Min(w, x + TileSize + TileOverlap);
                    int srcBottom = Math.Min(h, y + TileSize + TileOverlap);
                    int tileW = srcRight - srcX;
                    int tileH = srcBottom - srcY;

                    // Transparent-tile culling & tight bounding-box trimming (O(1) fast path on opaque tiles!)
                    if (!TryFindOpaqueTileBounds(working, srcX, srcY, tileW, tileH, out int minX, out int minY, out int maxX, out int maxY))
                    {
                        culledEmpty++;
                        trimmedPixels += (long)tileW * tileH;
                        continue;
                    }

                    int exactW = Math.Min(TileSize, w - x);
                    int exactH = Math.Min(TileSize, h - y);
                    int copyX = srcX;
                    int copyY = srcY;
                    int copyW = tileW;
                    int copyH = tileH;
                    var clipRect = new Rect(x * mapScaleX, y * mapScaleY, exactW * mapScaleX, exactH * mapScaleY);

                    int tightX = Math.Max(srcX, srcX + minX - TileOverlap);
                    int tightY = Math.Max(srcY, srcY + minY - TileOverlap);
                    int tightRight = Math.Min(srcRight, srcX + maxX + 1 + TileOverlap);
                    int tightBottom = Math.Min(srcBottom, srcY + maxY + 1 + TileOverlap);
                    int tightW = tightRight - tightX;
                    int tightH = tightBottom - tightY;

                    if ((long)tightW * tightH <= (long)tileW * tileH * 85 / 100)
                    {
                        trimmedPixels += (long)tileW * tileH - (long)tightW * tightH;
                        copyX = tightX;
                        copyY = tightY;
                        copyW = tightW;
                        copyH = tightH;
                        var tightDest = new Rect(copyX * mapScaleX, copyY * mapScaleY, copyW * mapScaleX, copyH * mapScaleY);
                        clipRect = Rect.Intersect(clipRect, tightDest);
                        if (clipRect.IsEmpty) clipRect = tightDest;
                    }

                    BitmapSource tileBmp = CopyRegionToFrozenBitmap(working, copyX, copyY, copyW, copyH);
                    var srcRect = new Rect(copyX, copyY, copyW, copyH);
                    var destMapRect = new Rect(copyX * mapScaleX, copyY * mapScaleY, copyW * mapScaleX, copyH * mapScaleY);
                    tiles.Add(new MapImageTile(srcRect, destMapRect, tileBmp, clipRect));
                }
            }

            return new LoadedMapAsset
            {
                PixelWidth = logicalW,
                PixelHeight = logicalH,
                Thumbnail = thumb,
                OverviewBitmap = overview,
                HighResTiles = tiles,
                UsesTiledHighRes = true,
                CulledEmptyTileCount = culledEmpty,
                TrimmedTransparentPixels = trimmedPixels,
                IsResolutionCapped = shouldCap
            };
        }
        finally
        {
            downscaled?.Dispose();
        }
    }

    private static unsafe bool TryFindOpaqueTileBounds(
        SKBitmap source,
        int srcX,
        int srcY,
        int width,
        int height,
        out int minX,
        out int minY,
        out int maxX,
        out int maxY)
    {
        byte* srcBase = (byte*)source.GetPixels().ToPointer();
        int srcStride = source.RowBytes;

        // O(1) instant fast-path for opaque battlemap tiles: if all 4 corners are non-transparent, keep full rect!
        uint* topRow = (uint*)(srcBase + (long)srcY * srcStride + (long)srcX * 4);
        uint* botRow = (uint*)(srcBase + (long)(srcY + height - 1) * srcStride + (long)srcX * 4);
        if ((topRow[0] & 0xFF000000u) != 0u &&
            (topRow[width - 1] & 0xFF000000u) != 0u &&
            (botRow[0] & 0xFF000000u) != 0u &&
            (botRow[width - 1] & 0xFF000000u) != 0u)
        {
            minX = 0;
            minY = 0;
            maxX = width - 1;
            maxY = height - 1;
            return true;
        }

        minX = width;
        minY = height;
        maxX = -1;
        maxY = -1;

        for (int row = 0; row < height; row++)
        {
            uint* rowPtr = (uint*)(srcBase + (long)(srcY + row) * srcStride + (long)srcX * 4);
            int rowFirst = -1;
            for (int col = 0; col < width; col++)
            {
                if ((rowPtr[col] & 0xFF000000u) != 0u)
                {
                    rowFirst = col;
                    break;
                }
            }

            if (rowFirst < 0) continue;

            int rowLast = rowFirst;
            for (int col = width - 1; col > rowFirst; col--)
            {
                if ((rowPtr[col] & 0xFF000000u) != 0u)
                {
                    rowLast = col;
                    break;
                }
            }

            if (row < minY) minY = row;
            if (row > maxY) maxY = row;
            if (rowFirst < minX) minX = rowFirst;
            if (rowLast > maxX) maxX = rowLast;
        }

        return maxX >= minX && maxY >= minY;
    }

    private static BitmapSource CreateScaledFrozenBitmap(SKBitmap source, int maxDimension)
    {
        int w = source.Width;
        int h = source.Height;

        if (w <= maxDimension && h <= maxDimension)
        {
            return CopyRegionToFrozenBitmap(source, 0, 0, w, h);
        }

        double scale = Math.Min((double)maxDimension / w, (double)maxDimension / h);
        int dstW = Math.Max(1, (int)Math.Round(w * scale));
        int dstH = Math.Max(1, (int)Math.Round(h * scale));

        var dstInfo = new SKImageInfo(dstW, dstH, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var resized = new SKBitmap(dstInfo);
        source.ScalePixels(resized, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

        return CopyRegionToFrozenBitmap(resized, 0, 0, dstW, dstH);
    }

    private static unsafe BitmapSource CopyRegionToFrozenBitmap(SKBitmap source, int srcX, int srcY, int width, int height)
    {
        var wb = new WriteableBitmap(width, height, 96.0, 96.0, PixelFormats.Pbgra32, null);
        wb.Lock();
        try
        {
            byte* srcBase = (byte*)source.GetPixels().ToPointer();
            int srcStride = source.RowBytes;

            byte* dstBase = (byte*)wb.BackBuffer.ToPointer();
            int dstStride = wb.BackBufferStride;
            int rowBytes = width * 4;

            for (int row = 0; row < height; row++)
            {
                byte* srcRow = srcBase + (long)(srcY + row) * srcStride + (long)srcX * 4;
                byte* dstRow = dstBase + (long)row * dstStride;
                Buffer.MemoryCopy(srcRow, dstRow, dstStride, rowBytes);
            }

            wb.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            wb.Unlock();
        }

        wb.Freeze();
        return wb;
    }
}
