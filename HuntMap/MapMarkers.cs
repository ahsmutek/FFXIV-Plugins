using System;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Maps;

namespace HuntMap;

internal sealed unsafe class MapMarkers : IDisposable
{
    public const uint DefaultUncheckedIcon = 60442;
    public const uint DefaultCheckedIcon = 60408;
    private const string AreaMap = "AreaMap";

    private readonly IFramework framework;
    private readonly IGameGui gameGui;
    private readonly IClientState client;
    private readonly Configuration config;
    private readonly Action save;
    private readonly Bills bills;
    private readonly Checks checks;

    private readonly Drawn map = new(false);
    private readonly Drawn minimap = new(true);

    public MapMarkers(IFramework framework, IGameGui gameGui, IClientState client, Configuration config, Action save,
                      Marks marks, Bills bills, Checks checks)
    {
        this.framework = framework;
        this.gameGui = gameGui;
        this.client = client;
        this.config = config;
        this.save = save;
        this.bills = bills;
        this.checks = checks;
        Target = config.Target is { } key ? marks.ByKey(key) : null;
        framework.Update += OnUpdate;
    }

    // The mark being hunted; on its map it wins over a bill's target.
    public Mark? Target { get; private set; }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        if (AgentMap.Instance() is var agent && agent != null)
        {
            map.List.Clear(agent);
            minimap.List.Clear(agent);
        }
    }

    // Starting or ending a hunt, rather than flagging another spot of the one going on, starts its checks over.
    public void Hunt(Mark? mark)
    {
        if (mark != Target)
        {
            if (Target != null)
                checks.Clear(Target);
            if (mark != null)
                checks.Clear(mark);
        }
        if (mark == null && Target != null)
            config.StoppedMarks.Add(Target.Key);
        if (mark != null)
            config.StoppedMarks.Remove(mark.Key);
        Target = mark;
        config.Target = mark?.Key;
        save();
        Redraw();
    }

    public void Redraw() => map.Redraw = minimap.Redraw = true;

    private void OnUpdate(IFramework _)
    {
        var agent = AgentMap.Instance();
        if (agent == null)
            return;

        // Adding markers refreshes the map, so redrawing on each refresh kept it refreshing and taking focus.
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(AreaMap).Address;
        if (addon != null && addon->IsVisible)
            Update(agent, map, MarkOn(m => m.Map.MapId == agent->SelectedMapId));

        Update(agent, minimap, MarkOn(m => m.Map.TerritoryId == client.TerritoryType));
    }

    private Mark? MarkOn(Func<Mark, bool> here) =>
        Target != null && here(Target)
            ? Target
            : bills.Held().FirstOrDefault(t => here(t.Mark) && !Bills.Done(t) && !config.StoppedMarks.Contains(t.Mark.Key))?.Mark;

    private void Update(AgentMap* agent, Drawn drawn, Mark? mark)
    {
        if (mark == null)
        {
            drawn.List.Clear(agent);
            drawn.Mark = null;
            return;
        }
        if (!drawn.Redraw && mark == drawn.Mark && drawn.List.Intact(agent))
            return;

        drawn.Redraw = false;
        drawn.Mark = mark;
        var checkedSpots = checks.Of(mark);
        drawn.List.Set(agent, mark.Spots
                                  .Select(s => (Spot: s, Done: checkedSpots?.Contains(s.Index) == true))
                                  .Where(s => !s.Done || !config.HideCheckedOnMap)
                                  .Select(s => (new Vector3(s.Spot.World.X, 0, s.Spot.World.Y),
                                                s.Done ? config.CheckedIcon : config.UncheckedIcon)));
    }

    private sealed class Drawn(bool mini)
    {
        public readonly MapMarkerList List = new(mini);
        public Mark? Mark;
        public bool Redraw = true;
    }
}
