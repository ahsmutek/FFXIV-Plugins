using System.Collections.Generic;
using Dalamud.Configuration;

namespace ClueMage;

public enum DiscoveryMode
{
    Combined,
    Discovery,
    Focused,
    Off,
}

public enum MarkerIcon
{
    Spell,
    Job,
    FramedJob,
    Custom,
}

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public DiscoveryMode Mode { get; set; } = DiscoveryMode.Combined;

    public bool OnAllJobs { get; set; } = true;

    public bool InDuties { get; set; } = true;

    public bool SpellbookLink { get; set; } = true;

    public MarkerIcon MarkerIcon { get; set; } = MarkerIcon.Spell;

    // Game icon for MarkerIcon.Custom.
    public uint CustomMarkerIcon { get; set; } = WorldMarkers.JobIcon;

    public bool ShowNames { get; set; }

    public float MarkerSize { get; set; } = 32f;

    public float MarkerOpacity { get; set; } = 1f;

    // Yalms above the enemy's head.
    public float MarkerHeight { get; set; } = 1f;

    public float MaxDistance { get; set; } = 60f;

    public bool NativeMap { get; set; } = true;

    public bool NativeMinimap { get; set; } = true;

    public bool UnlearnedOnly { get; set; } = true;

    public HashSet<SourceGroup> HiddenGroups { get; set; } = [];

    // ExVersion rows whose sources are left out of the Spells tab.
    public HashSet<uint> HiddenExpansions { get; set; } = [];

    // The Spells tab leaves out duties that can't be queued for yet and zones without an attuned aetheryte.
    public bool ReachableOnly { get; set; }

    // Each character's tracked spells (AozAction rows), by content ID.
    public Dictionary<ulong, HashSet<uint>> Tracked { get; set; } = [];
}
