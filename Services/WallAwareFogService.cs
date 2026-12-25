using System.Buffers;
using System.Windows;
using DiceChaosDisplay.Models;
using SkiaSharp;

namespace DiceChaosDisplay.Services;

public sealed class FloodRegionMask
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// Byte mask of length Width * Height where 255 = inside the flooded region, 0 = outside.
    /// </summary>
    public byte[] Mask { get; }

    public FloodRegionMask(int width, int height, byte[] mask)
    {
        Width = width;
        Height = height;
        Mask = mask;
    }

    public bool IsInsideAtMapPoint(double mapX, double mapY, int mapW, int mapH)
    {
        if (Width <= 0 || Height <= 0 || mapW <= 0 || mapH <= 0) return false;
        int gx = Math.Clamp((int)Math.Round(mapX * Width / mapW), 0, Width - 1);
        int gy = Math.Clamp((int)Math.Round(mapY * Height / mapH), 0, Height - 1);
        return Mask[gy * Width + gx] >= 128;
    }
}

/// <summary>
/// Fast wall- and portal-aware BFS flood-fill engine for .dcvtt floors.
/// Enables 1-click "Reveal Outside (Keep Closed Rooms Fogged)", automatic room reveal when
/// opening a closed door, right-click/long-press enclosed-room toggling, and zero-leak Dynamic LoS.
/// </summary>
public static class WallAwareFogService
{
    public const int MaxGridDimension = 512;

    public static FloodRegionMask ComputeExteriorMask(
        IReadOnlyList<RuntimeWallSegment> walls,
        IReadOnlyList<RuntimePortalModel> portals,
        int mapWidth,
        int mapHeight)
    {
        byte[] barriers = BuildBarrierGridPooled(walls, portals, mapWidth, mapHeight, out int gw, out int gh);
        int total = gw * gh;
        byte[] visited = new byte[total];
        int[] queue = ArrayPool<int>.Shared.Rent(total);
        try
        {
            int head = 0, tail = 0;

            void TrySeed(int x, int y)
            {
                int idx = y * gw + x;
                if (barriers[idx] == 0 && visited[idx] == 0)
                {
                    visited[idx] = 255;
                    queue[tail++] = idx;
                }
            }

            for (int x = 0; x < gw; x++)
            {
                TrySeed(x, 0);
                TrySeed(x, gh - 1);
            }
            for (int y = 1; y < gh - 1; y++)
            {
                TrySeed(0, y);
                TrySeed(gw - 1, y);
            }

            RunBfs(barriers, visited, queue, head, tail, gw, gh);
            DilateIntoBarrierThickness(visited, barriers, gw, gh, rings: 2);
            return new FloodRegionMask(gw, gh, visited);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(barriers);
            ArrayPool<int>.Shared.Return(queue);
        }
    }

    public static FloodRegionMask ComputeConnectedRegionMask(
        IReadOnlyList<RuntimeWallSegment> walls,
        IReadOnlyList<RuntimePortalModel> portals,
        int mapWidth,
        int mapHeight,
        IEnumerable<Point> seedMapPoints)
    {
        byte[] barriers = BuildBarrierGridPooled(walls, portals, mapWidth, mapHeight, out int gw, out int gh);
        int total = gw * gh;
        byte[] visited = new byte[total];
        int[] queue = ArrayPool<int>.Shared.Rent(total);
        try
        {
            int head = 0, tail = 0;

            foreach (var pt in seedMapPoints)
            {
                int gx = Math.Clamp((int)Math.Round(pt.X * gw / Math.Max(1, mapWidth)), 0, gw - 1);
                int gy = Math.Clamp((int)Math.Round(pt.Y * gh / Math.Max(1, mapHeight)), 0, gh - 1);

                if (TryFindNearestOpenCell(barriers, gw, gh, gx, gy, maxRadius: 5, out int ox, out int oy))
                {
                    int idx = oy * gw + ox;
                    if (visited[idx] == 0)
                    {
                        visited[idx] = 255;
                        queue[tail++] = idx;
                    }
                }
            }

            RunBfs(barriers, visited, queue, head, tail, gw, gh);
            DilateIntoBarrierThickness(visited, barriers, gw, gh, rings: 2);
            return new FloodRegionMask(gw, gh, visited);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(barriers);
            ArrayPool<int>.Shared.Return(queue);
        }
    }

    /// <summary>
    /// Computes the two map points on either side of a portal's midpoint along its normal vector.
    /// </summary>
    public static (Point SideA, Point SideB) GetPortalSideProbePoints(RuntimePortalModel portal, double pixelsPerCell)
    {
        double dx = portal.BoundB.X - portal.BoundA.X;
        double dy = portal.BoundB.Y - portal.BoundA.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        double offset = Math.Clamp(pixelsPerCell * 0.48, 18.0, 64.0);

        if (len < 0.001)
        {
            return (
                new Point(portal.Position.X + offset, portal.Position.Y),
                new Point(portal.Position.X - offset, portal.Position.Y));
        }

        double nx = -dy / len;
        double ny = dx / len;
        return (
            new Point(portal.Position.X + nx * offset, portal.Position.Y + ny * offset),
            new Point(portal.Position.X - nx * offset, portal.Position.Y - ny * offset));
    }

    /// <summary>
    /// Draws a FloodRegionMask onto an SKCanvas stretched to (destWidth, destHeight).
    /// Use SKBlendMode.DstOut to REVEAL the flooded region, or SKBlendMode.SrcOver to HIDE it.
    /// </summary>
    public static void DrawMaskToCanvas(
        SKCanvas canvas,
        FloodRegionMask mask,
        float destWidth,
        float destHeight,
        SKBlendMode blendMode,
        float featherSigma = 1.5f)
    {
        int gw = mask.Width;
        int gh = mask.Height;
        if (gw <= 0 || gh <= 0) return;

        using var bmp = new SKBitmap(gw, gh, SKColorType.Bgra8888, SKAlphaType.Premul);
        unsafe
        {
            uint* dst = (uint*)bmp.GetPixels().ToPointer();
            byte[] src = mask.Mask;
            int total = gw * gh;
            for (int i = 0; i < total; i++)
            {
                dst[i] = src[i] >= 128 ? 0xFF000000u : 0x00000000u;
            }
        }

        using var img = SKImage.FromBitmap(bmp);
        using var blurFilter = featherSigma > 0.2f
            ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, featherSigma)
            : null;
        using var paint = new SKPaint
        {
            IsAntialias = true,
            BlendMode = blendMode,
            MaskFilter = blurFilter
        };

        canvas.DrawImage(
            img,
            SKRect.Create(0, 0, destWidth, destHeight),
            new SKSamplingOptions(SKFilterMode.Linear),
            paint);
        paint.MaskFilter = null;
    }

    private static byte[] BuildBarrierGridPooled(
        IReadOnlyList<RuntimeWallSegment> walls,
        IReadOnlyList<RuntimePortalModel> portals,
        int mapWidth,
        int mapHeight,
        out int gridW,
        out int gridH)
    {
        int safeW = Math.Max(1, mapWidth);
        int safeH = Math.Max(1, mapHeight);
        double ratio = Math.Min(1.0, Math.Min((double)MaxGridDimension / safeW, (double)MaxGridDimension / safeH));
        gridW = Math.Max(4, (int)Math.Round(safeW * ratio));
        gridH = Math.Max(4, (int)Math.Round(safeH * ratio));
        float sx = (float)gridW / safeW;
        float sy = (float)gridH / safeH;

        using var bmp = new SKBitmap(gridW, gridH, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Transparent);

            using var wallPaint = new SKPaint
            {
                Color = SKColors.White,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 3.0f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = false
            };

            for (int i = 0; i < walls.Count; i++)
            {
                var w = walls[i];
                if (!w.BlocksLight && !w.BlocksMove) continue;
                canvas.DrawLine(
                    (float)w.A.X * sx,
                    (float)w.A.Y * sy,
                    (float)w.B.X * sx,
                    (float)w.B.Y * sy,
                    wallPaint);
            }

            // ALL closed portals (doors, gates, hatches, AND closed windows) seal interior rooms from fog flooding!
            using var portalPaint = new SKPaint
            {
                Color = SKColors.White,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 3.6f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = false
            };

            for (int i = 0; i < portals.Count; i++)
            {
                var p = portals[i];
                if (!p.Closed) continue;

                float ax = (float)p.BoundA.X * sx;
                float ay = (float)p.BoundA.Y * sy;
                float bx = (float)p.BoundB.X * sx;
                float by = (float)p.BoundB.Y * sy;
                float dx = bx - ax;
                float dy = by - ay;
                float len = MathF.Sqrt(dx * dx + dy * dy);
                if (len > 0.01f)
                {
                    // Extend 1 grid px past jambs on each side to prevent corner diagonal leaks
                    float ex = (dx / len) * 1.0f;
                    float ey = (dy / len) * 1.0f;
                    ax -= ex;
                    ay -= ey;
                    bx += ex;
                    by += ey;
                }

                canvas.DrawLine(ax, ay, bx, by, portalPaint);
            }
        }

        int total = gridW * gridH;
        byte[] barriers = ArrayPool<byte>.Shared.Rent(total);
        unsafe
        {
            byte* ptr = (byte*)bmp.GetPixels().ToPointer();
            for (int i = 0; i < total; i++)
            {
                barriers[i] = ptr[i * 4 + 3] > 0 ? (byte)1 : (byte)0;
            }
        }

        return barriers;
    }

    private static void RunBfs(byte[] barriers, byte[] visited, int[] queue, int head, int tail, int gw, int gh)
    {
        while (head < tail)
        {
            int cur = queue[head++];
            int x = cur % gw;
            int y = cur / gw;

            if (x > 0)
            {
                int n = cur - 1;
                if (barriers[n] == 0 && visited[n] == 0) { visited[n] = 255; queue[tail++] = n; }
            }
            if (x + 1 < gw)
            {
                int n = cur + 1;
                if (barriers[n] == 0 && visited[n] == 0) { visited[n] = 255; queue[tail++] = n; }
            }
            if (y > 0)
            {
                int n = cur - gw;
                if (barriers[n] == 0 && visited[n] == 0) { visited[n] = 255; queue[tail++] = n; }
            }
            if (y + 1 < gh)
            {
                int n = cur + gw;
                if (barriers[n] == 0 && visited[n] == 0) { visited[n] = 255; queue[tail++] = n; }
            }
        }
    }

    /// <summary>
    /// Dilates the visited region ONLY into barrier pixels (walls/doors) so wall artwork stays
    /// crisp and visible on the revealed side while never crossing into sealed unvisited rooms!
    /// </summary>
    private static void DilateIntoBarrierThickness(byte[] visited, byte[] barriers, int gw, int gh, int rings)
    {
        int total = gw * gh;
        byte[] scratch = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            for (int r = 0; r < rings; r++)
            {
                Buffer.BlockCopy(visited, 0, scratch, 0, total);
                for (int y = 0; y < gh; y++)
                {
                    int row = y * gw;
                    for (int x = 0; x < gw; x++)
                    {
                        int idx = row + x;
                        if (barriers[idx] == 0 || scratch[idx] != 0) continue;

                        if ((x > 0 && scratch[idx - 1] != 0) ||
                            (x + 1 < gw && scratch[idx + 1] != 0) ||
                            (y > 0 && scratch[idx - gw] != 0) ||
                            (y + 1 < gh && scratch[idx + gw] != 0))
                        {
                            visited[idx] = 255;
                        }
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private static bool TryFindNearestOpenCell(byte[] barriers, int gw, int gh, int cx, int cy, int maxRadius, out int ox, out int oy)
    {
        if (barriers[cy * gw + cx] == 0)
        {
            ox = cx;
            oy = cy;
            return true;
        }

        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                int ny = cy + dy;
                if (ny < 0 || ny >= gh) continue;
                for (int dx = -r; dx <= r; dx++)
                {
                    int nx = cx + dx;
                    if (nx < 0 || nx >= gw) continue;
                    if (barriers[ny * gw + nx] == 0)
                    {
                        ox = nx;
                        oy = ny;
                        return true;
                    }
                }
            }
        }

        ox = cx;
        oy = cy;
        return false;
    }
}
