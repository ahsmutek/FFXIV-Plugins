using System.Collections.Generic;
using Dalamud.Configuration;

namespace Grounded;

public enum TemporaryDuration
{
    NextZone,
    Dismount,
    Cancelled,
}

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool Enabled { get; set; } = true;

    public bool OffAwayFromHome { get; set; }

    public bool ShowInServerBar { get; set; } = true;

    public bool Notify { get; set; } = true;

    public bool FlyingAllowed { get; set; }

    // Keyed by ExVersion row; true = flying allowed.
    public Dictionary<uint, bool> Expansions { get; set; } = new();

    // Keyed by TerritoryType row; true = flying allowed.
    public Dictionary<uint, bool> Zones { get; set; } = new();

    public TemporaryDuration TemporaryDuration { get; set; } = TemporaryDuration.NextZone;
}
