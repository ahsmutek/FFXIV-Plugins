using System;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FlightAllowedStatus = FFXIVClientStructs.FFXIV.Client.Game.Control.Control.FlightAllowedStatus;

namespace Grounded;

// The jump handler takes off only when this check answers CanFly, and otherwise does a plain mounted jump. Answering
// MountedButCannotFly instead is what the game itself answers before a zone's flying is unlocked.
// Someone already flying is brought down the way the game does at the edge of a no-fly area: while
// TerritoryInfo.FlyingDisabled is set, its flight update descends to the ground below.
internal sealed unsafe class FlightLock : IDisposable
{
    private static readonly ConditionFlag[] Scripted =
    [
        ConditionFlag.OccupiedInCutSceneEvent,
        ConditionFlag.WatchingCutscene,
        ConditionFlag.WatchingCutscene78,
    ];

    private readonly IFramework framework;
    private readonly ICondition condition;
    private readonly Grounding grounding;
    private readonly Hook<Control.Delegates.GetFlightAllowedStatus>? hook;
    private bool landing;

    public FlightLock(IGameInteropProvider interop, IFramework framework, ICondition condition, IPluginLog log,
                      Grounding grounding)
    {
        this.framework = framework;
        this.condition = condition;
        this.grounding = grounding;
        try
        {
            hook = interop.HookFromAddress<Control.Delegates.GetFlightAllowedStatus>(
                Control.MemberFunctionPointers.GetFlightAllowedStatus, OnGetFlightAllowedStatus);
            hook.Enable();
        }
        catch (Exception e)
        {
            log.Error(e, "Couldn't find the game's flight check, so flying won't be restricted.");
            return;
        }
        framework.Update += OnUpdate;
    }

    public bool Available => hook != null;

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        StopLanding();
        hook?.Dispose();
    }

    private FlightAllowedStatus OnGetFlightAllowedStatus()
    {
        var status = hook!.Original();
        // A dive under way carries on; mounted diving follows the restriction from the next dive.
        if (status != FlightAllowedStatus.CanFly || grounding.State != FlightState.Grounded ||
            condition[ConditionFlag.InFlight] || condition[ConditionFlag.Diving] || condition.Any(Scripted))
            return status;
        return FlightAllowedStatus.MountedButCannotFly;
    }

    private void OnUpdate(IFramework _)
    {
        var land = grounding.State == FlightState.Grounded && condition[ConditionFlag.InFlight] &&
                   (landing || !condition.Any(Scripted));
        if (!land)
        {
            StopLanding();
            return;
        }

        // Set every frame, so a map range the game recalculates on the way down doesn't clear it.
        landing = true;
        TerritoryInfo.Instance()->FlyingDisabled = true;
    }

    private void StopLanding()
    {
        if (!landing)
            return;
        landing = false;
        // Nobody can be flying inside a real no-fly area, so it was clear before landing started.
        TerritoryInfo.Instance()->FlyingDisabled = false;
    }
}
