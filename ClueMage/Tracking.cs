using System;
using System.Collections.Generic;
using Dalamud.Plugin.Services;

namespace ClueMage;

internal sealed class Tracking(IPlayerState player, Configuration config, Action save)
{
    private static readonly HashSet<uint> None = [];

    public event Action? Changed;

    public IReadOnlySet<uint> Ids => player.IsLoaded && config.Tracked.TryGetValue(player.ContentId, out var ids) ? ids : None;

    public bool Has(Spell spell) => Ids.Contains(spell.Id);

    public void Set(Spell spell, bool tracked)
    {
        if (!player.IsLoaded)
            return;
        if (!config.Tracked.TryGetValue(player.ContentId, out var ids))
            config.Tracked[player.ContentId] = ids = [];
        if (!(tracked ? ids.Add(spell.Id) : ids.Remove(spell.Id)))
            return;
        save();
        Changed?.Invoke();
    }
}
