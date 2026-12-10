using System;
using System.Linq;
using Controller;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using IconAtlasClient;
using Icons;

namespace ClueMage;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/cluemage";
    private const string ChatTag = "ClueMage";

    [PluginService]
    private static IDalamudPluginInterface PluginInterface { get; set; } = null!;

    [PluginService]
    private static ICommandManager CommandManager { get; set; } = null!;

    [PluginService]
    private static IClientState ClientState { get; set; } = null!;

    [PluginService]
    private static IPlayerState PlayerState { get; set; } = null!;

    [PluginService]
    private static IUnlockState UnlockState { get; set; } = null!;

    [PluginService]
    private static IFramework Framework { get; set; } = null!;

    [PluginService]
    private static IObjectTable ObjectTable { get; set; } = null!;

    [PluginService]
    private static ICondition Condition { get; set; } = null!;

    [PluginService]
    private static IDataManager DataManager { get; set; } = null!;

    [PluginService]
    private static IGameGui GameGui { get; set; } = null!;

    [PluginService]
    private static IGameInteropProvider Interop { get; set; } = null!;

    [PluginService]
    private static IGamepadState Gamepad { get; set; } = null!;

    [PluginService]
    private static ITextureProvider Textures { get; set; } = null!;

    [PluginService]
    private static IChatGui ChatGui { get; set; } = null!;

    [PluginService]
    private static IPluginLog Log { get; set; } = null!;

    private readonly Configuration config;
    private readonly WindowSystem windows = new("ClueMage");
    private readonly SpellData data;
    private readonly Learned learned;
    private readonly Tracking tracking;
    private readonly Witnessed witnessed;
    private readonly Detector detector;
    private readonly WorldMarkers worldMarkers;
    private readonly MapMarkers mapMarkers;
    private readonly IconPicker iconPicker;
    private readonly MainWindow window;
    private readonly SpellbookLink spellbook;
    private readonly PadNav padNav;

    public Plugin()
    {
        config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        TablerIcons.Init(Textures);

        data = new SpellData(DataManager);
        learned = new Learned(Framework, ClientState, PlayerState, UnlockState, data);
        tracking = new Tracking(PlayerState, config, Save);
        witnessed = new Witnessed(Interop, ClientState, ObjectTable, PlayerState, DataManager, Log, data);
        detector = new Detector(Framework, ObjectTable, ClientState, PlayerState, Condition, data, learned, tracking, witnessed, config);
        worldMarkers = new WorldMarkers(GameGui, Condition, Textures, detector, config);
        mapMarkers = new MapMarkers(Framework, GameGui, ClientState, data, learned, tracking, config);
        iconPicker = new IconPicker(PluginInterface, "ClueMage");
        window = new MainWindow(data, learned, tracking, new Access(PlayerState, UnlockState, DataManager), detector, config, Save,
                                mapMarkers.Redraw, ClientState, ObjectTable, GameGui, DataManager, Textures, iconPicker);
        windows.AddWindow(window);
        padNav = new PadNav(Interop, Gamepad, Log, windows);
        spellbook = new SpellbookLink(GameGui, Gamepad, Log, data, learned, config, window);

        learned.Changed += OnLearnedChanged;
        tracking.Changed += OnTrackingChanged;
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += window.Cycle;
        PluginInterface.UiBuilder.OpenConfigUi += OpenSettings;

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Show where to learn Blue Magic, or bring it back from the game; hides it if it's already in use.\n" +
                          $"{CommandName} 36 or {CommandName} #36 → that spellbook number\n" +
                          $"{CommandName} <name> → a spell by name, or a search\n" +
                          $"{CommandName} nearby → spells learned in this zone or duty\n" +
                          $"{CommandName} tracked → your tracked spells\n" +
                          $"{CommandName} config → settings",
        });
    }

    private void OnCommand(string command, string args)
    {
        var text = args.Trim();
        switch (text.ToLowerInvariant())
        {
            case "":
                window.Cycle();
                return;
            case "nearby":
                window.Show(Tab.Here);
                return;
            case "tracked":
                window.Show(Tab.Tracked);
                return;
            case "config":
                OpenSettings();
                return;
            case "debug":
                Debug();
                return;
        }

        if (int.TryParse(text.TrimStart('#'), out var number))
        {
            if (data.ByNumber(number) is { } numbered)
                window.OpenSpell(numbered);
            else
                ChatGui.PrintError($"There's no spell #{number} in the spellbook.", ChatTag);
            return;
        }
        if (data.Spells.FirstOrDefault(s => s.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } named)
            window.OpenSpell(named);
        else
            window.Search(text);
    }

    private void OpenSettings() => window.Show(Tab.Settings);

    private void Debug()
    {
        Log.Info($"{data.Spells.Count} spells: {learned.Count(SpellState.Learned)} learned, {learned.Count(SpellState.Unlearned)} " +
                 $"unlearned, {learned.Count(SpellState.Unknown)} unknown.");
        Log.Info(data.Unmatched.Count == 0 ? "Every source matched the game data." : "Not matched: " + string.Join(", ", data.Unmatched));
        witnessed.Dump();
        spellbook.Dump();
        ChatGui.Print("Written to /xllog.", ChatTag);
    }

    private void OnLearnedChanged()
    {
        foreach (var spell in data.Spells)
        {
            if (learned.State(spell) == SpellState.Learned && tracking.Has(spell))
                tracking.Set(spell, false);
        }
        window.Invalidate();
        mapMarkers.Redraw();
    }

    private void OnTrackingChanged()
    {
        window.Invalidate();
        mapMarkers.Redraw();
    }

    private void Draw()
    {
        padNav.Update();
        windows.Draw();
        worldMarkers.Draw();
        spellbook.Draw();
    }

    private void Save() => PluginInterface.SavePluginConfig(config);

    public void Dispose()
    {
        CommandManager.RemoveHandler(CommandName);
        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenMainUi -= window.Cycle;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        learned.Changed -= OnLearnedChanged;
        tracking.Changed -= OnTrackingChanged;
        windows.RemoveAllWindows();
        iconPicker.Dispose();
        padNav.Dispose();
        mapMarkers.Dispose();
        detector.Dispose();
        witnessed.Dispose();
        learned.Dispose();
    }
}
