using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;

namespace ClueMage;

// Tracked is set for spells to mark out, which Discovery mode doesn't do.
internal sealed record Found(ushort ObjectIndex, ulong ObjectId, List<(Spell Spell, bool Tracked)> Spells);

// Nearby enemies that teach a spell the character hasn't learned. Renderers re-read each enemy by its index every frame,
// since the scan only runs a few times a second.
internal sealed class Detector : IDisposable
{
    private const uint BlueMage = 36;
    private const long ScanEveryMs = 250;

    private readonly IFramework framework;
    private readonly IObjectTable objects;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly ICondition condition;
    private readonly SpellData data;
    private readonly Learned learned;
    private readonly Tracking tracking;
    private readonly Configuration config;
    private long nextScan;

    public List<Found> Found { get; } = [];

    public Detector(IFramework framework, IObjectTable objects, IClientState client, IPlayerState player, ICondition condition,
                    SpellData data, Learned learned, Tracking tracking, Configuration config)
    {
        this.framework = framework;
        this.objects = objects;
        this.client = client;
        this.player = player;
        this.condition = condition;
        this.data = data;
        this.learned = learned;
        this.tracking = tracking;
        this.config = config;
        framework.Update += OnUpdate;
        client.TerritoryChanged += OnTerritoryChanged;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        client.TerritoryChanged -= OnTerritoryChanged;
    }

    // Re-read an enemy found by the last scan, or null once it's gone or died.
    public IGameObject? Live(Found found) =>
        objects[found.ObjectIndex] is { IsDead: false } obj && obj.GameObjectId == found.ObjectId ? obj : null;

    private void OnTerritoryChanged(uint territory) => Found.Clear();

    private void OnUpdate(IFramework _)
    {
        var now = Environment.TickCount64;
        if (now < nextScan)
            return;
        nextScan = now + ScanEveryMs;

        Found.Clear();
        if (!Active() || objects.LocalPlayer is not { } me)
            return;

        var territory = client.TerritoryType;
        var marksTracked = config.Mode != DiscoveryMode.Discovery;
        foreach (var obj in objects)
        {
            // Bosses' untargetable helper actors and extra body parts share the boss's name.
            if (obj is not IBattleNpc { BattleNpcKind: BattleNpcSubKind.Combatant, IsDead: false, IsTargetable: true } npc)
                continue;
            var spells = data.TaughtBy(territory, npc.NameId);
            if (spells.Count == 0 || Vector3.Distance(npc.Position, me.Position) > config.MaxDistance)
                continue;

            List<(Spell, bool)>? shown = null;
            foreach (var spell in spells)
            {
                if (learned.State(spell) != SpellState.Unlearned)
                    continue;
                var tracked = tracking.Has(spell);
                if (config.Mode == DiscoveryMode.Focused && !tracked)
                    continue;
                (shown ??= []).Add((spell, tracked && marksTracked));
            }
            if (shown != null)
                Found.Add(new Found(npc.ObjectIndex, npc.GameObjectId, shown));
        }
    }

    private bool Active() =>
        config.Mode != DiscoveryMode.Off && player.IsLoaded &&
        (config.OnAllJobs || player.ClassJob.RowId == BlueMage) &&
        (config.InDuties || !condition[ConditionFlag.BoundByDuty]);
}
