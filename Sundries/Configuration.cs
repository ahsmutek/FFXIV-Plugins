using System.Numerics;
using Dalamud.Configuration;

namespace Sundries;

public sealed class Configuration : IPluginConfiguration
{
    public static readonly Vector4 DefaultGuideHighlightColor = new(1f, 0.8f, 0.3f, 1f);

    public static readonly Vector4 DefaultFishHighlightColor = new(1f, 0.85f, 0.1f, 1f);

    public int Version { get; set; } = 1;

    public bool GuideHighlightEnabled { get; set; } = true;

    public Vector4 GuideHighlightColor { get; set; } = DefaultGuideHighlightColor;

    public bool MinimapZoomEnabled { get; set; } = true;

    public float MinimapMinimum { get; set; } = 0.25f;

    // Restored when the game resets the minimap; null = within the game's range.
    public float? MinimapZoom { get; set; }

    public bool SmallerCrossEnabled { get; set; } = true;

    public float CrossScale { get; set; } = 0.6f;

    public bool DutyPopJobSwitchEnabled { get; set; } = true;

    public bool FishHighlightEnabled { get; set; } = true;

    public bool FishHighlightAll { get; set; }

    public Vector4 FishHighlightColor { get; set; } = DefaultFishHighlightColor;
}
