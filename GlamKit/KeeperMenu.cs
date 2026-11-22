using System;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace GlamKit;

internal sealed class KeeperMenu : IDisposable
{
    public const ushort GlamColor = 37;
    public const ushort LaterColor = 45;

    private const uint SoulCrystal = 62;

    private readonly IContextMenu contextMenu;
    private readonly IGameGui gameGui;
    private readonly IDataManager data;
    private readonly Configuration config;
    private readonly Action<uint, bool> setKept;
    private readonly Action<uint, bool> setLater;
    private readonly Action<uint, bool> setWished;
    private readonly Func<bool> ownMenuOpening;
    private readonly Wardrobe wardrobe;
    private readonly ushort pink;
    private readonly ushort orange;

    public KeeperMenu(IContextMenu contextMenu, IGameGui gameGui, IDataManager data, Configuration config,
                      Action<uint, bool> setKept, Action<uint, bool> setLater, Action<uint, bool> setWished,
                      Func<bool> ownMenuOpening, Wardrobe wardrobe)
    {
        this.contextMenu = contextMenu;
        this.gameGui = gameGui;
        this.data = data;
        this.config = config;
        this.setKept = setKept;
        this.setLater = setLater;
        this.setWished = setWished;
        this.ownMenuOpening = ownMenuOpening;
        this.wardrobe = wardrobe;
        pink = ItemTooltip.Nearest(data, ItemTooltip.Pink);
        orange = ItemTooltip.Nearest(data, ItemTooltip.Orange);
        contextMenu.OnMenuOpened += OnMenuOpened;
    }

    public void Dispose() => contextMenu.OnMenuOpened -= OnMenuOpened;

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        // /glamkit's menu has no window, which the venture report's check would take for the report's.
        if (ownMenuOpening())
            return;
        if (ItemLists.IsShop(args.AddonName))
            AddWish(args, ItemLists.MenuItemId(args, gameGui), true);
        else if (ItemLists.ChatLinkItemId(args) is var linked and not 0)
            AddWish(args, linked, true);
        else
            AddKeep(args);
        AddRemoval(args);
    }

    private void AddRemoval(IMenuOpenedArgs args)
    {
        if (!config.RemovalEnabled)
            return;
        var itemId = ItemLists.RemovalMenuItemId(args, gameGui);
        if (itemId == 0 || !IsGear(data, itemId))
            return;
        var marked = wardrobe.IsMarkedForRemoval(itemId);
        if (!marked && !wardrobe.Holds(itemId))
            return;
        args.AddMenuItem(new MenuItem
        {
            Name = marked ? "Unmark for Removal" : "Mark for Removal",
            Prefix = SeIconChar.BoxedLetterR,
            PrefixColor = orange,
            OnClicked = _ => wardrobe.SetMarkedForRemoval(itemId, !marked),
        });
    }

    private void AddKeep(IMenuOpenedArgs args)
    {
        uint itemId;
        var owned = false;
        if (ItemLists.Lists(args.AddonName))
            itemId = ItemLists.MenuItemId(args, gameGui);
        else if (ItemLists.IsVentureReport(args, gameGui))
            itemId = ItemLists.VentureReward(args, gameGui);
        else if (args.MenuType == ContextMenuType.Inventory && args.Target is MenuTargetInventory { TargetItem: { } item })
        {
            itemId = item.BaseItemId;
            owned = true;
        }
        else
            return;
        if (!IsGear(data, itemId))
            return;

        if (config.GlamKeeperEnabled)
        {
            var kept = config.IsKept(itemId);
            args.AddMenuItem(new MenuItem
            {
                Name = kept ? "Stop Keeping for Glam" : "Keep for Glam",
                Prefix = SeIconChar.BoxedLetterG,
                PrefixColor = GlamColor,
                OnClicked = _ => setKept(itemId, !kept),
            });
        }
        if (config.KeepForLaterEnabled)
        {
            var later = config.IsKeptForLater(itemId);
            args.AddMenuItem(new MenuItem
            {
                Name = later ? "Stop Keeping for Later" : "Keep for Later",
                Prefix = SeIconChar.BoxedLetterL,
                PrefixColor = LaterColor,
                OnClicked = _ => setLater(itemId, !later),
            });
        }
        AddWish(args, itemId, !owned);
    }

    // Gear you already hold only offers removing it.
    private void AddWish(IMenuOpenedArgs args, uint itemId, bool canAdd)
    {
        if (!config.WishlistEnabled || itemId == 0 || data.GetExcelSheet<Item>().GetRowOrDefault(itemId) is not { } row ||
            row.Name.IsEmpty)
            return;
        var wished = config.IsWished(itemId);
        if (!wished && !canAdd)
            return;
        args.AddMenuItem(new MenuItem
        {
            Name = wished ? "Remove from Wishlist" : "Add to Wishlist",
            Prefix = SeIconChar.BoxedLetterW,
            PrefixColor = pink,
            OnClicked = _ => setWished(itemId, !wished),
        });
    }

    public static bool IsGear(IDataManager data, uint itemId) =>
        data.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } row &&
        row.EquipSlotCategory.RowId != 0 && row.ItemUICategory.RowId != SoulCrystal;
}
