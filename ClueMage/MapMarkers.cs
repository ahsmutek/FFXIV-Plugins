using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Maps;

namespace ClueMage;

// Tracked spells' known spots on the game's map and minimap.
internal sealed unsafe class MapMarkers : IDisposable
{
    // Not one Hunt Map uses, since each plugin takes its markers back out by icon.
    private const uint SpotIcon = 60443;
    private const string AreaMap = "AreaMap";

    private readonly IFramework framework;
    private readonly IGameGui gameGui;
    private readonly IClientState client;
    private readonly SpellData data;
    private readonly Learned learned;
    private readonly Tracking tracking;
    private readonly Configuration config;
    private readonly Drawn map = new(false);
    private readonly Drawn minimap = new(true);
    private readonly List<(Vector3 At, uint Icon)> spots = [];

    public MapMarkers(IFramework framework, IGameGui gameGui, IClientState client, SpellData data, Learned learned,
                      Tracking tracking, Configuration config)
    {
        this.framework = framework;
        this.gameGui = gameGui;
        this.client = client;
        this.data = data;
        this.learned = learned;
        this.tracking = tracking;
        this.config = config;
        framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        if (AgentMap.Instance() is var agent && agent != null)
        {
            map.List.Clear(agent);
            minimap.List.Clear(agent);
        }
    }

    public void Redraw() => map.Redraw = minimap.Redraw = true;

    private void OnUpdate(IFramework _)
    {
        var agent = AgentMap.Instance();
        if (agent == null)
            return;

        // Adding markers refreshes the map, so they're only put back once the game has rebuilt the list.
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(AreaMap).Address;
        if (addon != null && addon->IsVisible)
            Update(agent, map, config.NativeMap ? agent->SelectedMapId : 0);
        Update(agent, minimap, config.NativeMinimap ? client.TerritoryType : 0);
    }

    // Key is the map shown, or the zone for the minimap; 0 takes the markers off.
    private void Update(AgentMap* agent, Drawn drawn, uint key)
    {
        if (key == 0)
        {
            if (drawn.Key != 0)
                drawn.List.Clear(agent);
            drawn.Key = 0;
            return;
        }
        if (!drawn.Redraw && key == drawn.Key && drawn.List.Intact(agent))
            return;

        drawn.Redraw = false;
        drawn.Key = key;
        spots.Clear();
        foreach (var spell in data.Spells)
        {
            if (!tracking.Has(spell) || learned.State(spell) == SpellState.Learned)
                continue;
            foreach (var source in spell.Sources)
            {
                if (source is not { Map: { } sourceMap, Pixel: { } pixel } ||
                    (drawn.Mini ? sourceMap.TerritoryId : sourceMap.MapId) != key)
                    continue;
                var world = sourceMap.WorldOf(pixel);
                spots.Add((new Vector3(world.X, 0, world.Y), SpotIcon));
            }
        }
        drawn.List.Set(agent, spots);
    }

    private sealed class Drawn(bool mini)
    {
        public readonly bool Mini = mini;
        public readonly MapMarkerList List = new(mini);
        public uint Key;
        public bool Redraw = true;
    }
}
