using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;

namespace ClueMage;

// Tracked is set for spells to mark out, which Discovery mode doesn't do; Used once the enemy has used the spell on Blue Mage.
internal sealed record Found(ushort ObjectIndex, ulong ObjectId, List<(Spell Spell, bool Tracked, bool Used)> Spells);

// Nearby enemies that teach a spell the character hasn't learned. Renderers re-read each enemy by its index every frame,
// since the scan only runs a few times a second.
internal sealed class Detector : IDisposable
{
    public const uint BlueMage = 36;
    private const long ScanEveryMs = 250;

    private readonly IFramework framework;
    private readonly IObjectTable objects;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly ICondition condition;
    private readonly SpellData data;
    private readonly Learned learned;
    private readonly Tracking tracking;
    private readonly Witnessed witnessed;
    private readonly Configuration config;
    private readonly HashSet<ulong> alive = [];
    private long nextScan;

    public List<Found> Found { get; } = [];

    public Detector(IFramework framework, IObjectTable objects, IClientState client, IPlayerState player, ICondition condition,
                    SpellData data, Learned learned, Tracking tracking, Witnessed witnessed, Configuration config)
    {
        this.witnessed = witnessed;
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
        alive.Clear();
        if (Active() && objects.LocalPlayer is { } me)
            Scan(me.Position);
        witnessed.Keep(alive);
    }

    private void Scan(Vector3 from)
    {
        var territory = client.TerritoryType;
        var marksTracked = config.Mode != DiscoveryMode.Discovery;
        foreach (var obj in objects)
        {
            if (obj is not IBattleNpc { BattleNpcKind: BattleNpcSubKind.Combatant, IsDead: false } npc)
                continue;
            alive.Add(npc.GameObjectId);
            // Bosses' untargetable helper actors and extra body parts share the boss's name.
            if (!npc.IsTargetable)
                continue;
            var spells = data.TaughtBy(territory, npc.NameId);
            if (spells.Count == 0 || Vector3.Distance(npc.Position, from) > config.MaxDistance)
                continue;

            List<(Spell, bool, bool)>? shown = null;
            foreach (var spell in spells)
            {
                if (learned.State(spell) != SpellState.Unlearned)
                    continue;
                var tracked = tracking.Has(spell);
                if (config.Mode == DiscoveryMode.Focused && !tracked)
                    continue;
                (shown ??= []).Add((spell, tracked && marksTracked, witnessed.Has(npc.GameObjectId, spell)));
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
