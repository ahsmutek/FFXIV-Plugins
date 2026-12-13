using System;
using Controller;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace Grounded;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/grounded";
    private const string Usage = "Usage: /grounded [toggle|on|off|status|fly [zone|dismount|manual]]";
    // ABGR
    private const uint GroundedColor = 0xFF4A90C8;
    private const uint AllowedColor = 0xFFB0B0B0;
    private const uint TemporaryColor = 0xFFF0C060;

    [PluginService]
    private static IDalamudPluginInterface PluginInterface { get; set; } = null!;

    [PluginService]
    private static ICommandManager CommandManager { get; set; } = null!;

    [PluginService]
    private static IChatGui Chat { get; set; } = null!;

    [PluginService]
    private static IToastGui Toasts { get; set; } = null!;

    [PluginService]
    private static IDtrBar DtrBar { get; set; } = null!;

    [PluginService]
    private static IClientState ClientState { get; set; } = null!;

    [PluginService]
    private static ICondition Condition { get; set; } = null!;

    [PluginService]
    private static IPlayerState PlayerState { get; set; } = null!;

    [PluginService]
    private static IUnlockState UnlockState { get; set; } = null!;

    [PluginService]
    private static IFramework Framework { get; set; } = null!;

    [PluginService]
    private static IDataManager Data { get; set; } = null!;

    [PluginService]
    private static IGameInteropProvider Interop { get; set; } = null!;

    [PluginService]
    private static IGamepadState Gamepad { get; set; } = null!;

    [PluginService]
    private static IPluginLog Log { get; set; } = null!;

    private readonly Configuration config;
    private readonly Grounding grounding;
    private readonly FlightLock flightLock;
    private readonly WindowSystem windows = new("Grounded");
    private readonly SettingsWindow settings;
    private readonly PadNav padNav;
    private readonly IDtrBarEntry serverBarEntry;
    private readonly ICallGateProvider<(uint Glyph, uint Color)> wheelIcon;
    private FlightState announced;

    public Plugin()
    {
        config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        var zones = new Zones(Data, UnlockState);
        grounding = new Grounding(config, Save, zones, ClientState, Condition, PlayerState, Framework);
        flightLock = new FlightLock(Interop, Framework, Condition, Log, grounding);

        settings = new SettingsWindow(config, OnSettingsChanged, zones, grounding, flightLock.Available);
        windows.AddWindow(settings);
        padNav = new PadNav(Interop, Gamepad, Log, windows);
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenConfigUi += settings.Toggle;
        PluginInterface.UiBuilder.OpenMainUi += settings.Toggle;

        serverBarEntry = DtrBar.Get("Grounded");
        serverBarEntry.OnClick = OnServerBarClick;
        announced = grounding.State;
        UpdateServerBar();
        grounding.Changed += OnChanged;

        // Flick Wheel draws this on /grounded shortcuts that have no icon of their own.
        wheelIcon = PluginInterface.GetIpcProvider<(uint Glyph, uint Color)>($"FlickWheel.Icon {CommandName}");
        wheelIcon.RegisterFunc(WheelIcon);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Grounded settings.\n" +
                          "/grounded toggle → Turn the flying restriction on or off.\n" +
                          "/grounded on → Ground mounts in the zones you chose.\n" +
                          "/grounded off → Fly as usual.\n" +
                          "/grounded status → Show whether you can fly here.\n" +
                          "/grounded fly → Allow flying for a while, or end it.\n" +
                          "/grounded fly zone|dismount|manual → Allow flying until you change zone, dismount, or end it.",
        });
    }

    private void OnCommand(string command, string args)
    {
        var words = args.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (words)
        {
            case []:
            case ["config"]:
                settings.Toggle();
                break;
            case ["toggle"]:
                grounding.Enabled = !grounding.Enabled;
                break;
            case ["on"]:
                grounding.Enabled = true;
                break;
            case ["off"]:
                grounding.Enabled = false;
                break;
            case ["status"]:
                Chat.Print(grounding.Summary(), "Grounded");
                break;
            case ["fly"] when grounding.Temporary != null:
                grounding.EndTemporary(Notice.Always);
                break;
            case ["fly"]:
                AllowTemporarily(config.TemporaryDuration);
                break;
            case ["fly", "zone"]:
                AllowTemporarily(TemporaryDuration.NextZone);
                break;
            case ["fly", "dismount"]:
                AllowTemporarily(TemporaryDuration.Dismount);
                break;
            case ["fly", "manual"]:
                AllowTemporarily(TemporaryDuration.Cancelled);
                break;
            default:
                Chat.PrintError(Usage);
                break;
        }
    }

    private void AllowTemporarily(TemporaryDuration duration)
    {
        if (grounding.Off)
        {
            Chat.PrintError("Grounded is off here, so you can already fly.");
            return;
        }
        grounding.AllowTemporarily(duration);
    }

    private void OnServerBarClick(DtrInteractionEvent click)
    {
        if (click.ClickType == MouseClickType.Right)
            settings.Toggle();
        else
            grounding.Enabled = !grounding.Enabled;
    }

    private void OnSettingsChanged()
    {
        Save();
        grounding.Refresh(Notice.None);
    }

    private void OnChanged(Notice notice)
    {
        UpdateServerBar();
        if (notice == Notice.None || (notice == Notice.IfChanged && grounding.State == announced))
            return;
        announced = grounding.State;
        if (config.Notify)
            Toasts.ShowNormal(Announcement());
    }

    private string Announcement() => grounding.State switch
    {
        FlightState.Grounded => "Grounded: no flying here",
        FlightState.Temporary => $"Flying allowed {Grounding.Until(grounding.Temporary!.Value)}",
        _ => !config.Enabled ? "Grounded is off: flying as usual"
             : grounding.AwayFromHome ? "Away from home: flying as usual"
             : "Flying allowed here",
    };

    private void UpdateServerBar()
    {
        serverBarEntry.Shown = config.ShowInServerBar;
        if (!config.ShowInServerBar)
            return;
        serverBarEntry.Text = grounding.ShownState switch
        {
            FlightState.Grounded => "Grounded",
            FlightState.Temporary => "Temporary flight",
            _ => "Flight allowed",
        };
        serverBarEntry.Tooltip = $"{grounding.Summary()}\nClick to turn Grounded {(config.Enabled ? "off" : "on")}, right-click for settings.";
    }

    private (uint Glyph, uint Color) WheelIcon() => grounding.ShownState switch
    {
        FlightState.Grounded => ((uint)FontAwesomeIcon.ShoePrints, GroundedColor),
        FlightState.Temporary => ((uint)FontAwesomeIcon.Feather, TemporaryColor),
        _ => ((uint)FontAwesomeIcon.Feather, AllowedColor),
    };

    private void Draw()
    {
        padNav.Update();
        windows.Draw();
    }

    private void Save() => PluginInterface.SavePluginConfig(config);

    public void Dispose()
    {
        CommandManager.RemoveHandler(CommandName);
        wheelIcon.UnregisterFunc();
        serverBarEntry.Remove();
        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= settings.Toggle;
        PluginInterface.UiBuilder.OpenMainUi -= settings.Toggle;
        windows.RemoveAllWindows();
        padNav.Dispose();
        flightLock.Dispose();
        grounding.Changed -= OnChanged;
        grounding.Dispose();
    }
}
