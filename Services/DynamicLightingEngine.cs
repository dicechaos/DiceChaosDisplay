using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiceChaosDisplay.Controls;
using DiceChaosDisplay.Models;
using SkiaSharp;

namespace DiceChaosDisplay.Services;

public sealed record EffectiveLightingParams(
    string AmbientColorHex,
    double AmbientIntensity,
    double ShadowSoftness);

/// <summary>
/// Per-floor 2D angular raycast visibility & offscreen SkiaSharp lightmap engine.
/// Strictly isolated per floor so lower-floor walls, closed doors, and lights never bleed across levels.
/// </summary>
public sealed class DynamicLightingEngine : IDisposable
{
    public const int MaxLightmapDimension = 1024;

    private readonly int _mapWidth;
    private readonly int _mapHeight;
    private readonly int _lightW;
    private readonly int _lightH;
    private readonly double _scaleX;
    private readonly double _scaleY;

    private readonly Dictionary<string, List<Point>> _cachedLightPolygons = new();
    private readonly Dictionary<string, SKPath> _cachedLightPaths = new();
    private readonly List<Rect> _pendingDirtyPortalBounds = new();
    private List<(Point A, Point B)> _cachedOccluders = [];
    private FloodRegionMask? _cachedExteriorMask;
    private int _cachedPortalVersion = -1;
    private string _cachedFloorId = "";
    private string _lastLightmapSignature = "";
    private string _lastLosSignature = "";
    private DateTime _lastFlickerRenderUtc = DateTime.MinValue;

    private WriteableBitmap? _lightmapBitmap;
    private WriteableBitmap? _dynamicLosFogBitmap;

    public WriteableBitmap LightmapBitmap => _lightmapBitmap ??= CreateBitmap();
    public WriteableBitmap DynamicLosFogBitmap => _dynamicLosFogBitmap ??= CreateBitmap();

    public bool HasLightmapAllocated => _lightmapBitmap is not null;
    public bool HasDynamicLosFogAllocated => _dynamicLosFogBitmap is not null;
    public int LastRecomputedLightCount { get; private set; }
    public int TotalLosRasterizations { get; private set; }

    public int LightmapWidth => _lightW;
    public int LightmapHeight => _lightH;

    public DynamicLightingEngine(
        int mapPixelWidth,
        int mapPixelHeight,
        int maxLightmapDimension = MaxLightmapDimension)
    {
        _mapWidth = Math.Max(1, mapPixelWidth);
        _mapHeight = Math.Max(1, mapPixelHeight);

        int effectiveMaxDim = Math.Clamp(maxLightmapDimension, 256, MaxLightmapDimension);
        double ratio = Math.Min(
            1.0,
            Math.Min((double)effectiveMaxDim / _mapWidth, (double)effectiveMaxDim / _mapHeight));

        _lightW = Math.Max(1, (int)Math.Round(_mapWidth * ratio));
        _lightH = Math.Max(1, (int)Math.Round(_mapHeight * ratio));
        _scaleX = (double)_lightW / _mapWidth;
        _scaleY = (double)_lightH / _mapHeight;
    }

    private WriteableBitmap CreateBitmap() =>
        new(_lightW, _lightH, 96.0, 96.0, PixelFormats.Pbgra32, null);

    public void InvalidateCache()
    {
        _cachedPortalVersion = -1;
        _cachedFloorId = "";
        _lastLightmapSignature = "";
        _lastLosSignature = "";
        _cachedLightPolygons.Clear();
        DisposeCachedLightPaths();
        _pendingDirtyPortalBounds.Clear();
        _cachedOccluders.Clear();
        _cachedExteriorMask = null;
    }

    /// <summary>
    /// Localized invalidation when one or a few portals toggle open/closed:
    /// only lights whose range circle intersects a toggled portal's bounding box will be re-raycasted!
    /// </summary>
    public void InvalidatePortals(IReadOnlyList<RuntimePortalModel> changedPortals)
    {
        if (changedPortals.Count == 0) return;

        for (int i = 0; i < changedPortals.Count; i++)
        {
            var p = changedPortals[i];
            double minX = Math.Min(p.BoundA.X, p.BoundB.X) - 4.0;
            double minY = Math.Min(p.BoundA.Y, p.BoundB.Y) - 4.0;
            double maxX = Math.Max(p.BoundA.X, p.BoundB.X) + 4.0;
            double maxY = Math.Max(p.BoundA.Y, p.BoundB.Y) + 4.0;
            _pendingDirtyPortalBounds.Add(new Rect(minX, minY, Math.Max(8.0, maxX - minX), Math.Max(8.0, maxY - minY)));
        }

        _cachedExteriorMask = null;
        _lastLightmapSignature = "";
        _lastLosSignature = "";
    }

    public byte SampleDynamicLosFogAlpha(double mapX, double mapY)
    {
        if (_dynamicLosFogBitmap is null) return 255;
        int px = Math.Clamp((int)Math.Round(mapX * _scaleX), 0, _lightW - 1);
        int py = Math.Clamp((int)Math.Round(mapY * _scaleY), 0, _lightH - 1);
        byte[] pixel = new byte[4];
        _dynamicLosFogBitmap.CopyPixels(new Int32Rect(px, py, 1, 1), pixel, 4, 0);
        return pixel[3];
    }

    public void EnsureUpdated(
        string floorId,
        int portalStateVersion,
        IReadOnlyList<RuntimeWallSegment> walls,
        IReadOnlyList<RuntimePortalModel> portals,
        IReadOnlyList<RuntimeLightModel> lights,
        EffectiveLightingParams lighting,
        bool renderDynamicLosFog,
        IEnumerable<Point>? partyVisionPointsMapPx = null,
        double partyVisionRadiusPx = 0.0,
        DateTime? nowUtc = null,
        bool renderLightmap = true,
        bool includeExteriorInLos = false,
        bool enableFlickerAnimation = true,
        int flickerIntervalMs = 110)
    {
        DateTime ts = nowUtc ?? DateTime.UtcNow;
        bool hasFlicker = renderLightmap && enableFlickerAnimation && lights.Any(l => l.Flicker);

        // Rebuild raycast polygons & exterior flood cache ONLY when floor or door state changes
        if (_cachedFloorId != floorId || _cachedPortalVersion != portalStateVersion)
        {
            _cachedExteriorMask = null;
            _cachedOccluders = CollectActiveOccluders(walls, portals);

            bool canLocalizedRebuild =
                _cachedFloorId == floorId &&
                _cachedLightPolygons.Count > 0 &&
                _pendingDirtyPortalBounds.Count > 0;

            int recomputed = 0;
            if (!canLocalizedRebuild)
            {
                _cachedLightPolygons.Clear();
                DisposeCachedLightPaths();

                foreach (var light in lights)
                {
                    if (!light.CastShadows) continue;
                    RebuildSingleLightCache(light);
                    recomputed++;
                }
            }
            else
            {
                foreach (var light in lights)
                {
                    if (!light.CastShadows) continue;
                    if (!_cachedLightPolygons.ContainsKey(light.Id) ||
                        LightRangeIntersectsAnyDirtyRect(light, _pendingDirtyPortalBounds))
                    {
                        RebuildSingleLightCache(light);
                        recomputed++;
                    }
                }
            }

            _pendingDirtyPortalBounds.Clear();
            LastRecomputedLightCount = recomputed;
            _cachedFloorId = floorId;
            _cachedPortalVersion = portalStateVersion;
        }
        else
        {
            LastRecomputedLightCount = 0;
        }

        if (renderDynamicLosFog && includeExteriorInLos && _cachedExteriorMask is null)
        {
            _cachedExteriorMask = WallAwareFogService.ComputeExteriorMask(walls, portals, _mapWidth, _mapHeight);
        }

        List<Point>? visionPts = partyVisionPointsMapPx as List<Point>
            ?? partyVisionPointsMapPx?.ToList();

        int visionHash = 0;
        if (renderDynamicLosFog && visionPts is { Count: > 0 })
        {
            var hc = new HashCode();
            hc.Add(visionPts.Count);
            for (int i = 0; i < visionPts.Count; i++)
            {
                hc.Add(Math.Round(visionPts[i].X, 1));
                hc.Add(Math.Round(visionPts[i].Y, 1));
            }
            visionHash = hc.ToHashCode();
        }

        string lightmapSig = $"{floorId}:{portalStateVersion}:{lighting.AmbientColorHex}:{lighting.AmbientIntensity:0.###}:{lighting.ShadowSoftness:0.###}:{enableFlickerAnimation}";
        string losSig = $"{floorId}:{portalStateVersion}:{includeExteriorInLos}:{partyVisionRadiusPx:0}:{visionHash}";

        int minInterval = Math.Max(40, flickerIntervalMs);
        bool needsLightmap = renderLightmap &&
            (lightmapSig != _lastLightmapSignature ||
             (hasFlicker && (ts - _lastFlickerRenderUtc).TotalMilliseconds >= minInterval));

        // Dynamic LoS fog is completely independent of torch flicker — never re-raycast player vision on flicker ticks!
        bool needsLos = renderDynamicLosFog && losSig != _lastLosSignature;

        if (!needsLightmap && !needsLos)
            return;

        if (needsLightmap)
        {
            _lastLightmapSignature = lightmapSig;
            _lastFlickerRenderUtc = ts;
            double timeSec = ts.Ticks / 10_000_000.0;
            RasterizeLightmap(lights, lighting, timeSec, enableFlickerAnimation);
        }

        if (needsLos)
        {
            _lastLosSignature = losSig;
            TotalLosRasterizations++;
            RasterizeDynamicLosFog(lights, _cachedOccluders, visionPts, partyVisionRadiusPx, includeExteriorInLos);
        }
    }

    private void RebuildSingleLightCache(RuntimeLightModel light)
    {
        var origin = new Point(light.Position.X, light.Position.Y);
        var poly = ComputeVisibilityPolygon(
            origin,
            light.RangePx,
            _cachedOccluders,
            light.ConeAngleDeg,
            light.DirectionRad);

        _cachedLightPolygons[light.Id] = poly;

        if (_cachedLightPaths.TryGetValue(light.Id, out var oldPath))
        {
            oldPath.Dispose();
            _cachedLightPaths.Remove(light.Id);
        }

        if (poly.Count >= 3)
        {
            _cachedLightPaths[light.Id] = BuildScaledSkPath(poly);
        }
    }

    private static bool LightRangeIntersectsAnyDirtyRect(RuntimeLightModel light, List<Rect> dirtyRects)
    {
        double lx = light.Position.X;
        double ly = light.Position.Y;
        double r = Math.Max(4.0, light.RangePx);
        double rSq = r * r;

        for (int i = 0; i < dirtyRects.Count; i++)
        {
            Rect rect = dirtyRects[i];
            double closestX = Math.Clamp(lx, rect.Left, rect.Right);
            double closestY = Math.Clamp(ly, rect.Top, rect.Bottom);
            double dx = lx - closestX;
            double dy = ly - closestY;
            if (dx * dx + dy * dy <= rSq)
                return true;
        }

        return false;
    }

    private void DisposeCachedLightPaths()
    {
        foreach (var path in _cachedLightPaths.Values)
            path.Dispose();
        _cachedLightPaths.Clear();
    }

    public void Dispose()
    {
        DisposeCachedLightPaths();
        _cachedLightPolygons.Clear();
        _pendingDirtyPortalBounds.Clear();
        _cachedOccluders.Clear();
        _cachedExteriorMask = null;
        _cachedFloorId = "";
        _cachedPortalVersion = -1;
        _lastLightmapSignature = "";
        _lastLosSignature = "";
        LastRecomputedLightCount = 0;
    }

    public static List<(Point A, Point B)> CollectActiveOccluders(
        IReadOnlyList<RuntimeWallSegment> walls,
        IReadOnlyList<RuntimePortalModel> portals)
    {
        var result = new List<(Point A, Point B)>(walls.Count + portals.Count);

        for (int i = 0; i < walls.Count; i++)
        {
            var w = walls[i];
            if (!w.BlocksLight) continue;
            result.Add((new Point(w.A.X, w.A.Y), new Point(w.B.X, w.B.Y)));
        }

        for (int i = 0; i < portals.Count; i++)
        {
            var p = portals[i];
            if (!p.Closed || !p.BlocksLightWhenClosed) continue;
            result.Add((new Point(p.BoundA.X, p.BoundA.Y), new Point(p.BoundB.X, p.BoundB.Y)));
        }

        return result;
    }

    /// <summary>
    /// Exact ray-segment occlusion check (useful for sub-pixel VTT verification & unit testing).
    /// Returns true if targetMapPt is within light range, inside spotlight cone, and unobstructed by occluders.
    /// </summary>
    public static bool IsPointLitByLight(
        Point targetMapPt,
        RuntimeLightModel light,
        IReadOnlyList<(Point A, Point B)> occluders)
    {
        Point origin = new(light.Position.X, light.Position.Y);
        double dx = targetMapPt.X - origin.X;
        double dy = targetMapPt.Y - origin.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist > light.RangePx + 0.01)
            return false;

        if (light.ConeAngleDeg < 359.5 && dist > 0.001)
        {
            double angle = Math.Atan2(dy, dx);
            double halfCone = (light.ConeAngleDeg * Math.PI / 180.0) * 0.5;
            if (Math.Abs(AngleDifference(angle, light.DirectionRad)) > halfCone + 1e-4)
                return false;
        }

        if (!light.CastShadows || dist <= 0.001)
            return true;

        for (int i = 0; i < occluders.Count; i++)
        {
            if (SegmentsProperlyIntersect(origin, targetMapPt, occluders[i].A, occluders[i].B))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Fast 2D angular sweep visibility polygon around `origin` capped at `maxRadius` (and spotlight cone if &lt; 360°).
    /// </summary>
    public static List<Point> ComputeVisibilityPolygon(
        Point origin,
        double maxRadius,
        IReadOnlyList<(Point A, Point B)> occluders,
        double coneAngleDeg = 360.0,
        double directionRad = 0.0)
    {
        double r = Math.Max(4.0, maxRadius);
        double minX = origin.X - r;
        double maxX = origin.X + r;
        double minY = origin.Y - r;
        double maxY = origin.Y + r;

        var nearby = new List<(Point A, Point B)>(16);
        for (int i = 0; i < occluders.Count; i++)
        {
            var seg = occluders[i];
            if (Math.Max(seg.A.X, seg.B.X) < minX || Math.Min(seg.A.X, seg.B.X) > maxX ||
                Math.Max(seg.A.Y, seg.B.Y) < minY || Math.Min(seg.A.Y, seg.B.Y) > maxY)
            {
                continue;
            }
            nearby.Add(seg);
        }

        bool isCone = coneAngleDeg < 359.5;
        double halfConeRad = Math.Clamp(coneAngleDeg, 1.0, 360.0) * Math.PI / 360.0;
        double coneStart = directionRad - halfConeRad;
        double coneSpan = halfConeRad * 2.0;

        var angles = new List<double>(nearby.Count * 6 + 40);

        if (isCone)
        {
            const int arcSteps = 20;
            for (int i = 0; i <= arcSteps; i++)
            {
                angles.Add((coneSpan * i) / arcSteps);
            }

            const double eps = 0.00025;
            for (int i = 0; i < nearby.Count; i++)
            {
                AddConeEndpointAngles(nearby[i].A);
                AddConeEndpointAngles(nearby[i].B);
            }

            void AddConeEndpointAngles(Point pt)
            {
                double rel = NormalizePositiveAngle(Math.Atan2(pt.Y - origin.Y, pt.X - origin.X) - coneStart);
                if (rel > 0.0 && rel < coneSpan)
                {
                    if (rel - eps > 0.0) angles.Add(rel - eps);
                    angles.Add(rel);
                    if (rel + eps < coneSpan) angles.Add(rel + eps);
                }
            }

            angles.Sort();
            var poly = new List<Point>(angles.Count + 1) { origin };
            double prevRel = -10.0;

            for (int i = 0; i < angles.Count; i++)
            {
                double rel = angles[i];
                if (rel - prevRel < 0.00005) continue;
                prevRel = rel;

                double worldAng = coneStart + rel;
                poly.Add(CastSingleRay(origin, Math.Cos(worldAng), Math.Sin(worldAng), r, nearby));
            }
            return poly;
        }
        else
        {
            const int uniformSteps = 36;
            for (int i = 0; i < uniformSteps; i++)
            {
                angles.Add(-Math.PI + (2.0 * Math.PI * i) / uniformSteps);
            }

            const double eps = 0.00025;
            for (int i = 0; i < nearby.Count; i++)
            {
                AddCircleEndpointAngles(nearby[i].A);
                AddCircleEndpointAngles(nearby[i].B);
            }

            void AddCircleEndpointAngles(Point pt)
            {
                double baseAng = Math.Atan2(pt.Y - origin.Y, pt.X - origin.X);
                angles.Add(NormalizeSignedAngle(baseAng - eps));
                angles.Add(baseAng);
                angles.Add(NormalizeSignedAngle(baseAng + eps));
            }

            angles.Sort();
            var poly = new List<Point>(angles.Count);
            double prevAng = -100.0;

            for (int i = 0; i < angles.Count; i++)
            {
                double ang = angles[i];
                if (ang - prevAng < 0.00005) continue;
                prevAng = ang;

                poly.Add(CastSingleRay(origin, Math.Cos(ang), Math.Sin(ang), r, nearby));
            }
            return poly;
        }
    }

    private static Point CastSingleRay(
        Point origin,
        double dirX,
        double dirY,
        double maxDist,
        IReadOnlyList<(Point A, Point B)> segments)
    {
        double bestT = maxDist;
        for (int i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            double sx = seg.B.X - seg.A.X;
            double sy = seg.B.Y - seg.A.Y;
            double denom = dirX * sy - dirY * sx;
            if (Math.Abs(denom) < 1e-9) continue;

            double qpx = seg.A.X - origin.X;
            double qpy = seg.A.Y - origin.Y;
            double t = (qpx * sy - qpy * sx) / denom;
            if (t <= 0.0001 || t >= bestT) continue;

            double u = (qpx * dirY - qpy * dirX) / denom;
            if (u >= -0.0005 && u <= 1.0005)
            {
                bestT = t;
            }
        }

        return new Point(origin.X + dirX * bestT, origin.Y + dirY * bestT);
    }

    private void RasterizeLightmap(
        IReadOnlyList<RuntimeLightModel> lights,
        EffectiveLightingParams lighting,
        double timeSec,
        bool enableFlickerAnimation)
    {
        var lightmap = LightmapBitmap;
        Color ambColor = GridRenderer.ParseColorOrDefault(lighting.AmbientColorHex, Color.FromRgb(16, 24, 48));
        // Higher ambientIntensity (1.0) = bright daylight (tiny darkness veil); lower (0.2) = dark midnight
        double darkness = Math.Clamp(1.0 - lighting.AmbientIntensity, 0.0, 0.96);
        byte ambAlpha = (byte)Math.Clamp(Math.Round(darkness * 238.0), 0, 240);

        lightmap.Lock();
        try
        {
            var info = new SKImageInfo(_lightW, _lightH, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, lightmap.BackBuffer, lightmap.BackBufferStride);
            var canvas = surface.Canvas;

            // Ambient tint: blend slightly darker toward deep night shadow while preserving preset hue
            byte ar = (byte)Math.Round(ambColor.R * 0.42);
            byte ag = (byte)Math.Round(ambColor.G * 0.42);
            byte ab = (byte)Math.Round(ambColor.B * 0.45);
            canvas.Clear(new SKColor(ar, ag, ab, ambAlpha));

            if (ambAlpha > 4 || lights.Count > 0)
            {
                float avgScale = (float)((_scaleX + _scaleY) * 0.5);
                double softness = Math.Clamp(lighting.ShadowSoftness, 0.05, 1.0);

                for (int i = 0; i < lights.Count; i++)
                {
                    var lt = lights[i];
                    float cx = (float)(lt.Position.X * _scaleX);
                    float cy = (float)(lt.Position.Y * _scaleY);
                    double flickerMult = (lt.Flicker && enableFlickerAnimation)
                        ? 0.90 + 0.10 * Math.Sin(timeSec * 7.1 + i * 1.37) * Math.Cos(timeSec * 12.3 + i * 0.71)
                        : 1.0;

                    float radius = Math.Max(4.0f, (float)(lt.RangePx * avgScale * (0.97 + 0.03 * flickerMult)));
                    double effIntensity = Math.Clamp(lt.Intensity * flickerMult, 0.05, 2.5);

                    canvas.Save();
                    if (lt.CastShadows && _cachedLightPaths.TryGetValue(lt.Id, out var cachedPath))
                    {
                        canvas.ClipPath(cachedPath, SKClipOperation.Intersect, antialias: true);
                    }
                    else if (lt.ConeAngleDeg < 359.5)
                    {
                        using var wedge = BuildConePath(cx, cy, radius, lt.DirectionRad, lt.ConeAngleDeg);
                        canvas.ClipPath(wedge, SKClipOperation.Intersect, antialias: true);
                    }

                    // 1. Cut ambient darkness inside light visibility region
                    byte cutAlpha = (byte)Math.Clamp(Math.Round(Math.Min(1.0, effIntensity) * 255.0), 0, 255);
                    float midStop = (float)Math.Clamp(0.45 - softness * 0.25, 0.15, 0.75);
                    using (var cutShader = SKShader.CreateRadialGradient(
                               new SKPoint(cx, cy),
                               radius,
                               [new SKColor(0, 0, 0, cutAlpha), new SKColor(0, 0, 0, (byte)(cutAlpha * 0.65)), new SKColor(0, 0, 0, 0)],
                               [0f, midStop, 1f],
                               SKShaderTileMode.Clamp))
                    using (var cutPaint = new SKPaint
                    {
                        IsAntialias = true,
                        BlendMode = SKBlendMode.DstOut,
                        Shader = cutShader
                    })
                    {
                        canvas.DrawCircle(cx, cy, radius, cutPaint);
                    }

                    // 2. Subtle warm/arcane color tint halo in lit area
                    Color lc = GridRenderer.ParseColorOrDefault(lt.ColorHex, Color.FromRgb(255, 184, 84));
                    byte glowAlpha = (byte)Math.Clamp(Math.Round(Math.Min(1.6, effIntensity) * 46.0), 0, 110);
                    if (glowAlpha > 2)
                    {
                        using var glowShader = SKShader.CreateRadialGradient(
                            new SKPoint(cx, cy),
                            radius,
                            [new SKColor(lc.R, lc.G, lc.B, glowAlpha), new SKColor(lc.R, lc.G, lc.B, (byte)(glowAlpha * 0.35)), new SKColor(lc.R, lc.G, lc.B, 0)],
                            [0f, 0.45f, 1f],
                            SKShaderTileMode.Clamp);
                        using var glowPaint = new SKPaint
                        {
                            IsAntialias = true,
                            BlendMode = SKBlendMode.Plus,
                            Shader = glowShader
                        };
                        canvas.DrawCircle(cx, cy, radius, glowPaint);
                    }

                    canvas.Restore();
                }
            }

            lightmap.AddDirtyRect(new Int32Rect(0, 0, _lightW, _lightH));
        }
        finally
        {
            lightmap.Unlock();
        }
    }

    private void RasterizeDynamicLosFog(
        IReadOnlyList<RuntimeLightModel> lights,
        IReadOnlyList<(Point A, Point B)> activeOccluders,
        IReadOnlyList<Point>? partyVisionPointsMapPx,
        double partyVisionRadiusPx,
        bool includeExteriorInLos)
    {
        var losBitmap = DynamicLosFogBitmap;
        losBitmap.Lock();
        try
        {
            var info = new SKImageInfo(_lightW, _lightH, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, losBitmap.BackBuffer, losBitmap.BackBufferStride);
            var canvas = surface.Canvas;
            canvas.Clear(new SKColor(0, 0, 0, 255));

            float avgScale = (float)((_scaleX + _scaleY) * 0.5);
            bool hasPartyTokens = partyVisionPointsMapPx is { Count: > 0 } && partyVisionRadiusPx > 10.0;

            if (includeExteriorInLos && _cachedExteriorMask is not null)
            {
                // Zero-leak exterior visibility: flood from map edges + open doorways only.
                // Sealed interior rooms remain 100% fogged even if they contain indoor lamps!
                WallAwareFogService.DrawMaskToCanvas(
                    canvas,
                    _cachedExteriorMask,
                    _lightW,
                    _lightH,
                    SKBlendMode.DstOut,
                    featherSigma: 1.5f);
            }
            else if (!hasPartyTokens)
            {
                // Underground / dungeon fallback with no player tokens placed yet: reveal via raycast lights
                for (int i = 0; i < lights.Count; i++)
                {
                    var lt = lights[i];
                    float cx = (float)(lt.Position.X * _scaleX);
                    float cy = (float)(lt.Position.Y * _scaleY);
                    float radius = Math.Max(4.0f, (float)(lt.RangePx * avgScale));

                    canvas.Save();
                    if (lt.CastShadows && _cachedLightPaths.TryGetValue(lt.Id, out var cachedPath))
                    {
                        canvas.ClipPath(cachedPath, SKClipOperation.Intersect, antialias: true);
                    }
                    else if (lt.ConeAngleDeg < 359.5)
                    {
                        using var wedge = BuildConePath(cx, cy, radius, lt.DirectionRad, lt.ConeAngleDeg);
                        canvas.ClipPath(wedge, SKClipOperation.Intersect, antialias: true);
                    }

                    using var cutShader = SKShader.CreateRadialGradient(
                        new SKPoint(cx, cy),
                        radius,
                        [new SKColor(0, 0, 0, 255), new SKColor(0, 0, 0, 235), new SKColor(0, 0, 0, 0)],
                        [0f, 0.72f, 1f],
                        SKShaderTileMode.Clamp);
                    using var cutPaint = new SKPaint
                    {
                        IsAntialias = true,
                        BlendMode = SKBlendMode.DstOut,
                        Shader = cutShader
                    };
                    canvas.DrawCircle(cx, cy, radius, cutPaint);
                    canvas.Restore();
                }
            }

            if (hasPartyTokens)
            {
                float pRadius = (float)(partyVisionRadiusPx * avgScale);
                using var cutPaint = new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.DstOut };
                for (int i = 0; i < partyVisionPointsMapPx!.Count; i++)
                {
                    var pt = partyVisionPointsMapPx[i];
                    var visPoly = ComputeVisibilityPolygon(pt, partyVisionRadiusPx, activeOccluders);
                    float cx = (float)(pt.X * _scaleX);
                    float cy = (float)(pt.Y * _scaleY);

                    canvas.Save();
                    if (visPoly.Count >= 3)
                    {
                        using var clipPath = BuildScaledSkPath(visPoly);
                        canvas.ClipPath(clipPath, SKClipOperation.Intersect, antialias: true);
                    }

                    using var shader = SKShader.CreateRadialGradient(
                        new SKPoint(cx, cy),
                        pRadius,
                        [new SKColor(0, 0, 0, 255), new SKColor(0, 0, 0, 0)],
                        [0.75f, 1f],
                        SKShaderTileMode.Clamp);
                    cutPaint.Shader = shader;
                    canvas.DrawCircle(cx, cy, pRadius, cutPaint);
                    canvas.Restore();
                }
            }

            losBitmap.AddDirtyRect(new Int32Rect(0, 0, _lightW, _lightH));
        }
        finally
        {
            losBitmap.Unlock();
        }
    }

    private SKPath BuildScaledSkPath(IReadOnlyList<Point> mapPoints)
    {
        using var builder = new SKPathBuilder();
        for (int i = 0; i < mapPoints.Count; i++)
        {
            float sx = (float)(mapPoints[i].X * _scaleX);
            float sy = (float)(mapPoints[i].Y * _scaleY);
            if (i == 0) builder.MoveTo(sx, sy);
            else builder.LineTo(sx, sy);
        }
        builder.Close();
        return builder.Detach();
    }

    private static SKPath BuildConePath(float cx, float cy, float radius, double directionRad, double coneAngleDeg)
    {
        using var builder = new SKPathBuilder();
        builder.MoveTo(cx, cy);
        double halfRad = coneAngleDeg * Math.PI / 360.0;
        const int steps = 20;
        for (int i = 0; i <= steps; i++)
        {
            double ang = (directionRad - halfRad) + (2.0 * halfRad * i) / steps;
            builder.LineTo(cx + (float)(radius * Math.Cos(ang)), cy + (float)(radius * Math.Sin(ang)));
        }
        builder.Close();
        return builder.Detach();
    }

    private static bool SegmentsProperlyIntersect(Point p1, Point p2, Point q1, Point q2)
    {
        double rx = p2.X - p1.X;
        double ry = p2.Y - p1.Y;
        double sx = q2.X - q1.X;
        double sy = q2.Y - q1.Y;
        double denom = rx * sy - ry * sx;
        if (Math.Abs(denom) < 1e-9) return false;

        double qpx = q1.X - p1.X;
        double qpy = q1.Y - p1.Y;
        double t = (qpx * sy - qpy * sx) / denom;
        double u = (qpx * ry - qpy * rx) / denom;
        return t > 0.001 && t < 0.999 && u >= 0.0 && u <= 1.0;
    }

    private static double NormalizeSignedAngle(double ang)
    {
        while (ang >= Math.PI) ang -= 2.0 * Math.PI;
        while (ang < -Math.PI) ang += 2.0 * Math.PI;
        return ang;
    }

    private static double NormalizePositiveAngle(double ang)
    {
        double twoPi = 2.0 * Math.PI;
        ang %= twoPi;
        return ang < 0 ? ang + twoPi : ang;
    }

    private static double AngleDifference(double a, double b) => NormalizeSignedAngle(a - b);
}
