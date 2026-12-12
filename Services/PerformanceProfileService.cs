using System.Windows.Media;

namespace DiceChaosDisplay.Services;

public enum PerformanceMode
{
    Auto,
    Balanced,
    LowPowerEco
}

public sealed record PerformanceBudget(
    bool IsEcoEffective,
    int FogMaxDimension,
    int LightmapMaxDimension,
    int MaxExtraCachedFloors,
    bool EnableAdjacentFloorPrefetch,
    bool EnableFlickerAnimation,
    int FlickerIntervalMs,
    int PingIntervalMs,
    int InteractiveRepaintIntervalMs,
    bool UseDmFogHatchOpacityMask,
    int MaxVideoFps,
    int MaxLibVlcDecodeDimension,
    bool CapPlateToTvResolution)
{
    /// <summary>
    /// Resolves the maximum decoded plate dimension based on the plugged-in TV's physical resolution.
    /// Always preserves native 4K on 4K TVs, while avoiding wasted 4K/8K tiles on 1080p TVs or 8K maps in Eco mode!
    /// Returns 0 when unlimited (full source pyramid).
    /// </summary>
    public int ResolveMaxPlateDimension(int tvPhysicalWidth, int tvPhysicalHeight)
    {
        if (!CapPlateToTvResolution)
            return 0;

        int tvLongEdge = Math.Max(tvPhysicalWidth, tvPhysicalHeight);
        if (tvLongEdge <= 0)
            return 3840;

        // Preserve full native 4K when connected to a 4K TV; cap 1080p/1440p TVs cleanly to their native tier.
        if (tvLongEdge <= 2048) return 2048;
        if (tvLongEdge <= 2600) return 2560;
        return Math.Max(3840, tvLongEdge);
    }
}

public static class PerformanceProfileService
{
    private const long EcoMemoryThresholdBytes = (long)(8.5 * 1024 * 1024 * 1024); // <= 8.5 GiB triggers Auto-Eco

    public static bool DetectRecommendedEcoMode()
    {
        try
        {
            var gcInfo = GC.GetGCMemoryInfo();
            int cpuCount = Environment.ProcessorCount;
            int renderTier = RenderCapability.Tier >> 16;
            return ShouldRecommendEcoMode(gcInfo.TotalAvailableMemoryBytes, cpuCount, renderTier);
        }
        catch
        {
            return false;
        }
    }

    public static bool ShouldRecommendEcoMode(long totalAvailableMemoryBytes, int logicalCoreCount, int wpfRenderTier)
    {
        if (totalAvailableMemoryBytes > 0 && totalAvailableMemoryBytes <= EcoMemoryThresholdBytes)
            return true;
        if (logicalCoreCount > 0 && logicalCoreCount <= 4)
            return true;
        if (wpfRenderTier < 2)
            return true;
        return false;
    }

    public static PerformanceBudget BuildBudget(
        PerformanceMode mode,
        bool staticLightsEnabled,
        bool? detectedEcoOverride = null)
    {
        bool isEco = mode switch
        {
            PerformanceMode.LowPowerEco => true,
            PerformanceMode.Balanced => false,
            _ => detectedEcoOverride ?? DetectRecommendedEcoMode()
        };

        if (isEco)
        {
            return new PerformanceBudget(
                IsEcoEffective: true,
                FogMaxDimension: 1024,
                LightmapMaxDimension: 640,
                MaxExtraCachedFloors: 0,
                EnableAdjacentFloorPrefetch: false,
                EnableFlickerAnimation: !staticLightsEnabled,
                FlickerIntervalMs: 180,          // ~5.5 FPS gentle torch pulse (or 0% CPU if staticLightsEnabled)
                PingIntervalMs: 55,              // ~18 FPS sonar ping
                InteractiveRepaintIntervalMs: 50,// ~20 FPS smooth low-power brush/pan pacing
                UseDmFogHatchOpacityMask: false, // Skip expensive full-screen offscreen GPU surface on iGPUs
                MaxVideoFps: 15,
                MaxLibVlcDecodeDimension: 1280,
                CapPlateToTvResolution: true);
        }

        return new PerformanceBudget(
            IsEcoEffective: false,
            FogMaxDimension: 2048,
            LightmapMaxDimension: 1024,
            MaxExtraCachedFloors: 1,
            EnableAdjacentFloorPrefetch: true,
            EnableFlickerAnimation: !staticLightsEnabled,
            FlickerIntervalMs: 110,              // ~9 FPS warm candle flicker (zero 60Hz VSync churn)
            PingIntervalMs: 42,                  // ~24 FPS smooth sonar ping
            InteractiveRepaintIntervalMs: 32,    // ~30 FPS crisp interactive response
            UseDmFogHatchOpacityMask: true,
            MaxVideoFps: 24,
            MaxLibVlcDecodeDimension: 1920,
            CapPlateToTvResolution: false);
    }
}
