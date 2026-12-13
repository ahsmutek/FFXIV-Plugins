using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace Grounded;

internal enum FlightState
{
    Grounded,
    Allowed,
    Temporary,
}

internal enum RuleSource
{
    Default,
    Expansion,
    Zone,
}

internal enum Notice
{
    None,
    IfChanged,
    Always,
}

internal sealed class Grounding : IDisposable
{
    private readonly Configuration config;
    private readonly Action save;
    private readonly Zones zones;
    private readonly IClientState clientState;
    private readonly ICondition condition;
    private readonly IPlayerState playerState;
    private readonly IFramework framework;

    public Grounding(Configuration config, Action save, Zones zones, IClientState clientState, ICondition condition,
                     IPlayerState playerState, IFramework framework)
    {
        this.config = config;
        this.save = save;
        this.zones = zones;
        this.clientState = clientState;
        this.condition = condition;
        this.playerState = playerState;
        this.framework = framework;
        clientState.TerritoryChanged += OnTerritoryChanged;
        condition.ConditionChange += OnConditionChange;
        // World visits, Data Center travel and unlocks can finish loading after the zone change, so they're watched.
        framework.Update += OnUpdate;
        Refresh(Notice.None);
    }

    public void Dispose()
    {
        clientState.TerritoryChanged -= OnTerritoryChanged;
        condition.ConditionChange -= OnConditionChange;
        framework.Update -= OnUpdate;
    }

    public event Action<Notice>? Changed;

    public FlightState State { get; private set; }

    public FlightState ShownState => State == FlightState.Allowed && !FlyingPossibleHere ? FlightState.Grounded : State;

    public bool FlyingPossibleHere { get; private set; }

    public bool AwayFromHome { get; private set; }

    public bool Off => !config.Enabled || AwayFromHome;

    public TemporaryDuration? Temporary { get; private set; }

    public uint Territory => clientState.TerritoryType;

    public bool Enabled
    {
        get => config.Enabled;
        set
        {
            config.Enabled = value;
            if (!value)
                Temporary = null;
            save();
            Refresh(Notice.Always);
        }
    }

    public (bool FlyingAllowed, RuleSource Source) RuleFor(uint territory)
    {
        if (config.Zones.TryGetValue(territory, out var zone))
            return (zone, RuleSource.Zone);
        if (zones.ExpansionOf(territory) is { } expansion && config.Expansions.TryGetValue(expansion, out var allowed))
            return (allowed, RuleSource.Expansion);
        return (config.FlyingAllowed, RuleSource.Default);
    }

    public void AllowTemporarily(TemporaryDuration duration)
    {
        Temporary = duration;
        Refresh(Notice.Always);
    }

    public void EndTemporary(Notice notice)
    {
        if (Temporary == null)
            return;
        Temporary = null;
        Refresh(notice);
    }

    public void Refresh(Notice notice)
    {
        AwayFromHome = IsAwayFromHome();
        FlyingPossibleHere = IsFlyingPossible();
        State = Off ? FlightState.Allowed
                : Temporary != null ? FlightState.Temporary
                : RuleFor(Territory).FlyingAllowed ? FlightState.Allowed
                : FlightState.Grounded;
        Changed?.Invoke(notice);
    }

    public string Summary()
    {
        var zone = zones.Get(Territory)?.Name is { Length: > 0 } name ? name : "This zone";
        if (State != FlightState.Temporary && !FlyingPossibleHere)
            return zones.IsFlightZone(Territory) ? $"{zone}: flying not unlocked yet." : $"{zone}: no flying here.";
        if (!config.Enabled)
            return "Grounded is off: flying works as usual.";
        if (AwayFromHome)
            return "Away from your home world: flying works as usual.";
        if (Temporary is { } duration)
            return $"Flying allowed {Until(duration)}.";

        var (allowed, source) = RuleFor(Territory);
        var why = source switch
        {
            RuleSource.Zone => "set for this zone",
            RuleSource.Expansion => $"set for {zones.ExpansionName(zones.ExpansionOf(Territory) ?? 0)}",
            _ => "default",
        };
        return $"{zone}: {(allowed ? "flying allowed" : "ground only")} ({why}).";
    }

    public static string Until(TemporaryDuration duration) => duration switch
    {
        TemporaryDuration.NextZone => "until you change zone",
        TemporaryDuration.Dismount => "until you dismount",
        _ => "until you end it",
    };

    private void OnTerritoryChanged(uint territory)
    {
        if (Temporary == TemporaryDuration.NextZone)
            Temporary = null;
        // Where there's no flying to speak of, such as towns and duties, the change isn't announced.
        Refresh(zones.FlyingUnlocked(territory) ? Notice.IfChanged : Notice.None);
    }

    private bool IsAwayFromHome() =>
        config.OffAwayFromHome && playerState.IsLoaded &&
        playerState.CurrentWorld.RowId != playerState.HomeWorld.RowId;

    // Outside field zones the game only allows flying in a few places, such as the Diadem, which need a zone setting.
    private bool IsFlyingPossible() =>
        zones.IsFlightZone(Territory) ? zones.FlyingUnlocked(Territory) : config.Zones.GetValueOrDefault(Territory);

    private void OnUpdate(IFramework _)
    {
        if (IsAwayFromHome() != AwayFromHome || IsFlyingPossible() != FlyingPossibleHere)
            Refresh(Notice.IfChanged);
    }

    private void OnConditionChange(ConditionFlag flag, bool value)
    {
        if (flag == ConditionFlag.Mounted && !value && Temporary == TemporaryDuration.Dismount)
            EndTemporary(Notice.IfChanged);
    }
}
