using System;
using System.Runtime.InteropServices;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace GlamKit;

// The game fills the tooltip's strings during ItemDetail's update, so they're changed just before it lays them out, as Simple Tweaks does.
internal sealed unsafe class ItemTooltip : IDisposable
{
    private const string GenerateSignature =
        "48 89 5C 24 ?? 55 56 57 41 54 41 55 41 56 41 57 48 83 EC ?? 48 8B 42 ?? 4C 8B EA";

    private const string Line = "Kept for glam: move it to the glamour dresser";
    private const string LaterLine = "Kept for later: worth keeping for its stats";
    private const string WishLine = "On your wishlist";
    private const string RemovalLine = "Marked for removal";
    private const int Description = 13;
    private const int ClassJobCategory = 22;
    private const int Level = 23;

    // The number holding which parts of the tooltip show, and the description's bit in it.
    private const int Visibility = 5;
    private const int DescriptionShown = 2;

    // Collectables add 500,000 to the item ID and HQ 1,000,000.
    private const uint ItemIdModifier = 500_000;
    internal const uint HqModifier = 1_000_000;

    // The UIColor row nearest this, as the game colours text by row.
    private const uint Purple = 0xC78CFF;
    private const uint Teal = 0x59D9BF;
    internal const uint Pink = 0xFF8CB3;
    internal const uint Orange = 0xFF9E33;
    private const uint White = 0xFFFFFF;

    private delegate void GenerateDelegate(AddonItemDetail* addon, NumberArrayData* numbers, StringArrayData* strings);

    private readonly IDataManager data;
    private readonly IGameGui gameGui;
    private readonly IAddonLifecycle lifecycle;
    private readonly IPluginLog log;
    private readonly Configuration config;
    private readonly JobLevels jobLevels;
    private readonly Wardrobe wardrobe;
    private readonly Hook<GenerateDelegate>? hook;
    private readonly ushort purple;
    private readonly ushort teal;
    private readonly ushort pink;
    private readonly ushort orange;
    private readonly ushort white;
    private byte[] lastJobLine = [];

    public ItemTooltip(IGameInteropProvider interop, IAddonLifecycle lifecycle, IDataManager data, IGameGui gameGui,
                       IPluginLog log, Configuration config, JobLevels jobLevels, Wardrobe wardrobe)
    {
        this.lifecycle = lifecycle;
        this.data = data;
        this.gameGui = gameGui;
        this.log = log;
        this.config = config;
        this.jobLevels = jobLevels;
        this.wardrobe = wardrobe;
        purple = Nearest(data, Purple);
        teal = Nearest(data, Teal);
        pink = Nearest(data, Pink);
        orange = Nearest(data, Orange);
        white = Nearest(data, White);
        try
        {
            hook = interop.HookFromSignature<GenerateDelegate>(GenerateSignature, Generate);
            hook.Enable();
        }
        catch (Exception e)
        {
            log.Warning(e, "Couldn't find the item tooltip, so it won't say an item is kept.");
        }
        lifecycle.RegisterListener(AddonEvent.PreDraw, "ItemDetail", UncolourEquipLevel);
    }

    public void Dispose()
    {
        lifecycle.UnregisterListener(AddonEvent.PreDraw, "ItemDetail", UncolourEquipLevel);
        hook?.Dispose();
    }

    private void Generate(AddonItemDetail* addon, NumberArrayData* numbers, StringArrayData* strings)
    {
        try
        {
            AddLine(numbers, strings);
            AddJobLevels(strings);
            AddGearsets(strings);
        }
        catch (Exception e)
        {
            log.Error(e, "Couldn't add to the item tooltip.");
        }
        hook!.Original(addon, numbers, strings);
    }

    internal static (uint Id, bool Hq) SplitItemId(ulong itemId) =>
        ((uint)(itemId % ItemIdModifier), itemId / HqModifier == 1);

    private uint HoveredItem() => HoveredItemAndQuality().Id;

    private (uint Id, bool Hq) HoveredItemAndQuality()
    {
        var agent = AgentItemDetail.Instance();
        return SplitItemId(agent != null && agent->ItemId != 0 ? agent->ItemId : gameGui.HoveredItem);
    }

    private void AddJobLevels(StringArrayData* strings)
    {
        if (!config.JobLevelsEnabled || strings == null || strings->Size <= ClassJobCategory)
            return;
        var current = strings->StringArray[ClassJobCategory].Value;
        if (current == null)
            return;
        var currentBytes = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(current);
        if (currentBytes.Length == 0 || currentBytes.SequenceEqual(lastJobLine))
            return;

        var (itemId, hq) = HoveredItemAndQuality();
        var line = jobLevels.Line(itemId, hq, SeString.Parse(currentBytes));
        if (line == null)
            return;

        var bytes = line.EncodeWithNullTerminator();
        lastJobLine = bytes[..^1];
        fixed (byte* text = bytes)
            strings->SetValue(ClassJobCategory, text, false, true, false);
    }

    private void AddGearsets(StringArrayData* strings)
    {
        if (!config.GearsetsEnabled || strings == null || strings->Size <= Level)
            return;
        var current = strings->StringArray[Level].Value;
        if (current == null)
            return;
        var gearsets = Gearsets.Line(data, HoveredItem());
        var level = SeString.Parse(current);
        if (gearsets == null || level.TextValue.Contains(gearsets))
            return;

        // Inserted after the level's own line, as other plugins hooking this may append to it before or after us.
        var split = level.Payloads.FindIndex(p => p is NewLinePayload);
        if (split < 0)
            split = level.Payloads.Count;
        var builder = new SeStringBuilder().Append(new SeString(level.Payloads[..split]))
            .Add(NewLinePayload.Payload).AddUiForeground(gearsets, white);
        builder.Append(new SeString(level.Payloads[split..]));
        var bytes = builder.Build().EncodeWithNullTerminator();
        fixed (byte* text = bytes)
            strings->SetValue(Level, text, false, true, false);
    }

    // The game colours the equip level against the current job even when that job can't wear the item. It sets the
    // colour on the text node after the tooltip is built, so it's reset to the description's before each draw.
    private void UncolourEquipLevel(AddonEvent type, AddonArgs args)
    {
        var addon = (AddonItemDetail*)args.Addon.Address;
        if (!config.JobLevelsEnabled || !config.UncolourUnwearableLevel || addon == null ||
            addon->LevelText == null || addon->DescriptionText == null ||
            jobLevels.CurrentJobCanWear(HoveredItem()) != false)
            return;
        addon->LevelText->TextColor = addon->DescriptionText->TextColor;
        addon->LevelText->EdgeColor = addon->DescriptionText->EdgeColor;
    }

    private void AddLine(NumberArrayData* numbers, StringArrayData* strings)
    {
        if (strings == null || strings->Size <= Description)
            return;
        var itemId = HoveredItem();
        var glam = config.GlamKeeperEnabled && config.IsKept(itemId);
        var later = config.KeepForLaterEnabled && config.IsKeptForLater(itemId);
        var wished = config.WishlistEnabled && config.IsWished(itemId);
        var removal = config.RemovalEnabled && wardrobe.IsMarkedForRemoval(itemId);
        if (!glam && !later && !wished && !removal)
            return;

        // Items without a description of their own have it hidden, so it's shown, as Allagan Tools does.
        if (numbers != null && numbers->Size > Visibility)
            numbers->IntArray[Visibility] |= DescriptionShown;

        var current = strings->StringArray[Description].Value;
        var description = current == null ? new SeString() : SeString.Parse(current);
        if (description.TextValue.Contains(Line) || description.TextValue.Contains(LaterLine) ||
            description.TextValue.Contains(WishLine) || description.TextValue.Contains(RemovalLine))
            return;

        var builder = new SeStringBuilder().Append(description);
        if (description.Payloads.Count > 0)
            builder.Add(NewLinePayload.Payload).Add(NewLinePayload.Payload);
        var first = true;
        foreach (var (line, colour, shown) in new[]
                 {
                     (Line, purple, glam), (LaterLine, teal, later), (WishLine, pink, wished), (RemovalLine, orange, removal),
                 })
        {
            if (!shown)
                continue;
            if (!first)
                builder.Add(NewLinePayload.Payload);
            builder.AddUiForeground(line, colour);
            first = false;
        }

        var bytes = builder.Build().EncodeWithNullTerminator();
        fixed (byte* text = bytes)
            strings->SetValue(Description, text, false, true, false);
    }

    internal static ushort Nearest(IDataManager data, uint rgb)
    {
        static int Distance(uint a, uint b) =>
            Math.Abs((int)(a >> 16 & 0xFF) - (int)(b >> 16 & 0xFF)) +
            Math.Abs((int)(a >> 8 & 0xFF) - (int)(b >> 8 & 0xFF)) +
            Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF));

        // Rows are RGBA; row 0 is the default text colour, so it is skipped.
        var best = (Row: 0u, Distance: int.MaxValue);
        foreach (var row in data.GetExcelSheet<UIColor>())
        {
            var distance = Distance(row.Dark >> 8, rgb);
            if (row.RowId != 0 && distance < best.Distance)
                best = (row.RowId, distance);
        }
        return (ushort)best.Row;
    }
}
