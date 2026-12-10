using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace ClueMage;

// Spells enemies have used on Blue Mage, which is when killing them can teach the spell. Enemies use their own copy of a
// spell, so it's matched by name. The hook only reads: the game's own call runs first with the same arguments.
internal sealed unsafe class Witnessed : IDisposable
{
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IPlayerState player;
    private readonly IDataManager gameData;
    private readonly IPluginLog log;
    private readonly SpellData data;
    private readonly HashSet<(ulong ObjectId, uint SpellId)> used = [];
    private readonly Hook<ActionEffectHandler.Delegates.Receive>? hook;

    public Witnessed(IGameInteropProvider interop, IClientState client, IObjectTable objects, IPlayerState player,
                     IDataManager gameData, IPluginLog log, SpellData data)
    {
        this.client = client;
        this.objects = objects;
        this.player = player;
        this.gameData = gameData;
        this.log = log;
        this.data = data;
        client.TerritoryChanged += OnTerritoryChanged;
        try
        {
            hook = interop.HookFromAddress<ActionEffectHandler.Delegates.Receive>(
                ActionEffectHandler.MemberFunctionPointers.Receive, OnReceive);
            hook.Enable();
        }
        catch (Exception e)
        {
            log.Warning(e, "Couldn't find where the game receives actions, so markers won't show when an enemy has used its spell.");
        }
    }

    public void Dispose()
    {
        client.TerritoryChanged -= OnTerritoryChanged;
        hook?.Dispose();
    }

    public bool Has(ulong objectId, Spell spell) => used.Contains((objectId, spell.Id));

    // Forgets enemies that have died or gone, whose object IDs the game may give to new ones.
    public void Keep(IReadOnlySet<ulong> alive)
    {
        if (used.Count > 0)
            used.RemoveWhere(u => !alive.Contains(u.ObjectId));
    }

    public void Dump()
    {
        var named = gameData.GetExcelSheet<ActionRow>()
                            .GroupBy(a => a.Name.ExtractText(), StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var unmatched = data.Spells.Where(s => named.GetValueOrDefault(s.Name) < 2).Select(s => s.Label).ToList();
        log.Info(unmatched.Count == 0
                     ? "Every spell has an enemy action of the same name."
                     : "No enemy action named like: " + string.Join(", ", unmatched));
    }

    private void OnTerritoryChanged(uint territory) => used.Clear();

    private void OnReceive(uint casterEntityId, Character* caster, Vector3* targetPos, ActionEffectHandler.Header* header,
                           ActionEffectHandler.TargetEffects* effects, GameObjectId* targetEntityIds)
    {
        hook!.Original(casterEntityId, caster, targetPos, header, effects, targetEntityIds);
        try
        {
            Record(caster, header);
        }
        catch (Exception e)
        {
            log.Error(e, "Couldn't check an enemy's action.");
        }
    }

    private void Record(Character* caster, ActionEffectHandler.Header* header)
    {
        if (caster == null || caster->ObjectKind != ObjectKind.BattleNpc || header->ActionType != (byte)ActionType.Action ||
            !player.IsLoaded || player.ClassJob.RowId != Detector.BlueMage)
            return;
        var spells = data.TaughtBy(client.TerritoryType, caster->NameId);
        if (spells.Count == 0 || gameData.GetExcelSheet<ActionRow>().GetRowOrDefault(header->ActionId) is not { } action)
            return;
        foreach (var spell in spells)
        {
            if (!Matches(action, spell))
                continue;
            if (caster->GetIsTargetable())
            {
                used.Add((caster->GetGameObjectId(), spell.Id));
                continue;
            }
            // Bosses' spells are often cast by an untargetable helper with the boss's name.
            foreach (var obj in objects)
            {
                if (obj is IBattleNpc { IsTargetable: true } npc && npc.NameId == caster->NameId)
                    used.Add((npc.GameObjectId, spell.Id));
            }
        }
    }

    private static bool Matches(ActionRow action, Spell spell) =>
        action.RowId == spell.ActionId || action.Name.ExtractText().Equals(spell.Name, StringComparison.OrdinalIgnoreCase);
}
