using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.Interop;
using Lumina.Excel.Sheets;

namespace Inventory;

// Each window's sorter lists its items in the order the window shows them, page after page, as VanillaPlus
// reads them. A slot only counts if it also shows that item's icon, so a wrong guess at the page shown leaves
// a slot out rather than pairing it with the wrong item (many items share an icon, so icons alone can't say
// which item a slot holds).
internal sealed unsafe class InventorySlots(IGameGui gameGui, IDataManager data)
{
    // Min and Max are screen positions for ImGui; Scale is the slot's UI scale; Owner is the addon showing it.
    public readonly record struct Slot(uint ItemId, Vector2 Min, Vector2 Max, float Scale, nint Owner);

    public static readonly string[] Grids =
    [
        "InventoryGrid", "InventoryGrid0", "InventoryGrid1",
        "InventoryGrid0E", "InventoryGrid1E", "InventoryGrid2E", "InventoryGrid3E",
        "RetainerGrid", "RetainerGrid0", "RetainerGrid1", "RetainerGrid2", "RetainerGrid3", "RetainerGrid4",
    ];

    private const string Saddlebag = "InventoryBuddy";
    private const float BorderThickness = 2f;
    private const float BorderRounding = 6f;

    private static readonly List<(Vector2 Min, Vector2 Max)> clips = [];

    private readonly Dictionary<uint, uint> icons = [];
    private readonly List<Slot> slots = [];

    // Bag, retainer and saddlebag slots holding an item, reused from call to call.
    public List<Slot> BagSlots()
    {
        slots.Clear();
        var module = ItemOrderModule.Instance();
        var inventory = InventoryManager.Instance();
        if (module == null || inventory == null)
            return slots;

        foreach (var name in Grids)
        {
            var grid = Addon<AddonInventoryGrid>(name);
            if (grid == null || Page(grid, name) is not { } page)
                continue;
            var sorter = name.StartsWith("Retainer") ? module->GetActiveRetainerSorter() : module->InventorySorter;
            Add(slots, &grid->AtkUnitBase, grid->Slots, page * grid->Slots.Length, sorter);
        }

        // Both pages in one window, the premium saddlebag on its second tab.
        if (Addon<AddonInventoryBuddy>(Saddlebag) is var buddy && buddy != null)
        {
            var premium = buddy->Tabs.Length > 1 && buddy->Tabs[1].Value != null && buddy->Tabs[1].Value->IsSelected;
            Add(slots, &buddy->AtkUnitBase, buddy->Slots, 0, premium ? module->PremiumSaddleBagSorter : module->SaddleBagSorter);
        }
        return slots;
    }

    // Adds a window's shown slots holding the item its sorter puts there, the first at sorter index first.
    public void Add(List<Slot> into, AtkUnitBase* addon, Span<Pointer<AtkComponentDragDrop>> window, int first,
                    ItemOrderModuleSorter* sorter)
    {
        var inventory = InventoryManager.Instance();
        if (sorter == null || inventory == null)
            return;

        for (var i = 0; i < window.Length; i++)
        {
            var slot = window[i].Value;
            if (slot == null || slot->OwnerNode == null)
                continue;
            var itemId = ItemAt(inventory, sorter, first + i);
            if (itemId == 0 || IconOf(slot) != Icon(itemId))
                continue;

            if (Bounds(addon, slot, itemId) is { } found)
                into.Add(found);
        }
    }

    // Where a slot is on screen, or null while it's hidden.
    public static Slot? Bounds(AtkUnitBase* addon, AtkComponentDragDrop* slot, uint itemId) =>
        Bounds(addon, &slot->OwnerNode->AtkResNode, itemId);

    public static Slot? Bounds(AtkUnitBase* addon, AtkResNode* node, uint itemId)
    {
        if (!Shown(node))
            return null;
        var scale = addon->Scale * node->ScaleX;
        var min = ImGui.GetMainViewport().Pos + new Vector2(node->ScreenX, node->ScreenY);
        var max = min + new Vector2(node->Width, node->Height) * scale;
        return new Slot(itemId, min, max, scale, (nint)addon);
    }

    // inset counts border widths, so a second border can sit inside the first.
    public static void DrawBorder(ImDrawListPtr drawList, Slot slot, uint color, int inset = 0)
    {
        var offset = new Vector2(inset * BorderThickness * slot.Scale);
        foreach (var (min, max) in Uncovered(slot))
        {
            drawList.PushClipRect(min, max, true);
            drawList.AddRect(slot.Min + offset, slot.Max - offset, color, BorderRounding * slot.Scale, ImDrawFlags.None,
                             BorderThickness * slot.Scale);
            drawList.PopClipRect();
        }
    }

    public static void DrawFill(ImDrawListPtr drawList, Slot slot, uint color)
    {
        foreach (var (min, max) in Uncovered(slot))
        {
            drawList.PushClipRect(min, max, true);
            drawList.AddRectFilled(slot.Min, slot.Max, color, BorderRounding * slot.Scale);
            drawList.PopClipRect();
        }
    }

    // HQ icons are 1,000,000 on.
    public static uint IconOf(AtkComponentDragDrop* slot) => (uint)Math.Max(0, slot->GetIconId()) % 1_000_000;

    public uint Icon(uint itemId)
    {
        if (!icons.TryGetValue(itemId, out var icon))
            icons[itemId] = icon = data.GetExcelSheet<Item>().GetRowOrDefault(itemId)?.Icon ?? 0;
        return icon;
    }

    public static uint ItemAt(InventoryManager* inventory, ItemOrderModuleSorter* sorter, int index)
    {
        if (index < 0 || index >= sorter->Items.LongCount)
            return 0;
        var entry = sorter->Items[index].Value;
        if (entry == null)
            return 0;
        var container = inventory->GetInventoryContainer(sorter->InventoryType + entry->Page);
        var item = container == null ? null : container->GetInventorySlot(entry->Slot);
        return item == null ? 0 : item->GetBaseItemId();
    }

    public T* Addon<T>(string name) where T : unmanaged
    {
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsVisible && addon->Alpha > 0 ? (T*)addon : null;
    }

    public static bool Shown(AtkResNode* node)
    {
        for (; node != null; node = node->ParentNode)
        {
            if (!node->IsVisible() || node->Alpha_2 == 0)
                return false;
        }
        return true;
    }

    public static bool Covered(Slot slot) => Cover((AtkUnitBase*)slot.Owner, slot.Min, slot.Max) != null;

    // Game windows draw under ImGui, so marks are clipped to these pieces of the screen, which leave out every game
    // window drawn above the owner that overlaps min..max. The pieces don't overlap, so a see-through fill isn't
    // blended twice. Reused from call to call.
    public static List<(Vector2 Min, Vector2 Max)> Uncovered(AtkUnitBase* owner, Vector2 min, Vector2 max)
    {
        var viewport = ImGui.GetMainViewport();
        clips.Clear();
        clips.Add((viewport.Pos, viewport.Pos + viewport.Size));
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null || owner == null)
            return clips;

        var list = &manager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < list->Count; i++)
        {
            if (CoverBounds(list->Entries[i].Value, owner) is { } cover && Overlaps(cover.Min, cover.Max, min, max))
                Cut(cover.Min, cover.Max);
        }
        return clips;
    }

    // A border's stroke straddles the slot's edge.
    public static List<(Vector2 Min, Vector2 Max)> Uncovered(Slot slot)
    {
        var stroke = new Vector2(BorderThickness * slot.Scale / 2);
        return Uncovered((AtkUnitBase*)slot.Owner, slot.Min - stroke, slot.Max + stroke);
    }

    private static void Cut(Vector2 coverMin, Vector2 coverMax)
    {
        for (var i = clips.Count - 1; i >= 0; i--)
        {
            var (min, max) = clips[i];
            if (!Overlaps(coverMin, coverMax, min, max))
                continue;
            clips.RemoveAt(i);
            var top = MathF.Max(min.Y, coverMin.Y);
            var bottom = MathF.Min(max.Y, coverMax.Y);
            if (coverMin.Y > min.Y)
                clips.Add((min, new Vector2(max.X, coverMin.Y)));
            if (coverMax.Y < max.Y)
                clips.Add((new Vector2(min.X, coverMax.Y), max));
            if (coverMin.X > min.X)
                clips.Add((new Vector2(min.X, top), new Vector2(coverMin.X, bottom)));
            if (coverMax.X < max.X)
                clips.Add((new Vector2(coverMax.X, top), new Vector2(max.X, bottom)));
        }
    }

    private static AtkUnitBase* Cover(AtkUnitBase* owner, Vector2 min, Vector2 max)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null || owner == null)
            return null;

        var list = &manager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < list->Count; i++)
        {
            var cover = list->Entries[i].Value;
            if (CoverBounds(cover, owner) is { } bounds && Overlaps(bounds.Min, bounds.Max, min, max))
                return cover;
        }
        return null;
    }

    // Where a game window drawn above owner is on screen, or null when it can't hide owner's slots.
    private static (Vector2 Min, Vector2 Max)? CoverBounds(AtkUnitBase* cover, AtkUnitBase* owner)
    {
        if (cover == null || cover == owner || cover->RootNode == null || !cover->IsVisible || cover->Alpha == 0 ||
            !Above(cover, owner) || Related(cover, owner))
            return null;
        var viewport = ImGui.GetMainViewport();
        var min = viewport.Pos + new Vector2(cover->X, cover->Y);
        var size = new Vector2(cover->RootNode->Width, cover->RootNode->Height) * cover->Scale;
        // Full-screen layers such as screen text and fades are see-through.
        if (size.X >= viewport.Size.X * 0.9f && size.Y >= viewport.Size.Y * 0.9f)
            return null;
        return (min, min + size);
    }

    private static bool Overlaps(Vector2 aMin, Vector2 aMax, Vector2 bMin, Vector2 bMax) =>
        aMin.X < bMax.X && aMax.X > bMin.X && aMin.Y < bMax.Y && aMax.Y > bMin.Y;

    // The draw order runs across depth layers, front first: the cursor's is lowest.
    private static bool Above(AtkUnitBase* a, AtkUnitBase* b) => a->DrawOrderIndex < b->DrawOrderIndex;

    // A bag grid's window frame and its other grids hold it rather than cover it.
    private static bool Related(AtkUnitBase* a, AtkUnitBase* b) =>
        a->Id == b->ParentId || b->Id == a->ParentId || (a->ParentId != 0 && a->ParentId == b->ParentId);

    // For the plugins' debug commands: what each bag window shows, and the page it's taken to show.
    public void Dump(IPluginLog log)
    {
        foreach (var name in (string[])[.. Grids, Saddlebag])
        {
            var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
            if (addon == null)
                continue;
            var window = name == Saddlebag ? ((AddonInventoryBuddy*)addon)->Slots : ((AddonInventoryGrid*)addon)->Slots;
            var page = name == Saddlebag ? 0 : Page((AddonInventoryGrid*)addon, name);
            var shown = new List<string>();
            foreach (var pointer in window)
            {
                if (pointer.Value != null && shown.Count < 6)
                    shown.Add(pointer.Value->GetIconId().ToString());
            }
            var cover = "none";
            if (window.Length > 0 && window[0].Value is var first && first != null && first->OwnerNode != null)
            {
                var node = &first->OwnerNode->AtkResNode;
                var min = ImGui.GetMainViewport().Pos + new Vector2(node->ScreenX, node->ScreenY);
                var by = Cover(addon, min, min + new Vector2(node->Width, node->Height) * addon->Scale);
                if (by != null)
                    cover = $"{by->NameString} {by->DepthLayer}/{by->DrawOrderIndex} id {by->Id} parent {by->ParentId}";
            }
            log.Information($"{name}: visible {addon->IsVisible}, at {addon->X},{addon->Y}, tab {Tab(addon)}, " +
                            $"page {page?.ToString() ?? "hidden"}, {window.Length} slots, first icons {string.Join(" ", shown)}, " +
                            $"layer/order {addon->DepthLayer}/{addon->DrawOrderIndex} id {addon->Id} parent {addon->ParentId}, " +
                            $"first slot covered by {cover}");
        }

        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return;
        var list = &manager->AtkUnitManager.AllLoadedUnitsList;
        var visible = new List<string>();
        for (var i = 0; i < list->Count; i++)
        {
            var unit = list->Entries[i].Value;
            if (unit != null && unit->IsVisible && unit->Alpha > 0)
                visible.Add($"{unit->NameString} {unit->DepthLayer}/{unit->DrawOrderIndex}");
        }
        log.Information($"Visible windows (layer/order): {string.Join(", ", visible)}");
    }

    // The page a grid shows, or null when it's hidden behind another. The small windows show one page per
    // tab; the large bag window two per tab; the large retainer window keeps all five page grids open and
    // "visible", stacked two to a tab, and shows only the tab's pair.
    private static int? Page(AddonInventoryGrid* grid, string name)
    {
        var tab = Tab(&grid->AtkUnitBase);
        return name switch
        {
            "InventoryGrid" or "RetainerGrid" => tab,
            "InventoryGrid0" => tab * 2,
            "InventoryGrid1" => tab * 2 + 1,
            _ when name.StartsWith("RetainerGrid") && name[^1] - '0' is var page =>
                tab == null || tab == page / 2 ? page : null,
            // InventoryGrid0E–3E stay "visible" behind the expanded window's key items tab.
            _ => tab is null or 0 ? name[^2] - '0' : null,
        };
    }

    public static int? Tab(AtkUnitBase* grid)
    {
        var manager = RaptureAtkUnitManager.Instance();
        var parent = manager == null || grid->ParentId == 0 ? null : manager->GetAddonById(grid->ParentId);
        if (parent == null)
            return null;
        return parent->NameString switch
        {
            "Inventory" => ((AddonInventory*)parent)->TabIndex,
            "InventoryLarge" => ((AddonInventoryLarge*)parent)->TabIndex,
            "InventoryExpansion" => ((AddonInventoryExpansion*)parent)->TabIndex,
            "InventoryRetainer" => ((AddonInventoryRetainer*)parent)->TabIndex,
            "InventoryRetainerLarge" => ((AddonInventoryRetainerLarge*)parent)->TabIndex,
            _ => null,
        };
    }
}
