using System;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using AozAction = Lumina.Excel.Sheets.AozAction;

namespace ClueMage;

internal enum SpellState { Unknown, Unlearned, Learned }

// Learned spells come from the character's unlock state, so they're known on any job; until the character is loaded
// every spell is Unknown rather than unlearned.
internal sealed class Learned : IDisposable
{
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly IUnlockState unlocks;
    private readonly SpellData data;
    private readonly SpellState[] states;
    private bool dirty = true;
    private bool wasLoaded;

    public event Action? Changed;

    public Learned(IFramework framework, IClientState client, IPlayerState player, IUnlockState unlocks, SpellData data)
    {
        this.framework = framework;
        this.client = client;
        this.player = player;
        this.unlocks = unlocks;
        this.data = data;
        states = new SpellState[data.Spells.Count];
        framework.Update += OnUpdate;
        client.Login += MarkDirty;
        client.Logout += OnLogout;
        unlocks.Unlock += OnUnlock;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        client.Login -= MarkDirty;
        client.Logout -= OnLogout;
        unlocks.Unlock -= OnUnlock;
    }

    public SpellState State(Spell spell) => states[spell.Index];

    public int Count(SpellState state) => Array.FindAll(states, s => s == state).Length;

    // Unlock fires once per spell on login, so changes are gathered and checked once a frame.
    private void OnUpdate(IFramework _)
    {
        if (!dirty && player.IsLoaded == wasLoaded)
            return;
        dirty = false;
        wasLoaded = player.IsLoaded;

        var changed = false;
        foreach (var spell in data.Spells)
        {
            var state = !wasLoaded ? SpellState.Unknown
                        : unlocks.IsAozActionUnlocked(spell.Row) ? SpellState.Learned
                        : SpellState.Unlearned;
            if (states[spell.Index] == state)
                continue;
            states[spell.Index] = state;
            changed = true;
        }
        if (changed)
            Changed?.Invoke();
    }

    private void OnUnlock(RowRef row)
    {
        if (row.Is<AozAction>())
            dirty = true;
    }

    private void MarkDirty() => dirty = true;

    private void OnLogout(int type, int code) => dirty = true;
}
