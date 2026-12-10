using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Inventory;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Action = System.Action;

namespace Sundries;

internal sealed class FishHighlight : IModule
{
    private const uint SeafoodCategory = 47;
    private const float FillAlpha = 0.35f;

    // Desynthesis results aren't in the game data; this is every fish Teamcraft knows to give a minion.
    private static readonly HashSet<uint> DesynthsToMinion =
    [
        8761, // Ninja Betta: Assassin Fry
    ];

    private readonly InventorySlots slots;
    private readonly ExcelSheet<Item> items;
    private readonly HashSet<uint> oceanFish = [];
    private readonly Dictionary<uint, bool> seafood = [];
    private readonly Configuration config;
    private readonly Action save;

    public FishHighlight(IGameGui gameGui, IDataManager data, Configuration config, Action save)
    {
        slots = new InventorySlots(gameGui, data);
        items = data.GetExcelSheet<Item>();
        this.config = config;
        this.save = save;
        foreach (var spot in data.GetExcelSheet<IKDSpot>())
        {
            AddOceanFish(spot.SpotMain.ValueNullable);
            AddOceanFish(spot.SpotSub.ValueNullable);
        }
    }

    public string Name => "Fish Highlight";

    public string[] Description =>
    [
        "Tints fish from ocean fishing (or all fish) in your bags, saddlebag and retainer,",
        "so you can see what to sell. Bait isn't marked.",
    ];

    public bool Enabled
    {
        get => config.FishHighlightEnabled;
        set => config.FishHighlightEnabled = value;
    }

    public void DrawSettings()
    {
        var all = config.FishHighlightAll;
        if (ImGui.Checkbox("All fish, not just ocean fishing", ref all))
        {
            config.FishHighlightAll = all;
            save();
        }

        var color = config.FishHighlightColor;
        if (Settings.Color("Colour", ref color, Configuration.DefaultFishHighlightColor))
        {
            config.FishHighlightColor = color;
            save();
        }
    }

    public void Draw()
    {
        if (!config.FishHighlightEnabled)
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var border = ImGui.GetColorU32(config.FishHighlightColor);
        var fill = ImGui.GetColorU32(config.FishHighlightColor with { W = FillAlpha });
        foreach (var slot in slots.BagSlots())
        {
            if (!Marked(slot.ItemId))
                continue;
            InventorySlots.DrawFill(drawList, slot, fill);
            InventorySlots.DrawBorder(drawList, slot, border);
        }
    }

    private bool Marked(uint itemId) =>
        !DesynthsToMinion.Contains(itemId) && (config.FishHighlightAll ? IsSeafood(itemId) : oceanFish.Contains(itemId));

    private bool IsSeafood(uint itemId)
    {
        if (!seafood.TryGetValue(itemId, out var found))
            seafood[itemId] = found = items.GetRowOrDefault(itemId)?.ItemUICategory.RowId == SeafoodCategory;
        return found;
    }

    // Ocean spots also list a minion you can fish up, so only seafood counts.
    private void AddOceanFish(FishingSpot? spot)
    {
        if (spot is not { } found)
            return;
        foreach (var item in found.Item)
        {
            if (item.RowId != 0 && IsSeafood(item.RowId))
                oceanFish.Add(item.RowId);
        }
    }
}
