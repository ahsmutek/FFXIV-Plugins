using System.Linq;
using Controller;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Icons;

namespace KeepInMind;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/keepinmind";

    [PluginService]
    private static IDalamudPluginInterface PluginInterface { get; set; } = null!;

    [PluginService]
    private static ICommandManager CommandManager { get; set; } = null!;

    [PluginService]
    private static IContextMenu ContextMenu { get; set; } = null!;

    [PluginService]
    private static IDataManager DataManager { get; set; } = null!;

    [PluginService]
    private static ITextureProvider TextureProvider { get; set; } = null!;

    [PluginService]
    private static IFramework Framework { get; set; } = null!;

    [PluginService]
    private static IClientState ClientState { get; set; } = null!;

    [PluginService]
    private static IGamepadState GamepadState { get; set; } = null!;

    [PluginService]
    private static IAddonLifecycle AddonLifecycle { get; set; } = null!;

    [PluginService]
    private static IGameGui GameGui { get; set; } = null!;

    [PluginService]
    private static IGameInteropProvider GameInterop { get; set; } = null!;

    [PluginService]
    private static IPlayerState PlayerState { get; set; } = null!;

    [PluginService]
    private static IPluginLog Log { get; set; } = null!;

    private readonly Configuration config;
    private readonly WindowSystem windows = new("KeepInMind");
    private readonly ChecklistWindow window;
    private readonly SettingsWindow settings;
    private readonly LogMenu menu;
    private readonly Sources sources;
    private readonly Stock stock;
    private readonly IngredientRows ingredientRows;
    private readonly Deliveries deliveries;
    private readonly NativeTooltip tooltip;
    private readonly SlotHighlight highlight;
    private readonly ItemTooltip itemTooltip;
    private readonly PadNav padNav;

    public Plugin()
    {
        TablerIcons.Init(TextureProvider);
        config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        config.Items = [.. config.Items.DistinctBy(i => i.ItemId)];
        // Delivery rows used to be the ingredients themselves; the requested items now stand for them.
        if (config.Version < 2)
        {
            foreach (var kept in config.Items.Where(i => i.Delivery))
                kept.AsIngredients = true;
            config.Version = 2;
            Save();
        }

        tooltip = new NativeTooltip(AddonLifecycle);
        sources = new Sources(DataManager);
        var actions = new ItemActions(PluginInterface, sources, Log);
        stock = new Stock(Framework, ClientState, PluginInterface, Log, config, Save);
        ingredientRows = new IngredientRows(Framework, PlayerState, sources, config, Save);
        deliveries = new Deliveries(Framework, PlayerState, AddonLifecycle, DataManager, Log, ingredientRows, config, Save);
        highlight = new SlotHighlight(GameGui, DataManager, config, stock);
        itemTooltip = new ItemTooltip(GameInterop, DataManager, GameGui, Log, config, stock);
        settings = new SettingsWindow(config, Save, deliveries.Sync);
        window = new ChecklistWindow(config, Save, actions, sources, stock, DataManager, TextureProvider, tooltip, GamepadState,
                                     () => settings.IsOpen = true, ReplaceWithIngredients, ShowAsItself,
                                     deliveries.DeliveryOf);
        windows.AddWindow(window);
        windows.AddWindow(settings);
        padNav = new PadNav(GameInterop, GamepadState, Log, windows);
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += Cycle;
        PluginInterface.UiBuilder.OpenConfigUi += settings.Toggle;

        menu = new LogMenu(ContextMenu, DataManager, sources, Add);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Show your Keep in Mind list, or bring it to the front; hides it if it's already in use.",
        });
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim() == "debug")
            highlight.Dump(Log);
        else
            Cycle();
    }

    // Brings an open list back to the controller instead of closing it, since B only hands the controller back to the game.
    private void Cycle()
    {
        if (!window.IsOpen)
            window.IsOpen = true;
        else if (!window.IsFocused)
            window.BringToFront();
        else
            window.IsOpen = false;
    }

    private void Add(uint itemId, int amount)
    {
        if (config.Items.Find(i => i.ItemId == itemId) is { } kept)
        {
            kept.Needed += amount;
            kept.Done = false;
        }
        else
        {
            config.Items.Add(new KeptItem { ItemId = itemId, Needed = amount });
        }
        Save();

        window.OpenWithoutFocus();
        window.Highlight(itemId);
    }

    // An ingredient row is rebuilt from the item it's listed for, so it's remembered by item instead.
    private void ReplaceWithIngredients(KeptItem replaced)
    {
        if (sources.CraftOf(replaced.ItemId) is null)
            return;
        if (replaced.Ingredient)
            config.ExpandedItems.Add(replaced.ItemId);
        else
            replaced.AsIngredients = true;
        Save();
        ingredientRows.Sync();
    }

    private void ShowAsItself(uint itemId)
    {
        if (config.Items.Find(i => i.ItemId == itemId) is { Ingredient: false, AsIngredients: true } replaced)
            replaced.AsIngredients = false;
        else
            config.ExpandedItems.Remove(itemId);
        Save();
        ingredientRows.Sync();
    }

    private void Draw()
    {
        padNav.Update();
        windows.Draw();
        highlight.Draw();
        tooltip.EndFrame();
    }

    private void Save() => PluginInterface.SavePluginConfig(config);

    public void Dispose()
    {
        CommandManager.RemoveHandler(CommandName);
        menu.Dispose();
        itemTooltip.Dispose();
        stock.Dispose();
        deliveries.Dispose();
        ingredientRows.Dispose();
        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenMainUi -= Cycle;
        PluginInterface.UiBuilder.OpenConfigUi -= settings.Toggle;
        windows.RemoveAllWindows();
        padNav.Dispose();
        tooltip.Dispose();
    }
}
