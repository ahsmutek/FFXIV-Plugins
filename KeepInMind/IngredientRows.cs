using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;

namespace KeepInMind;

// A row shown as its ingredients is hidden while they're listed, for what it's still short of, and comes back as the
// item to craft once your bags hold all of them. Ingredients you replaced too are listed as theirs the same way.
internal sealed class IngredientRows : IDisposable
{
    // Stops a recipe loop from expanding forever.
    private const int MaxDepth = 8;

    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(0.5);

    private readonly IFramework framework;
    private readonly IPlayerState player;
    private readonly Sources sources;
    private readonly Configuration config;
    private readonly Action save;

    private DateTime nextCheck;
    private List<uint> watched = [];
    private int[] watchedCounts = [];
    private int lastRows;

    private sealed class Wanted(int amount, Guid? groupId)
    {
        public int Amount { get; set; } = amount;

        public Guid? GroupId { get; } = groupId;

        public SortedSet<uint> For { get; } = [];

        public SortedSet<uint> Roots { get; } = [];
    }

    // What your bags hold, less what items ready to craft have set aside so another item doesn't count it too.
    private sealed class Bags
    {
        private readonly Dictionary<uint, int> unclaimed = [];

        public Dictionary<uint, int> Claimed { get; } = [];

        public int Unclaimed(uint itemId) =>
            unclaimed.TryGetValue(itemId, out var count) ? count : unclaimed[itemId] = Stock.Have(itemId);

        public void Claim(uint itemId, int amount)
        {
            unclaimed[itemId] = Unclaimed(itemId) - amount;
            Claimed[itemId] = Claimed.GetValueOrDefault(itemId) + amount;
        }
    }

    public IngredientRows(IFramework framework, IPlayerState player, Sources sources, Configuration config, Action save)
    {
        this.framework = framework;
        this.player = player;
        this.sources = sources;
        this.config = config;
        this.save = save;
        framework.Update += OnUpdate;
    }

    public void Dispose() => framework.Update -= OnUpdate;

    // Only with your bags loaded, which would otherwise read as empty.
    public void Sync()
    {
        if (!player.IsLoaded)
            return;
        watched = [];
        var bags = new Bags();
        var changed = false;

        var pending = new Dictionary<uint, Wanted>();
        foreach (var root in config.Items.Where(i => !i.Ingredient))
        {
            var showing = root is { AsIngredients: true, Done: false } &&
                          ShowAsIngredients(root.ItemId, root.Needed, root.GroupId, [root.ItemId], pending, bags);
            if (root.ShowingIngredients == showing)
                continue;
            root.ShowingIngredients = showing;
            changed = true;
        }

        var wanted = new Dictionary<uint, Wanted>();
        for (var depth = 1; pending.Count > 0; depth++)
        {
            var next = new Dictionary<uint, Wanted>();
            foreach (var (itemId, want) in pending)
            {
                if (depth < MaxDepth && config.ExpandedItems.Contains(itemId) &&
                    ShowAsIngredients(itemId, want.Amount, want.GroupId, want.Roots, next, bags))
                {
                    continue;
                }
                var row = wanted.TryGetValue(itemId, out var listed) ? listed : wanted[itemId] = new Wanted(0, want.GroupId);
                row.Amount += want.Amount;
                row.For.UnionWith(want.For);
                row.Roots.UnionWith(want.Roots);
            }
            pending = next;
        }
        // Your bags count what's set aside too, so a row still to gather asks for that as well.
        foreach (var (itemId, want) in wanted)
            want.Amount += bags.Claimed.GetValueOrDefault(itemId);

        changed |= config.Items.RemoveAll(i => i.Ingredient && !wanted.ContainsKey(i.ItemId)) > 0;
        foreach (var (itemId, want) in wanted)
        {
            var parents = want.For.ToArray();
            var roots = want.Roots.ToArray();
            if (config.Items.Find(i => i.ItemId == itemId) is { } kept)
            {
                // A row of its own already lists it.
                if (!kept.Ingredient)
                    continue;
                if (kept.Needed != want.Amount)
                {
                    kept.Needed = want.Amount;
                    kept.Done = false;
                    changed = true;
                }
                if (!(kept.For ?? []).SequenceEqual(parents) || !(kept.Roots ?? []).SequenceEqual(roots))
                {
                    kept.For = parents;
                    kept.Roots = roots;
                    changed = true;
                }
            }
            else
            {
                config.Items.Add(new KeptItem
                {
                    ItemId = itemId, Needed = want.Amount, GroupId = want.GroupId, Ingredient = true, For = parents,
                    Roots = roots,
                });
                changed = true;
            }
        }

        lastRows = RowsSignature();
        watchedCounts = watched.Select(Stock.Have).ToArray();
        if (changed)
            save();
    }

    // Lists the item's ingredients for what it's short of, unless your bags hold all of those; they're set aside then.
    private bool ShowAsIngredients(uint itemId, int amount, Guid? groupId, IEnumerable<uint> roots,
                                   Dictionary<uint, Wanted> into, Bags bags)
    {
        if (sources.CraftOf(itemId) is not { } craft)
            return false;

        watched.Add(itemId);
        watched.AddRange(craft.Ingredients.Select(i => i.ItemId));
        var crafts = craft.CraftsFor(amount - Stock.Have(itemId));
        if (craft.Ingredients.All(i => bags.Unclaimed(i.ItemId) >= crafts * i.Amount))
        {
            foreach (var (ingredient, perCraft) in craft.Ingredients)
                bags.Claim(ingredient, crafts * perCraft);
            return false;
        }

        foreach (var (ingredient, perCraft) in craft.Ingredients)
        {
            var want = into.TryGetValue(ingredient, out var listed) ? listed : into[ingredient] = new Wanted(0, groupId);
            want.Amount += crafts * perCraft;
            want.For.Add(itemId);
            want.Roots.UnionWith(roots);
        }
        return true;
    }

    // Rows you add, remove, tick or change the amount of change what's listed, as do your bags.
    private void OnUpdate(IFramework _)
    {
        if (DateTime.UtcNow < nextCheck || !player.IsLoaded)
            return;
        nextCheck = DateTime.UtcNow + CheckEvery;
        if (RowsSignature() != lastRows || !watched.Select(Stock.Have).SequenceEqual(watchedCounts))
            Sync();
    }

    private int RowsSignature()
    {
        var hash = new HashCode();
        hash.Add(config.Items.Count);
        foreach (var kept in config.Items)
        {
            if (kept is { AsIngredients: true, Ingredient: false })
                hash.Add((kept.ItemId, kept.Needed, kept.Done));
        }
        hash.Add(config.ExpandedItems.Count);
        return hash.ToHashCode();
    }
}
