using System.Text.Json.Serialization;
using DiceChaosDisplay.ViewModels;

namespace DiceChaosDisplay.Models;

#region JSON Schema DTOs (dcvtt-manifest-v1.schema.json)

public sealed class DcvttManifestV1
{
    [JsonPropertyName("format")]
    public string Format { get; set; } = "";

    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; set; } = "";

    [JsonPropertyName("generator")]
    public DcvttGeneratorInfo? Generator { get; set; }

    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "battlemap";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "";

    [JsonPropertyName("thumbnail")]
    public string Thumbnail { get; set; } = "";

    [JsonPropertyName("plateMode")]
    public string PlateMode { get; set; } = "separate";

    [JsonPropertyName("imageFormat")]
    public string ImageFormat { get; set; } = "webp";

    [JsonPropertyName("sourceDcmap")]
    public string? SourceDcmap { get; set; }

    [JsonPropertyName("canvas")]
    public DcvttCanvas? Canvas { get; set; }

    [JsonPropertyName("lighting")]
    public DcvttLighting? Lighting { get; set; }

    [JsonPropertyName("activeLevelId")]
    public string ActiveLevelId { get; set; } = "";

    [JsonPropertyName("levels")]
    public List<DcvttLevelEntry> Levels { get; set; } = new();

    [JsonPropertyName("world")]
    public DcvttWorldMeta? World { get; set; }
}

public sealed class DcvttGeneratorInfo
{
    [JsonPropertyName("app")]
    public string App { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("exportedAt")]
    public string ExportedAt { get; set; } = "";
}

public sealed class DcvttCanvas
{
    [JsonPropertyName("widthCells")]
    public double WidthCells { get; set; }

    [JsonPropertyName("heightCells")]
    public double HeightCells { get; set; }

    [JsonPropertyName("pixelWidth")]
    public int PixelWidth { get; set; }

    [JsonPropertyName("pixelHeight")]
    public int PixelHeight { get; set; }

    [JsonPropertyName("pixelsPerCell")]
    public double PixelsPerCell { get; set; }

    [JsonPropertyName("cellScaleValue")]
    public double CellScaleValue { get; set; } = 5.0;

    [JsonPropertyName("cellScaleUnit")]
    public string CellScaleUnit { get; set; } = "ft";

    [JsonPropertyName("grid")]
    public DcvttGridInfo? Grid { get; set; }

    [JsonPropertyName("tvCalibration")]
    public DcvttTvCalibration? TvCalibration { get; set; }
}

public sealed class DcvttGridInfo
{
    [JsonPropertyName("baked")]
    public bool Baked { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "square";

    [JsonPropertyName("colorHex")]
    public string ColorHex { get; set; } = "#FFFFFF";

    [JsonPropertyName("opacity")]
    public double Opacity { get; set; } = 0.25;
}

public sealed class DcvttTvCalibration
{
    [JsonPropertyName("diagonalInches")]
    public double DiagonalInches { get; set; }

    [JsonPropertyName("resolutionWidth")]
    public int ResolutionWidth { get; set; }

    [JsonPropertyName("resolutionHeight")]
    public int ResolutionHeight { get; set; }

    [JsonPropertyName("exactPpi")]
    public double ExactPpi { get; set; }
}

public sealed class DcvttLighting
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("activePresetId")]
    public string ActivePresetId { get; set; } = "";

    [JsonPropertyName("ambientColorHex")]
    public string AmbientColorHex { get; set; } = "#101828";

    [JsonPropertyName("ambientIntensity")]
    public double AmbientIntensity { get; set; } = 0.45;

    [JsonPropertyName("shadowSoftness")]
    public double ShadowSoftness { get; set; } = 0.5;

    [JsonPropertyName("presets")]
    public List<DcvttLightingPreset> Presets { get; set; } = new();
}

public sealed class DcvttLightingPreset
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("ambientColorHex")]
    public string AmbientColorHex { get; set; } = "#101828";

    [JsonPropertyName("ambientIntensity")]
    public double AmbientIntensity { get; set; } = 0.45;
}

public sealed class DcvttLevelEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("order")]
    public int Order { get; set; }

    [JsonPropertyName("shortCode")]
    public string ShortCode { get; set; } = "1F";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "ground";

    [JsonPropertyName("elevationFt")]
    public double ElevationFt { get; set; }

    [JsonPropertyName("elevationTopFt")]
    public double ElevationTopFt { get; set; } = 12.0;

    [JsonPropertyName("isTransparent")]
    public bool IsTransparent { get; set; }

    [JsonPropertyName("defaultVisible")]
    public bool DefaultVisible { get; set; }

    [JsonPropertyName("accentColorHex")]
    public string? AccentColorHex { get; set; }

    [JsonPropertyName("images")]
    public DcvttLevelImages? Images { get; set; }

    [JsonPropertyName("vtt")]
    public DcvttLevelVtt? Vtt { get; set; }

    [JsonPropertyName("dmNotes")]
    public List<DcvttDmNote>? DmNotes { get; set; }
}

public sealed class DcvttLevelImages
{
    [JsonPropertyName("player")]
    public string Player { get; set; } = "";

    [JsonPropertyName("daylight")]
    public string? Daylight { get; set; }

    [JsonPropertyName("dmReference")]
    public string? DmReference { get; set; }

    [JsonPropertyName("ghost")]
    public string? Ghost { get; set; }
}

public sealed class DcvttLevelVtt
{
    [JsonPropertyName("walls")]
    public List<DcvttWallSegment> Walls { get; set; } = new();

    [JsonPropertyName("portals")]
    public List<DcvttPortal> Portals { get; set; } = new();

    [JsonPropertyName("lights")]
    public List<DcvttLight> Lights { get; set; } = new();
}

public sealed class DcvttPoint2D
{
    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }
}

public sealed class DcvttWallSegment
{
    [JsonPropertyName("a")]
    public DcvttPoint2D A { get; set; } = new();

    [JsonPropertyName("b")]
    public DcvttPoint2D B { get; set; } = new();

    [JsonPropertyName("blocksLight")]
    public bool BlocksLight { get; set; } = true;

    [JsonPropertyName("blocksMove")]
    public bool BlocksMove { get; set; } = true;

    [JsonPropertyName("source")]
    public string Source { get; set; } = "wall";
}

public sealed class DcvttPortal
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "door";

    [JsonPropertyName("position")]
    public DcvttPoint2D Position { get; set; } = new();

    [JsonPropertyName("bounds")]
    public List<DcvttPoint2D> Bounds { get; set; } = new();

    [JsonPropertyName("rotationRad")]
    public double RotationRad { get; set; }

    [JsonPropertyName("widthCells")]
    public double WidthCells { get; set; } = 1.0;

    [JsonPropertyName("closed")]
    public bool Closed { get; set; }

    [JsonPropertyName("locked")]
    public bool Locked { get; set; }

    [JsonPropertyName("blocksLightWhenClosed")]
    public bool BlocksLightWhenClosed { get; set; } = true;

    [JsonPropertyName("swingInvert")]
    public bool? SwingInvert { get; set; }

    [JsonPropertyName("hingeFlip")]
    public bool? HingeFlip { get; set; }
}

public sealed class DcvttLight
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("position")]
    public DcvttPoint2D Position { get; set; } = new();

    [JsonPropertyName("range")]
    public double Range { get; set; } = 4.0;

    [JsonPropertyName("intensity")]
    public double Intensity { get; set; } = 1.0;

    [JsonPropertyName("colorHex")]
    public string ColorHex { get; set; } = "#FFB854";

    [JsonPropertyName("castShadows")]
    public bool CastShadows { get; set; } = true;

    [JsonPropertyName("coneAngleDeg")]
    public double ConeAngleDeg { get; set; } = 360.0;

    [JsonPropertyName("directionRad")]
    public double DirectionRad { get; set; }

    [JsonPropertyName("flicker")]
    public bool Flicker { get; set; }
}

public sealed class DcvttDmNote
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("pinNumber")]
    public int PinNumber { get; set; }

    [JsonPropertyName("floorNumber")]
    public int FloorNumber { get; set; }

    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }

    [JsonPropertyName("badge")]
    public string Badge { get; set; } = "NOTE";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("body")]
    public string Body { get; set; } = "";

    [JsonPropertyName("readAloud")]
    public string? ReadAloud { get; set; }

    [JsonPropertyName("aliases")]
    public List<string>? Aliases { get; set; }

    [JsonPropertyName("tags")]
    public List<string>? Tags { get; set; }

    [JsonPropertyName("colorHex")]
    public string ColorHex { get; set; } = "#FFD166";

    [JsonPropertyName("revealedToPlayers")]
    public bool RevealedToPlayers { get; set; }

    [JsonPropertyName("linkedDocId")]
    public string? LinkedDocId { get; set; }
}

public sealed class DcvttWorldMeta
{
    [JsonPropertyName("themeId")]
    public string ThemeId { get; set; } = "";

    [JsonPropertyName("scaleBar")]
    public DcvttScaleBar? ScaleBar { get; set; }

    [JsonPropertyName("travelMode")]
    public string? TravelMode { get; set; }

    [JsonPropertyName("travelCustomMilesPerDay")]
    public double? TravelCustomMilesPerDay { get; set; }

    [JsonPropertyName("subMapPins")]
    public List<DcvttSubMapPin> SubMapPins { get; set; } = new();

    [JsonPropertyName("labels")]
    public List<DcvttWorldLabel> Labels { get; set; } = new();
}

public sealed class DcvttScaleBar
{
    [JsonPropertyName("unit")]
    public string Unit { get; set; } = "miles";

    [JsonPropertyName("milesPerCell")]
    public double MilesPerCell { get; set; } = 6.0;
}

public sealed class DcvttSubMapPin
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }

    [JsonPropertyName("targetKind")]
    public string TargetKind { get; set; } = "";

    [JsonPropertyName("targetDocId")]
    public string? TargetDocId { get; set; }

    [JsonPropertyName("linkedDocTitle")]
    public string? LinkedDocTitle { get; set; }

    [JsonPropertyName("colorHex")]
    public string ColorHex { get; set; } = "#00E5FF";

    [JsonPropertyName("levelId")]
    public string? LevelId { get; set; }

    [JsonPropertyName("dmOnly")]
    public bool DmOnly { get; set; }

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    [JsonPropertyName("aliases")]
    public List<string>? Aliases { get; set; }
}

public sealed class DcvttWorldLabel
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }

    [JsonPropertyName("category")]
    public string Category { get; set; } = "";

    [JsonPropertyName("dmOnly")]
    public bool DmOnly { get; set; }

    [JsonPropertyName("levelId")]
    public string? LevelId { get; set; }
}

#endregion

#region Runtime Pixel-Space Models & Campaign Persistence

public readonly record struct RuntimeWallSegment(
    Point2D A,
    Point2D B,
    bool BlocksLight,
    bool BlocksMove,
    string Source);

public sealed class RuntimePortalModel : ObservableObject
{
    private bool _closed;
    private bool _locked;
    private bool _blocksLightWhenClosed = true;

    public required string Id { get; init; }
    public required string Kind { get; init; }
    public Point2D Position { get; init; }
    public Point2D BoundA { get; init; }
    public Point2D BoundB { get; init; }
    public double RotationRad { get; init; }
    public double WidthPx { get; init; }
    public bool SwingInvert { get; init; }
    public bool HingeFlip { get; init; }

    public bool Closed
    {
        get => _closed;
        set => SetProperty(ref _closed, value);
    }

    public bool Locked
    {
        get => _locked;
        set => SetProperty(ref _locked, value);
    }

    public bool BlocksLightWhenClosed
    {
        get => _blocksLightWhenClosed;
        set => SetProperty(ref _blocksLightWhenClosed, value);
    }
}

public sealed class RuntimeLightModel
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public Point2D Position { get; init; }
    public double RangeCells { get; init; }
    public double RangePx { get; init; }
    public double Intensity { get; init; } = 1.0;
    public string ColorHex { get; init; } = "#FFB854";
    public bool CastShadows { get; init; } = true;
    public double ConeAngleDeg { get; init; } = 360.0;
    public double DirectionRad { get; init; }
    public bool Flicker { get; init; }
}

public sealed class DcvttFloorStatePersistence
{
    public string? FogMaskPngBase64 { get; set; }
    public bool? IncludeExteriorInLos { get; set; }
    public Dictionary<string, bool> PortalClosedStates { get; set; } = new();
    public Dictionary<string, bool> PortalLockedStates { get; set; } = new();
    public Dictionary<string, bool> PortalBlocksLightStates { get; set; } = new();
}

#endregion
