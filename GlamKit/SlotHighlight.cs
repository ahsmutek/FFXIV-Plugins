using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.Interop;
using Icons;
using Inventory;
using Lumina.Excel.Sheets;

namespace GlamKit;

internal sealed unsafe class SlotHighlight
{
    private const float IconGap = 8f;
    private const float IconOutlineMargin = 1f;
    private const float RemovalIconShare = 0.45f;
    private const uint RemovalIconBacking = 0xC0000000;

    private const string Armoury = "ArmouryBoard";

    private readonly IGameGui gameGui;
    private readonly IDataManager data;
    private readonly Configuration config;
    private readonly JobLevels jobLevels;
    private readonly Wardrobe wardrobe;
    private readonly InventorySlots slots;
    private readonly Dictionary<uint, string> names = [];

    public SlotHighlight(IGameGui gameGui, IDataManager data, Configuration config, JobLevels jobLevels, Wardrobe wardrobe)
    {
        this.gameGui = gameGui;
        this.data = data;
        this.config = config;
        this.jobLevels = jobLevels;
        this.wardrobe = wardrobe;
        slots = new InventorySlots(gameGui, data);
    }

    public void Draw()
    {
        var anyGlam = config.GlamKeeperEnabled && config.Items.Count > 0;
        var anyLater = config.KeepForLaterEnabled && config.LaterItems.Count > 0;
        var anyWish = config.WishlistEnabled && config.WishItems.Count > 0;
        var anyRemoval = config.RemovalEnabled && wardrobe.MarkedForRemoval.Count > 0;
        if (!anyGlam && !anyLater && !anyWish && !anyRemoval && !config.OutgrownEnabled)
            return;

        var found = slots.BagSlots();
        if (slots.Addon<AddonArmouryBoard>(Armoury) is var armoury && armoury != null &&
            ArmourySorter(armoury) is var armourySorter && armourySorter != null)
        {
            slots.Add(found, &armoury->AtkUnitBase, armoury->Slots, 0, armourySorter);
        }
        DrawBorders(found);

        foreach (var name in ItemLists.Addons.Concat(ItemLists.Shops))
            DrawItemList(name);
        DrawVentureReport();
        if (!anyRemoval)
            return;
        DrawDresser();
        DrawPlate();
    }

    private void DrawDresser()
    {
        var addon = slots.Addon<AddonMiragePrismPrismBox>(ItemLists.Dresser);
        var agent = AgentMiragePrismPrismBox.Instance();
        if (addon == null || agent == null || agent->Data == null)
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var color = ImGui.GetColorU32(config.RemovalColor);
        var itemSlots = addon->ItemSlots;
        for (var i = 0; i < itemSlots.Length; i++)
        {
            var itemId = ItemLists.DresserItemAt(i);
            if (!wardrobe.IsMarkedForRemoval(itemId))
                continue;
            ref readonly var slot = ref itemSlots[i];
            if (!ShowsItem(slot, itemId))
                continue;
            if (InventorySlots.Bounds(&addon->AtkUnitBase, &slot.SlotIcon->AtkResNode, itemId) is { } bounds)
                DrawIconOutline(drawList, bounds, color);
        }
    }

    public bool DresserSlotShows(AddonMiragePrismPrismBox* addon, int slot, uint itemId) =>
        ShowsItem(addon->ItemSlots[slot], itemId);

    private bool ShowsItem(in AddonMiragePrismPrismBox.ItemSlot slot, uint itemId) =>
        slot.SlotIcon != null && InventorySlots.Shown(&slot.SlotIcon->AtkResNode) &&
        ImageIcon(slot.SlotIcon) == slots.Icon(itemId);

    private static uint ImageIcon(AtkImageNode* image)
    {
        var parts = image->PartsList;
        if (parts == null || parts->Parts == null || image->PartId >= parts->PartCount)
            return 0;
        var asset = parts->Parts[image->PartId].UldAsset;
        if (asset == null || asset->AtkTexture.TextureType != TextureType.Resource || asset->AtkTexture.Resource == null)
            return 0;
        return asset->AtkTexture.Resource->IconId % 1_000_000;
    }

    private void DrawPlate()
    {
        var addon = slots.Addon<AtkUnitBase>(ItemLists.Plate);
        var agent = AgentMiragePrismMiragePlate.Instance();
        if (addon == null || agent == null || agent->Data == null)
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var color = ImGui.GetColorU32(config.RemovalColor);
        var items = agent->Data->CurrentItems;
        for (var i = 0; i < items.Length; i++)
        {
            var itemId = ItemTooltip.SplitItemId(items[i].ItemId).Id;
            if (!wardrobe.IsMarkedForRemoval(itemId))
                continue;
            var iconId = slots.Icon(itemId);
            if (IconSharedOnPlate(items, itemId, iconId))
                continue;
            var node = NodeShowingIcon(&addon->UldManager, iconId);
            if (node != null && InventorySlots.Bounds(addon, node, itemId) is { } bounds)
                DrawIconOutline(drawList, bounds, color);
        }
    }

    private static AtkResNode* NodeShowingIcon(AtkUldManager* uld, uint iconId)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || !node->IsVisible())
                continue;
            if (node->Type == NodeType.Image && ImageIcon((AtkImageNode*)node) == iconId)
                return node;
            if ((ushort)node->Type < 1000)
                continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
                continue;
            var type = component->GetComponentType();
            if ((type == ComponentType.DragDrop && InventorySlots.IconOf((AtkComponentDragDrop*)component) == iconId) ||
                (type == ComponentType.Icon && ((AtkComponentIcon*)component)->IconId % 1_000_000 == iconId))
                return node;
            if (NodeShowingIcon(&component->UldManager, iconId) is var found && found != null)
                return found;
        }
        return null;
    }

    private bool IconSharedOnPlate(Span<AgentMiragePrismMiragePlateData.MiragePlateItem> items, uint itemId, uint iconId)
    {
        foreach (ref readonly var other in items)
        {
            var otherId = ItemTooltip.SplitItemId(other.ItemId).Id;
            if (otherId != 0 && otherId != itemId && slots.Icon(otherId) == iconId)
                return true;
        }
        return false;
    }

    private static void DrawIconOutline(ImDrawListPtr drawList, InventorySlots.Slot icon, uint color)
    {
        var margin = new Vector2(IconOutlineMargin * icon.Scale);
        InventorySlots.DrawBorder(drawList, icon with { Min = icon.Min - margin, Max = icon.Max + margin }, color);
    }

    public static (Vector2 Min, Vector2 Max) RemovalIconRect(InventorySlots.Slot slot)
    {
        var size = (slot.Max.X - slot.Min.X) * RemovalIconShare;
        var min = new Vector2(slot.Max.X - size, slot.Min.Y);
        return (min, min + new Vector2(size));
    }

    public static void DrawRemovalIcon(ImDrawListPtr drawList, InventorySlots.Slot slot, uint color)
    {
        var (min, max) = RemovalIconRect(slot);
        drawList.AddRectFilled(min, max, RemovalIconBacking, (max.X - min.X) / 4);
        TablerIcons.DrawAt(drawList, TablerIcon.Trash, min, max.X - min.X, color);
    }

    private void DrawBorders(List<InventorySlots.Slot> found)
    {
        var drawList = ImGui.GetBackgroundDrawList();
        var color = ImGui.GetColorU32(config.KeeperColor);
        var laterColor = ImGui.GetColorU32(config.LaterColor);
        var outgrownColor = ImGui.GetColorU32(config.OutgrownColor);
        foreach (var slot in found)
        {
            var glam = KeptForGlam(slot.ItemId);
            var later = KeptForLater(slot.ItemId);
            if (glam)
                InventorySlots.DrawBorder(drawList, slot, color);
            if (later)
                InventorySlots.DrawBorder(drawList, slot, laterColor, glam ? 1 : 0);
            if (Outgrown(slot.ItemId))
                InventorySlots.DrawBorder(drawList, slot, outgrownColor);
        }
    }

    // Anything kept or wished for is wanted, whatever its stats, even with those features off.
    private bool Outgrown(uint itemId) =>
        config.OutgrownEnabled && !config.IsKept(itemId) && !config.IsKeptForLater(itemId) && !config.IsWished(itemId) &&
        jobLevels.IsOutgrown(itemId);

    private void DrawItemList(string addonName)
    {
        var addon = slots.Addon<AtkUnitBase>(addonName);
        var list = addon == null ? null : List(addon);
        if (list == null)
            return;
        var glamNames = config.GlamKeeperEnabled ? Names(config.Items) : [];
        var laterNames = config.KeepForLaterEnabled ? Names(config.LaterItems) : [];
        var wishNames = config.WishlistEnabled ? Names(config.WishItems) : [];
        var removalNames = config.RemovalEnabled && ItemLists.ListsRemoval(addonName) ? Names(wardrobe.MarkedForRemoval) : [];
        if (glamNames.Count == 0 && laterNames.Count == 0 && wishNames.Count == 0 && removalNames.Count == 0)
            return;
        var kept = glamNames.Union(laterNames).Union(wishNames).Union(removalNames).ToHashSet();

        var offset = ImGui.GetMainViewport().Pos;
        var drawList = ImGui.GetBackgroundDrawList();
        var listNode = &list->OwnerNode->AtkResNode;
        var clipMin = offset + new Vector2(listNode->ScreenX, listNode->ScreenY);
        var clipMax = clipMin + new Vector2(listNode->Width, listNode->Height) * addon->Scale;
        drawList.PushClipRect(clipMin, clipMax, true);
        foreach (var row in Rows(list))
        {
            var name = NameNode(&row.Value->AtkComponentButton.AtkComponentBase.UldManager, kept);
            if (name == null || !InventorySlots.Shown(&name->AtkResNode))
                continue;

            ushort width, height;
            name->GetTextDrawSize(&width, &height, null, 0, -1, false);
            var scale = addon->Scale * name->AtkResNode.ScaleX;
            var size = height * scale;
            var min = offset + new Vector2(name->AtkResNode.ScreenX + (width + IconGap) * scale,
                                           name->AtkResNode.ScreenY + (name->AtkResNode.Height * scale - size) / 2);
            var text = ItemLists.Plain(name);
            DrawMarks(drawList, addon, min, size, IconGap * scale, glamNames.Contains(text), laterNames.Contains(text),
                      wishNames.Contains(text), removalNames.Contains(text));
        }
        drawList.PopClipRect();
    }

    // The venture report shows its rewards as icons only, so a kept reward gets its marks beside its icon.
    private void DrawVentureReport()
    {
        var addon = slots.Addon<AtkUnitBase>(ItemLists.VentureReport);
        var agent = AgentRetainerTask.Instance();
        if (addon == null || agent == null)
            return;

        var offset = ImGui.GetMainViewport().Pos;
        var drawList = ImGui.GetBackgroundDrawList();
        foreach (var reward in agent->RetainerData.RewardItemIds)
        {
            var itemId = reward % 1_000_000;
            var glam = KeptForGlam(itemId);
            var later = KeptForLater(itemId);
            var wished = Wished(itemId);
            if (!glam && !later && !wished)
                continue;
            var icon = IconNode(&addon->UldManager, slots.Icon(itemId));
            if (icon == null || icon->OwnerNode == null || !InventorySlots.Shown(&icon->OwnerNode->AtkResNode))
                continue;

            var node = &icon->OwnerNode->AtkResNode;
            var scale = addon->Scale * node->ScaleX;
            var size = node->Height * scale / 2;
            var min = offset + new Vector2(node->ScreenX + (node->Width + IconGap) * scale,
                                           node->ScreenY + (node->Height * scale - size) / 2);
            DrawMarks(drawList, addon, min, size, IconGap * scale, glam, later, wished, false);
        }
    }

    private void DrawMarks(ImDrawListPtr drawList, AtkUnitBase* owner, Vector2 min, float size, float gap, bool glam,
                           bool later, bool wished, bool removal)
    {
        var count = (glam ? 1 : 0) + (later ? 1 : 0) + (wished ? 1 : 0) + (removal ? 1 : 0);
        if (count == 0)
            return;
        var width = count * size + (count - 1) * gap;
        foreach (var (clipMin, clipMax) in InventorySlots.Uncovered(owner, min, min + new Vector2(width, size)))
        {
            drawList.PushClipRect(clipMin, clipMax, true);
            DrawMarkIcons(drawList, min, size, gap, glam, later, wished, removal);
            drawList.PopClipRect();
        }
    }

    private void DrawMarkIcons(ImDrawListPtr drawList, Vector2 min, float size, float gap, bool glam, bool later,
                               bool wished, bool removal)
    {
        if (glam)
        {
            TablerIcons.DrawAt(drawList, TablerIcon.Hanger, min, size, ImGui.GetColorU32(config.KeeperColor));
            min.X += size + gap;
        }
        if (later)
        {
            TablerIcons.DrawAt(drawList, TablerIcon.Bookmark, min, size, ImGui.GetColorU32(config.LaterColor));
            min.X += size + gap;
        }
        if (wished)
        {
            TablerIcons.DrawAt(drawList, TablerIcon.Heart, min, size, ImGui.GetColorU32(config.WishColor));
            min.X += size + gap;
        }
        if (removal)
            TablerIcons.DrawAt(drawList, TablerIcon.Trash, min, size, ImGui.GetColorU32(config.RemovalColor));
    }

    private bool KeptForGlam(uint itemId) => config.GlamKeeperEnabled && config.IsKept(itemId);

    private bool KeptForLater(uint itemId) => config.KeepForLaterEnabled && config.IsKeptForLater(itemId);

    private bool Wished(uint itemId) => config.WishlistEnabled && config.IsWished(itemId);

    // HQ icons are 1,000,000 on.
    private static AtkComponentIcon* IconNode(AtkUldManager* uld, uint iconId)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || (ushort)node->Type < 1000)
                continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
                continue;
            if (component->GetComponentType() == ComponentType.Icon &&
                ((AtkComponentIcon*)component)->IconId % 1_000_000 == iconId)
                return (AtkComponentIcon*)component;
            if (IconNode(&component->UldManager, iconId) is var found && found != null)
                return found;
        }
        return null;
    }

    private HashSet<string> Names(IEnumerable<KeptItem> items)
    {
        var kept = new HashSet<string>();
        foreach (var item in items)
        {
            if (!names.TryGetValue(item.ItemId, out var name))
                names[item.ItemId] = name = data.GetExcelSheet<Item>().GetRowOrDefault(item.ItemId)?.Name.ExtractText() ?? "";
            if (name.Length > 0)
                kept.Add(name);
        }
        return kept;
    }

    // A list's or tree list's rows in use. Rows past the end of a shorter list keep their old text, so a tree
    // list's rows are the ones its current items are shown in.
    private static List<Pointer<AtkComponentListItemRenderer>> Rows(AtkComponentList* list)
    {
        var rows = new List<Pointer<AtkComponentListItemRenderer>>();
        if (list->GetComponentType() == ComponentType.TreeList)
        {
            foreach (var item in ((AtkComponentTreeList*)list)->Items)
            {
                var renderer = item.Value == null || item.Value->IsHidden ? null : item.Value->Renderer;
                if (renderer != null && !rows.Contains(renderer))
                    rows.Add(renderer);
            }
            return rows;
        }

        ref var uld = ref list->AtkComponentBase.UldManager;
        for (var i = 0; i < uld.NodeListCount; i++)
        {
            var node = uld.NodeList[i];
            if (node == null || (ushort)node->Type < 1000)
                continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null || component->GetComponentType() != ComponentType.ListItemRenderer)
                continue;
            var renderer = (AtkComponentListItemRenderer*)component;
            if (renderer->ListItemIndex < 0 || renderer->ListItemIndex >= list->ListLength)
                continue;
            rows.Add(renderer);
        }
        return rows;
    }

    private static AtkComponentList* List(AtkUnitBase* addon)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (ushort)node->Type < 1000)
                continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component != null && component->GetComponentType() is ComponentType.List or ComponentType.TreeList)
                return (AtkComponentList*)component;
        }
        return null;
    }

    private static AtkTextNode* NameNode(AtkUldManager* uld, HashSet<string> names)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
                continue;
            if (node->Type == NodeType.Text && names.Contains(ItemLists.Plain((AtkTextNode*)node)))
                return (AtkTextNode*)node;
            if ((ushort)node->Type >= 1000 && ((AtkComponentNode*)node)->Component is var component && component != null &&
                NameNode(&component->UldManager, names) is var found && found != null)
                return found;
        }
        return null;
    }

    private static List<string> Texts(AtkUldManager* uld, List<string>? texts = null)
    {
        texts ??= [];
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
                continue;
            if (node->Type == NodeType.Text)
                texts.Add(ItemLists.Plain((AtkTextNode*)node));
            else if ((ushort)node->Type >= 1000 && ((AtkComponentNode*)node)->Component is var component && component != null)
                Texts(&component->UldManager, texts);
        }
        return texts;
    }

    // The Armoury Chest shows one category at a time. Rather than trust a tab-to-category table, the sorter
    // is the one whose items' icons match what the slots show.
    private ItemOrderModuleSorter* ArmourySorter(AddonArmouryBoard* armoury)
    {
        var module = ItemOrderModule.Instance();
        var inventory = InventoryManager.Instance();
        if (module == null || inventory == null)
            return null;
        ItemOrderModuleSorter* best = null;
        var bestScore = 0;
        foreach (var pointer in module->ArmourySorter)
        {
            var sorter = pointer.Value;
            if (sorter == null)
                continue;
            var score = 0;
            for (var i = 0; i < armoury->Slots.Length; i++)
            {
                var slot = armoury->Slots[i].Value;
                var itemId = InventorySlots.ItemAt(inventory, sorter, i);
                if (slot != null && itemId != 0 && InventorySlots.IconOf(slot) == slots.Icon(itemId))
                    score++;
            }
            if (score > bestScore)
            {
                best = sorter;
                bestScore = score;
            }
        }
        return best;
    }

    // For /glamkit debug: what each inventory window the highlight looks at shows.
    public void Dump(IPluginLog log)
    {
        slots.Dump(log);
        if ((AddonArmouryBoard*)gameGui.GetAddonByName(Armoury).Address is var armoury && armoury != null)
        {
            var shown = new List<string>();
            foreach (var pointer in armoury->Slots)
            {
                if (pointer.Value != null && shown.Count < 6)
                    shown.Add(pointer.Value->GetIconId().ToString());
            }
            var sorter = ArmourySorter(armoury);
            log.Information($"{Armoury}: visible {armoury->AtkUnitBase.IsVisible}, tab {armoury->TabIndex}, sorter " +
                            $"{(sorter == null ? "none" : sorter->InventoryType.ToString())}, first icons {string.Join(" ", shown)}");
        }

        var kept = Names(config.Items.Concat(config.LaterItems).Concat(config.WishItems));
        foreach (var name in ItemLists.Addons.Concat(ItemLists.Shops))
        {
            var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
            if (addon == null)
                continue;
            var list = List(addon);
            if (list == null)
                continue;
            var rows = new List<string>();
            foreach (var row in Rows(list))
            {
                var uld = &row.Value->AtkComponentButton.AtkComponentBase.UldManager;
                if (rows.Count < 8)
                    rows.Add($"[{string.Join("|", Texts(uld))}]" + (NameNode(uld, kept) != null ? " kept" : ""));
            }
            log.Information($"{name}: visible {addon->IsVisible}, {list->GetComponentType()} {list->ListLength} long, rows {string.Join(" ", rows)}");
        }
        DumpDresser(log);
        DumpPlate(log);
    }

    private void DumpDresser(IPluginLog log)
    {
        var addon = (AddonMiragePrismPrismBox*)gameGui.GetAddonByName(ItemLists.Dresser).Address;
        var agent = AgentMiragePrismPrismBox.Instance();
        if (addon == null || agent == null || agent->Data == null)
            return;
        var shown = new List<string>();
        var pageItems = agent->Data->PageItemIndexes;
        var items = agent->Data->PrismBoxItems;
        for (var i = 0; i < pageItems.Length && shown.Count < 8; i++)
        {
            var index = pageItems[i];
            if (index < 0 || index >= items.Length || items[index].ItemId == 0)
                continue;
            var itemId = ItemTooltip.SplitItemId(items[index].ItemId).Id;
            shown.Add($"{i}:{itemId}{(ShowsItem(addon->ItemSlots[i], itemId) ? "" : " (icon differs)")}");
        }
        log.Information($"{ItemLists.Dresser}: visible {addon->AtkUnitBase.IsVisible}, tab {agent->TabIndex}, page {agent->PageIndex}, " +
                        $"menu item {agent->Data->TempContextItem.ItemId}, slots {string.Join(" ", shown)}, " +
                        $"controller slot {ItemLists.DresserSlotAtPadCursor(addon, gameGui)}");
    }

    private void DumpPlate(IPluginLog log)
    {
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(ItemLists.Plate).Address;
        var agent = AgentMiragePrismMiragePlate.Instance();
        if (addon == null || agent == null || agent->Data == null)
            return;
        var shown = new List<string>();
        foreach (ref readonly var item in agent->Data->CurrentItems)
        {
            var itemId = ItemTooltip.SplitItemId(item.ItemId).Id;
            if (itemId != 0)
                shown.Add($"{itemId}{(NodeShowingIcon(&addon->UldManager, slots.Icon(itemId)) == null ? " (no icon)" : "")}");
        }
        log.Information($"{ItemLists.Plate}: visible {addon->IsVisible}, menu slot {agent->Data->ContextMenuItemIndex}, " +
                        $"items {string.Join(" ", shown)}");
    }

}
