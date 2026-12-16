using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using HugeCraftworksNpc = Lumina.Excel.Sheets.HugeCraftworksNpc;

namespace KeepInMind;

// The game only tells the client a facet's step while its delivery window is open, so each character's are remembered.
internal sealed unsafe class Deliveries : IDisposable
{
    private const string GroupName = "Crystarium Deliveries";
    private const string ResultAddon = "HugeCraftworksSupplyResult";

    // The game opens the window with six slots less those already delivered, so every step is six deliveries.
    private const int DeliveriesPerStep = 6;

    // Stops a recipe loop from expanding forever.
    private const int MaxDepth = 8;

    private static readonly TimeSpan CheckCraftedEvery = TimeSpan.FromSeconds(0.5);

    private readonly IFramework framework;
    private readonly IPlayerState player;
    private readonly IAddonLifecycle lifecycle;
    private readonly IPluginLog log;
    private readonly Sources sources;
    private readonly Configuration config;
    private readonly Action save;
    private readonly Dictionary<uint, (uint ItemId, int PerDelivery)[]> requestsByFacet;

    private ulong syncedCharacter;
    private (uint Facet, int Rank, int Done)? lastRead;
    private (uint Facet, int Filled)? lastFilled;
    private DateTime nextCraftedCheck;
    private List<uint> crafted = [];
    private int[] craftedCounts = [];

    public Deliveries(IFramework framework, IPlayerState player, IAddonLifecycle lifecycle, IDataManager data, IPluginLog log,
                      Sources sources, Configuration config, Action save)
    {
        this.framework = framework;
        this.player = player;
        this.lifecycle = lifecycle;
        this.log = log;
        this.sources = sources;
        this.config = config;
        this.save = save;
        requestsByFacet = data.GetExcelSheet<HugeCraftworksNpc>()
                              .ToDictionary(npc => npc.RowId,
                                            npc => npc.HugeCraftworksTurnInParam
                                                      .Select(t => (t.RequestedItem.RowId, (int)t.RequestedQuantity))
                                                      .ToArray());
        framework.Update += OnUpdate;
        lifecycle.RegisterListener(AddonEvent.PostSetup, ResultAddon, OnDelivered);
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        lifecycle.UnregisterListener(AddonEvent.PostSetup, ResultAddon, OnDelivered);
    }

    public void Sync()
    {
        if (!player.IsLoaded)
            return;
        syncedCharacter = player.ContentId;

        var wanted = Wanted();
        var changed = config.Items.RemoveAll(i => i.Delivery && !wanted.ContainsKey(i.ItemId)) > 0;
        foreach (var (itemId, needed) in wanted)
        {
            if (config.Items.Find(i => i.ItemId == itemId) is { } kept)
            {
                if (!kept.Delivery || kept.Needed == needed)
                    continue;
                kept.Needed = needed;
                kept.Done = false;
            }
            else
            {
                config.Items.Add(new KeptItem { ItemId = itemId, Needed = needed, Delivery = true, GroupId = Group().Id });
            }
            changed = true;
        }
        if (changed)
            save();
    }

    // Read every frame while the window is open, so the slots filled just before delivering are known.
    private void OnUpdate(IFramework _)
    {
        if (!player.IsLoaded)
            return;
        if (player.ContentId != syncedCharacter)
        {
            lastRead = null;
            lastFilled = null;
            Sync();
        }
        if (DateTime.UtcNow >= nextCraftedCheck)
        {
            nextCraftedCheck = DateTime.UtcNow + CheckCraftedEvery;
            var counts = crafted.Select(Stock.Have).ToArray();
            if (!counts.SequenceEqual(craftedCounts))
            {
                craftedCounts = counts;
                Sync();
            }
        }

        var window = OpenWindow();
        if (window == null || !requestsByFacet.TryGetValue(window->Facet, out var requests) || window->Rank >= requests.Length)
        {
            lastRead = null;
            return;
        }

        if (window->FilledSlots() is > 0 and var filled)
            lastFilled = (window->Facet, filled);

        // The game doesn't refresh an open window after a delivery, so only a change is learned from.
        var read = (Facet: (uint)window->Facet, Rank: (int)window->Rank, Done: (int)window->Done);
        if (read == lastRead)
            return;
        lastRead = read;
        Learn(read.Facet, read.Rank, read.Done);
    }

    private void OnDelivered(AddonEvent type, AddonArgs args)
    {
        if (!player.IsLoaded || lastFilled is not var (facet, filled) ||
            Steps().Find(s => s.Facet == facet) is not { } step)
        {
            return;
        }
        lastFilled = null;

        var done = step.Done + filled;
        Learn(facet, done >= DeliveriesPerStep ? step.Rank + 1 : step.Rank, done >= DeliveriesPerStep ? 0 : done);
    }

    private void Learn(uint facet, int rank, int done)
    {
        var steps = Steps();
        var step = steps.Find(s => s.Facet == facet);
        if (step != null && step.Rank == rank && step.Done == done)
            return;
        if (step == null)
            steps.Add(step = new DeliveryStep { Facet = facet });
        step.Rank = rank;
        step.Done = done;
        log.Debug($"Crystarium Deliveries: facet {facet} at rank {rank}, {done} delivered.");
        save();
        Sync();
    }

    private List<DeliveryStep> Steps()
    {
        if (!config.Deliveries.TryGetValue(player.ContentId, out var steps))
            config.Deliveries[player.ContentId] = steps = [];
        return steps;
    }

    // Crafted requests, and items you've replaced with their ingredients, are listed as what they're made from, for
    // what's still owed less any already in your bags.
    private Dictionary<uint, int> Wanted()
    {
        var wanted = new Dictionary<uint, int>();
        crafted = [];
        if (!config.CrystariumDeliveries)
            return wanted;

        var pending = new Dictionary<uint, int>();
        foreach (var (itemId, amount) in Current())
            pending[itemId] = pending.GetValueOrDefault(itemId) + amount;

        for (var depth = 0; pending.Count > 0; depth++)
        {
            var next = new Dictionary<uint, int>();
            foreach (var (itemId, amount) in pending)
            {
                var expand = depth == 0 || config.ExpandedDeliveryItems.Contains(itemId);
                if (!expand || depth >= MaxDepth || sources.CraftOf(itemId) is not { } craft)
                {
                    wanted[itemId] = wanted.GetValueOrDefault(itemId) + amount;
                    continue;
                }
                crafted.Add(itemId);
                var crafts = craft.CraftsFor(amount - Stock.Have(itemId));
                if (crafts == 0)
                    continue;
                foreach (var (ingredient, perCraft) in craft.Ingredients)
                    next[ingredient] = next.GetValueOrDefault(ingredient) + crafts * perCraft;
            }
            pending = next;
        }
        return wanted;
    }

    private IEnumerable<(uint ItemId, int Amount)> Current()
    {
        if (!config.Deliveries.TryGetValue(player.ContentId, out var steps))
            yield break;

        foreach (var step in steps)
        {
            var left = DeliveriesPerStep - step.Done;
            if (left > 0 && requestsByFacet.TryGetValue(step.Facet, out var requests) && step.Rank >= 0 &&
                step.Rank < requests.Length && requests[step.Rank] is { ItemId: > 0 } request)
            {
                yield return (request.ItemId, left * request.PerDelivery);
            }
        }
    }

    private CustomGroup Group()
    {
        if (config.Groups.Find(g => g.Id == config.DeliveryGroupId) is { } group)
            return group;
        group = new CustomGroup { Name = GroupName };
        config.Groups.Add(group);
        config.DeliveryGroupId = group.Id;
        return group;
    }

    private static SupplyWindow* OpenWindow()
    {
        var agents = AgentModule.Instance();
        var agent = agents == null ? null : agents->GetAgentByInternalId(AgentId.HugeCraftworksSupply);
        return agent == null ? null : *(SupplyWindow**)((byte*)agent + 0x30);
    }

    // Read from the game's code, as ClientStructs doesn't map this agent; the agent holds it only while the window is open.
    [StructLayout(LayoutKind.Explicit)]
    private struct SupplyWindow
    {
        private const int SlotsOffset = 0x40;
        private const int SlotSize = 12;
        private const uint EmptySlot = 9999;

        [FieldOffset(0)] public byte Facet;
        [FieldOffset(1)] public byte Rank;
        [FieldOffset(2)] public byte Done;
        [FieldOffset(3)] public byte Left;

        public int FilledSlots()
        {
            fixed (SupplyWindow* self = &this)
            {
                var filled = 0;
                for (var i = 0; i < Math.Min((int)Left, DeliveriesPerStep); i++)
                {
                    if (*(uint*)((byte*)self + SlotsOffset + i * SlotSize) != EmptySlot)
                        filled++;
                }
                return filled;
            }
        }
    }
}
