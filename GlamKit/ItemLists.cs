using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Inventory;
using Lumina.Text.ReadOnly;

namespace GlamKit;

// Game windows that show gear without its glamour: Expert Delivery, the armoire, Glamour Creation and the
// Fitting Room.
internal static unsafe class ItemLists
{
    public const string VentureReport = "RetainerTaskResult";
    public const string Dresser = "MiragePrismPrismBox";
    public const string DresserStore = "MiragePrismPrismBoxCrystallize";
    public const string Plate = "MiragePrismMiragePlate";

    public static readonly string[] Addons = ["GrandCompanySupplyList", "Cabinet", DresserStore, "Tryon"];

    private const uint ItemIdModifier = 500_000;

    private static readonly InventoryType[] Held =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.EquippedItems,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead,
        InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryWaist,
        InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
    ];

    // Shop and Market Board windows, where wishlist items are marked.
    public static readonly string[] Shops =
    [
        "Shop", "InclusionShop", "ShopExchangeCurrency", "ShopExchangeItem", "ShopExchangeCoin", "FreeShop",
        "GrandCompanyExchange", "ItemSearch",
    ];

    public static bool Lists(string? addonName) => Addons.Contains(addonName);

    public static bool IsShop(string? addonName) => Shops.Contains(addonName);

    public static bool ListsRemoval(string? addonName) => addonName is "Cabinet" or "Tryon";

    public static uint RemovalMenuItemId(IMenuOpenedArgs args, IGameGui gameGui)
    {
        // The dresser's menu reports its store window as its owner.
        if (args.AddonName is Dresser or DresserStore)
            return DresserMenuItemId(gameGui);
        if (args.AddonName == Plate)
            return PlateMenuItemId();
        return ListsRemoval(args.AddonName) ? MenuItemId(args, gameGui) : 0;
    }

    public static uint DresserItemAt(int slot)
    {
        var agent = AgentMiragePrismPrismBox.Instance();
        if (agent == null || agent->Data == null)
            return 0;
        var index = agent->Data->PageItemIndexes[slot];
        var items = agent->Data->PrismBoxItems;
        return index >= 0 && index < items.Length ? ItemTooltip.SplitItemId(items[index].ItemId).Id : 0;
    }

    // The game's context item outlives its menu.
    private static uint DresserMenuItemId(IGameGui gameGui)
    {
        var addon = ShownDresser(gameGui);
        var agent = AgentMiragePrismPrismBox.Instance();
        if (addon == null || agent == null || agent->Data == null)
            return 0;
        var itemId = ItemTooltip.SplitItemId(agent->Data->TempContextItem.ItemId).Id;
        if (itemId == 0)
            return 0;
        if (RightClicked())
            return SlotUnderMouse(addon) is var slot and >= 0 && DresserItemAt(slot) == itemId ? itemId : 0;
        return IsFocused(&addon->AtkUnitBase) && OnDresserPage(itemId) ? itemId : 0;
    }

    private static bool IsFocused(AtkUnitBase* addon)
    {
        var manager = RaptureAtkUnitManager.Instance();
        return manager != null && manager->FocusedAddon == addon;
    }

    public static AddonMiragePrismPrismBox* ShownDresser(IGameGui gameGui)
    {
        var addon = (AddonMiragePrismPrismBox*)gameGui.GetAddonByName(Dresser).Address;
        return addon != null && addon->IsVisible ? addon : null;
    }

    private static bool RightClicked()
    {
        var input = UIInputData.Instance();
        if (input == null)
            return false;
        ref var cursor = ref input->CursorInputs;
        var buttons = cursor.MouseButtonHeldFlags | cursor.MouseButtonPressedFlags | cursor.MouseButtonReleasedFlags;
        return (buttons & MouseButtonFlags.RBUTTON) != 0;
    }

    private static int SlotUnderMouse(AddonMiragePrismPrismBox* addon)
    {
        var slots = addon->ItemSlots;
        var hit = CollisionNodeUnderCursor();
        for (var i = 0; hit != null && i < slots.Length; i++)
        {
            var node = SlotNode(slots[i]);
            if (node != null && IsWithin(hit, node))
                return i;
        }

        var mouse = ImGui.GetMousePos() - ImGui.GetMainViewport().Pos;
        for (var i = 0; i < slots.Length; i++)
        {
            var node = SlotNode(slots[i]);
            if (node == null || !InventorySlots.Shown(node))
                continue;
            var min = new Vector2(node->ScreenX, node->ScreenY);
            var max = min + new Vector2(node->Width, node->Height) * addon->Scale * node->ScaleX;
            if (mouse.X >= min.X && mouse.X < max.X && mouse.Y >= min.Y && mouse.Y < max.Y)
                return i;
        }
        return -1;
    }

    private static AtkResNode* CollisionNodeUnderCursor()
    {
        var stage = AtkStage.Instance();
        return stage == null || stage->AtkCollisionManager == null
            ? null
            : (AtkResNode*)stage->AtkCollisionManager->IntersectingCollisionNode;
    }

    private static bool IsWithin(AtkResNode* node, AtkResNode* ancestor)
    {
        for (; node != null; node = node->ParentNode)
        {
            if (node == ancestor)
                return true;
        }
        return false;
    }

    public static int DresserSlotAtPadCursor(AddonMiragePrismPrismBox* addon, IGameGui gameGui)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return -1;
        if (SlotHolding(addon, manager->CursorFocusNode) is var cursor and >= 0)
            return cursor;
        if (manager->FocusedAddon != &addon->AtkUnitBase)
            return -1;
        if (SlotHolding(addon, addon->CursorTarget) is var target and >= 0)
            return target;
        if (SlotHolding(addon, addon->FocusNode) is var focus and >= 0)
            return focus;

        var hovered = ItemTooltip.SplitItemId(gameGui.HoveredItem).Id;
        for (var i = 0; hovered != 0 && i < addon->ItemSlots.Length; i++)
        {
            if (DresserItemAt(i) == hovered)
                return i;
        }
        return -1;
    }

    private static int SlotHolding(AddonMiragePrismPrismBox* addon, AtkResNode* node)
    {
        if (node == null)
            return -1;
        var slots = addon->ItemSlots;
        for (var i = 0; i < slots.Length; i++)
        {
            var button = slots[i].Button;
            if (button != null && button->OwnerNode != null && BelongsTo(node, button))
                return i;
        }
        return -1;
    }

    private static bool BelongsTo(AtkResNode* node, AtkComponentButton* button) =>
        IsWithin(node, &button->OwnerNode->AtkResNode) ||
        (node->Type == NodeType.Collision && ((AtkCollisionNode*)node)->LinkedComponent == &button->AtkComponentBase);

    public static AtkResNode* SlotNode(in AddonMiragePrismPrismBox.ItemSlot slot) =>
        slot.Button == null || slot.Button->OwnerNode == null ? null : &slot.Button->OwnerNode->AtkResNode;

    private static bool OnDresserPage(uint itemId)
    {
        var agent = AgentMiragePrismPrismBox.Instance();
        if (agent == null || agent->Data == null)
            return false;
        for (var i = 0; i < agent->Data->PageItemIndexes.Length; i++)
        {
            if (DresserItemAt(i) == itemId)
                return true;
        }
        return false;
    }

    private static uint PlateMenuItemId()
    {
        var agent = AgentMiragePrismMiragePlate.Instance();
        if (agent == null || agent->Data == null)
            return 0;
        var items = agent->Data->CurrentItems;
        var index = agent->Data->ContextMenuItemIndex;
        return index < items.Length ? ItemTooltip.SplitItemId(items[(int)index].ItemId).Id : 0;
    }

    // An item link's menu; a player's menu in chat has a target name, and the link's item stays set after.
    public static uint ChatLinkItemId(IMenuOpenedArgs args)
    {
        if (args.AddonName != "ChatLog" || args.Target is not MenuTargetDefault { TargetName.Length: 0 })
            return 0;
        var agent = AgentChatLog.Instance();
        return agent == null ? 0 : agent->ContextItemId % ItemIdModifier;
    }

    // Their item menus don't say which item they're for, so it's the one whose tooltip was last shown.
    public static uint MenuItemId(IMenuOpenedArgs args, IGameGui gameGui)
    {
        if (args.Target is MenuTargetInventory { TargetItem: { BaseItemId: not 0 } item })
            return item.BaseItemId;
        var agent = AgentItemDetail.Instance();
        return (uint)((agent != null && agent->ItemId != 0 ? agent->ItemId : gameGui.HoveredItem) % ItemIdModifier);
    }

    // The venture report's menu doesn't name its window, so a menu without one is taken as the report's while
    // it's open.
    public static bool IsVentureReport(IMenuOpenedArgs args, IGameGui gameGui) =>
        string.IsNullOrEmpty(args.AddonName) && gameGui.GetAddonByName(VentureReport).Address is var addon && addon != 0 &&
        ((AtkUnitBase*)addon)->IsVisible;

    // The venture report's menu is for a reward: the one whose tooltip was last shown, or else the first.
    public static uint VentureReward(IMenuOpenedArgs args, IGameGui gameGui)
    {
        var agent = AgentRetainerTask.Instance();
        if (agent == null)
            return 0;
        var shown = MenuItemId(args, gameGui);
        uint first = 0;
        foreach (var reward in agent->RetainerData.RewardItemIds)
        {
            var itemId = reward % 1_000_000;
            if (itemId == shown)
                return itemId;
            if (first == 0)
                first = itemId;
        }
        return first;
    }

    private delegate bool Match(InventoryItem* item);

    // The lists show copies of the gear without its glamour; this is the one in the bags or Armoury Chest.
    public static InventoryItem* GlamouredCopy(uint baseItemId) => Find(baseItemId, item => item->GlamourId != 0);

    public static InventoryItem* HeldCopy(uint baseItemId, bool hq) =>
        Find(baseItemId, item => item->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality) == hq);

    private static InventoryItem* Find(uint baseItemId, Match match)
    {
        var inventory = InventoryManager.Instance();
        if (baseItemId == 0 || inventory == null)
            return null;
        foreach (var type in Held)
        {
            var container = inventory->GetInventoryContainer(type);
            if (container == null)
                continue;
            for (var i = 0; i < container->Size; i++)
            {
                var item = container->GetInventorySlot(i);
                if (item != null && item->GetBaseItemId() == baseItemId && match(item))
                    return item;
            }
        }
        return null;
    }

    // Names are wrapped in colour codes, and HQ names end in a space and the HQ glyph.
    public static string Plain(AtkTextNode* node) =>
        new ReadOnlySeString(node->NodeText.AsSpan().ToArray()).ExtractText().TrimEnd(' ', '');
}
