using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Configuration;
using Newtonsoft.Json;

namespace KeepInMind;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public List<KeptItem> Items { get; set; } = [];

    public List<CustomGroup> Groups { get; set; } = [];

    public List<string> GroupOrder { get; set; } = [];

    public Grouping Grouping { get; set; } = Grouping.Source;

    public SortOrder Sort { get; set; } = SortOrder.Manual;

    public CompletedMode Completed { get; set; } = CompletedMode.InPlace;

    public bool EditMode { get; set; } = true;

    public Vector4 StorageColor { get; set; } = Sources.DefaultStorageColor;

    public Vector4 StorageEnoughColor { get; set; } = Sources.DefaultStorageEnoughColor;

    public Dictionary<Source, Vector4> SourceColors { get; set; } = new(Sources.DefaultColors);

    // The game only knows retainer names once it has loaded them, so they're remembered.
    public List<KnownRetainer> Retainers { get; set; } = [];

    public bool CrystariumDeliveries { get; set; }

    public Guid? DeliveryGroupId { get; set; }

    public Dictionary<ulong, List<DeliveryStep>> Deliveries { get; set; } = [];

    // Ingredients you replaced with their own ingredients; saved under its first name, from when only deliveries had it.
    [JsonProperty("ExpandedDeliveryItems")]
    public HashSet<uint> ExpandedItems { get; set; } = [];
}

public sealed class DeliveryStep
{
    public uint Facet { get; set; }

    public int Rank { get; set; }

    public int Done { get; set; }
}

public sealed class KnownRetainer
{
    public ulong Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class KeptItem
{
    public uint ItemId { get; set; }

    public int Needed { get; set; } = 1;

    public bool Done { get; set; }

    public Vector4? Color { get; set; }

    public Guid? GroupId { get; set; }

    public bool Delivery { get; set; }

    // Shown as its ingredients until your bags hold them all, then as itself to craft.
    public bool AsIngredients { get; set; }

    // Hidden for now, while its ingredients are listed instead.
    public bool ShowingIngredients { get; set; }

    // Listed for an item shown as its ingredients, and kept in step with it.
    public bool Ingredient { get; set; }

    // The items an ingredient row is listed for.
    public uint[]? For { get; set; }

    // The rows an ingredient row is ultimately listed for, through ingredients of ingredients.
    public uint[]? Roots { get; set; }
}

public sealed class CustomGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    public Vector4 Color { get; set; } = new(1f, 1f, 1f, 1f);
}

public enum Grouping
{
    None,
    Source,
    Storage,
}

public enum SortOrder
{
    Manual,
    Name,
    Remaining,
    Inventory,
}

public enum CompletedMode
{
    InPlace,
    Section,
    Hidden,
}
