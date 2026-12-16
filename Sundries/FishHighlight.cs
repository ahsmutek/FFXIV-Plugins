using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Inventory;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Action = System.Action;

namespace Sundries;

internal sealed class FishHighlight : IModule
{
    private const uint SeafoodCategory = 47;
    private const uint QuestRowOffset = 0x10000;
    private const float FillAlpha = 0.35f;

    // Desynthesis results aren't in the game data; this is every fish Teamcraft knows to give a minion.
    private static readonly HashSet<uint> DesynthsToMinion =
    [
        8761, // Ninja Betta: Assassin Fry
    ];

    private readonly InventorySlots slots;
    private readonly IDataManager data;
    private readonly ExcelSheet<Item> items;
    private readonly HashSet<uint> oceanFish = [];
    private readonly Dictionary<uint, bool> seafood = [];
    private readonly HashSet<uint> questFish = [];
    private readonly Configuration config;
    private readonly Action save;

    private Dictionary<uint, uint[]>? fishByQuest;

    public FishHighlight(IGameGui gameGui, IDataManager data, Configuration config, Action save)
    {
        slots = new InventorySlots(gameGui, data);
        this.data = data;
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
        "so you can see what to sell. Bait and fish a quest in your journal asks for aren't marked.",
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
        UpdateQuestFish();
        foreach (var slot in slots.BagSlots())
        {
            if (!Marked(slot.ItemId))
                continue;
            InventorySlots.DrawFill(drawList, slot, fill);
            InventorySlots.DrawBorder(drawList, slot, border);
        }
    }

    private bool Marked(uint itemId) =>
        !DesynthsToMinion.Contains(itemId) && !questFish.Contains(itemId) &&
        (config.FishHighlightAll ? IsSeafood(itemId) : oceanFish.Contains(itemId));

    private unsafe void UpdateQuestFish()
    {
        questFish.Clear();
        var quests = QuestManager.Instance();
        if (quests == null)
            return;

        fishByQuest ??= FishByQuest();
        foreach (var quest in quests->NormalQuests)
        {
            if (quest.QuestId != 0 && fishByQuest.TryGetValue(quest.QuestId + QuestRowOffset, out var fish))
                questFish.UnionWith(fish);
        }
    }

    // A quest names the fish it takes in its script (RITEM to hand in, QST_GATHERING_ITEM to gather) and, for some
    // allied societies, in its QuestClassJobSupply row.
    private Dictionary<uint, uint[]> FishByQuest()
    {
        var supply = data.GetSubrowExcelSheet<QuestClassJobSupply>();
        var byQuest = new Dictionary<uint, uint[]>();
        var fish = new HashSet<uint>();
        foreach (var quest in data.GetExcelSheet<Quest>())
        {
            fish.Clear();
            foreach (var param in quest.QuestParams)
            {
                if (IsSeafoodRow(param.ScriptArg) && param.ScriptInstruction.ExtractText() is var name &&
                    (name.StartsWith("RITEM", StringComparison.Ordinal) ||
                     name.StartsWith("QST_GATHERING_ITEM", StringComparison.Ordinal)))
                {
                    fish.Add(param.ScriptArg);
                }
            }
            if (supply.TryGetRow(quest.QuestClassJobSupply.RowId, out var supplies))
            {
                foreach (var supplied in supplies)
                {
                    if (IsSeafoodRow(supplied.Item.RowId))
                        fish.Add(supplied.Item.RowId);
                }
            }
            if (fish.Count > 0)
                byQuest[quest.RowId] = [.. fish];
        }
        return byQuest;
    }

    private bool IsSeafood(uint itemId)
    {
        if (!seafood.TryGetValue(itemId, out var found))
            seafood[itemId] = found = IsSeafoodRow(itemId);
        return found;
    }

    private bool IsSeafoodRow(uint itemId) => items.GetRowOrDefault(itemId)?.ItemUICategory.RowId == SeafoodCategory;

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
