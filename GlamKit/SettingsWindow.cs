using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Icons;
using static FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule;

namespace GlamKit;

internal sealed class SettingsWindow : Window
{
    private const ImGuiColorEditFlags ColorFlags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha;

    // Either ring slot hides rings, so only the first is listed.
    private static readonly (string Name, GearsetItemIndex Slot)[][] UpgradeSlots =
    [
        [("Weapons", GearsetItemIndex.MainHand), ("Off hands", GearsetItemIndex.OffHand)],
        [
            ("Head", GearsetItemIndex.Head), ("Body", GearsetItemIndex.Body), ("Hands", GearsetItemIndex.Hands),
            ("Legs", GearsetItemIndex.Legs), ("Feet", GearsetItemIndex.Feet),
        ],
        [
            ("Earrings", GearsetItemIndex.Ears), ("Necklaces", GearsetItemIndex.Neck),
            ("Bracelets", GearsetItemIndex.Wrists), ("Rings", GearsetItemIndex.RingRight),
        ],
    ];

    private readonly Configuration config;
    private readonly Action save;

    public static string SlotName(int slot) =>
        UpgradeSlots.SelectMany(row => row).FirstOrDefault(s => (int)s.Slot == slot).Name ?? "Other";

    public SettingsWindow(Configuration config, Action save)
        : base("GlamKit settings###GlamKitSettings", ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.config = config;
        this.save = save;
    }

    public override void Draw()
    {
        var glamOff = config.GlamOffEnabled;
        if (ImGui.Checkbox("Glam Off", ref glamOff))
        {
            config.GlamOffEnabled = glamOff;
            save();
        }
        Describe("Open the item menu on glamoured gear (right-click, or X on a controller) and choose",
                 "\"Glam Off\" to see it in the Fitting Room without its glamour.");

        ImGui.Spacing();
        var keeper = config.GlamKeeperEnabled;
        if (ImGui.Checkbox("Glam Keeper", ref keeper))
        {
            config.GlamKeeperEnabled = keeper;
            save();
        }
        Describe("Open the item menu on gear and choose \"Keep for Glam\". Kept gear is bordered in your",
                 "bags and Armoury Chest. Once it's in the glamour dresser or armoire, it stops being kept.",
                 "/glamkit lists it all.");

        ImGui.Indent();
        var color = config.KeeperColor;
        if (ImGui.ColorEdit4("Border colour", ref color, ColorFlags))
        {
            config.KeeperColor = color;
            save();
        }
        if (config.KeeperColor != Configuration.DefaultKeeperColor)
        {
            ImGui.SameLine();
            if (TablerIcons.Button(TablerIcon.ArrowBackUp))
            {
                config.KeeperColor = Configuration.DefaultKeeperColor;
                save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Reset");
        }
        ImGui.Unindent();

        ImGui.Spacing();
        var later = config.KeepForLaterEnabled;
        if (ImGui.Checkbox("Keep for Later", ref later))
        {
            config.KeepForLaterEnabled = later;
            save();
        }
        Describe("For gear worth keeping for its stats or item level. Open the item menu on gear and choose",
                 "\"Keep for Later\". It's bordered in your bags and Armoury Chest until you stop keeping it.");

        ImGui.Indent();
        var laterColor = config.LaterColor;
        if (ImGui.ColorEdit4("Border colour##later", ref laterColor, ColorFlags))
        {
            config.LaterColor = laterColor;
            save();
        }
        if (config.LaterColor != Configuration.DefaultLaterColor)
        {
            ImGui.SameLine();
            if (TablerIcons.Button(TablerIcon.ArrowBackUp, "later"))
            {
                config.LaterColor = Configuration.DefaultLaterColor;
                save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Reset");
        }
        ImGui.Unindent();

        ImGui.Spacing();
        var wishlist = config.WishlistEnabled;
        if (ImGui.Checkbox("Wishlist", ref wishlist))
        {
            config.WishlistEnabled = wishlist;
            save();
        }
        Describe("Open the item menu in a shop, the Market Board or on an item link and choose \"Add to Wishlist\",",
                 "or search in /glamkit. Wished items have a heart in shop and Market Board lists until you get them.");

        ImGui.Indent();
        var wishColor = config.WishColor;
        if (ImGui.ColorEdit4("Heart colour", ref wishColor, ColorFlags))
        {
            config.WishColor = wishColor;
            save();
        }
        if (config.WishColor != Configuration.DefaultWishColor)
        {
            ImGui.SameLine();
            if (TablerIcons.Button(TablerIcon.ArrowBackUp, "wish"))
            {
                config.WishColor = Configuration.DefaultWishColor;
                save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Reset");
        }
        ImGui.Unindent();

        ImGui.Spacing();
        var jobLevels = config.JobLevelsEnabled;
        if (ImGui.Checkbox("Job Levels", ref jobLevels))
        {
            config.JobLevelsEnabled = jobLevels;
            save();
        }
        Describe("Gear tooltips show your level on each job that can wear it: green from its level to a few",
                 "above, yellow a few below, grey otherwise. Gear most jobs can wear shows only the green jobs.");

        ImGui.Indent();
        var green = config.GreenAbove;
        if (LevelSlider("Green up to", "levels above", ref green))
        {
            config.GreenAbove = green;
            save();
        }

        var yellow = config.YellowBelow;
        if (LevelSlider("Yellow up to", "levels below", ref yellow))
        {
            config.YellowBelow = yellow;
            save();
        }

        var uncolour = config.UncolourUnwearableLevel;
        if (ImGui.Checkbox("Colour the equip level only if your current job can wear it", ref uncolour))
        {
            config.UncolourUnwearableLevel = uncolour;
            save();
        }

        var upgrades = config.MarkUpgrades;
        if (ImGui.Checkbox("Mark jobs it's an upgrade for (more main stat than their gear set, then item level)", ref upgrades))
        {
            config.MarkUpgrades = upgrades;
            save();
        }
        ImGui.BeginDisabled(!config.MarkUpgrades);
        ImGui.Indent();
        UpgradeSlotCheckboxes();
        ImGui.Unindent();
        ImGui.EndDisabled();
        ImGui.Unindent();

        ImGui.Spacing();
        var gearsets = config.GearsetsEnabled;
        if (ImGui.Checkbox("Gear Sets", ref gearsets))
        {
            config.GearsetsEnabled = gearsets;
            save();
        }
        Describe("Gear tooltips say which jobs' gear sets use the item, e.g. \"Equipped - NIN\".");

        ImGui.Spacing();
        var outgrown = config.OutgrownEnabled;
        if (ImGui.Checkbox("Outgrown Gear", ref outgrown))
        {
            config.OutgrownEnabled = outgrown;
            save();
        }
        Describe("Gear no job of yours will use is bordered in your bags and Armoury Chest: it's in no gear set, not kept",
                 "or wished for, and no better than the gear sets of your jobs that can wear it, even at their level.");

        ImGui.Indent();
        var outgrownColor = config.OutgrownColor;
        if (ImGui.ColorEdit4("Border colour##outgrown", ref outgrownColor, ColorFlags))
        {
            config.OutgrownColor = outgrownColor;
            save();
        }
        if (config.OutgrownColor != Configuration.DefaultOutgrownColor)
        {
            ImGui.SameLine();
            if (TablerIcons.Button(TablerIcon.ArrowBackUp, "outgrown"))
            {
                config.OutgrownColor = Configuration.DefaultOutgrownColor;
                save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Reset");
        }
        ImGui.Unindent();

        ImGui.Spacing();
        var removal = config.RemovalEnabled;
        if (ImGui.Checkbox("Removal Marks", ref removal))
        {
            config.RemovalEnabled = removal;
            save();
        }
        Describe("Open the item menu on stored gear in the dresser, armoire, Fitting Room or a glamour plate and choose",
                 "\"Mark for Removal\", or in Gear Selection click a piece's trash button (X on a controller).",
                 "GlamKit never removes anything; the mark clears once the piece is gone.");

        ImGui.Indent();
        var removalColor = config.RemovalColor;
        if (ImGui.ColorEdit4("Mark colour##removal", ref removalColor, ColorFlags))
        {
            config.RemovalColor = removalColor;
            save();
        }
        if (config.RemovalColor != Configuration.DefaultRemovalColor)
        {
            ImGui.SameLine();
            if (TablerIcons.Button(TablerIcon.ArrowBackUp, "removal"))
            {
                config.RemovalColor = Configuration.DefaultRemovalColor;
                save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Reset");
        }
        ImGui.Unindent();

        ImGui.Spacing();
        var compareAs = config.CompareAsEnabled;
        if (ImGui.Checkbox("Compare as Another Job", ref compareAs))
        {
            config.CompareAsEnabled = compareAs;
            save();
        }
        Describe("Item Comparison uses the gear set of a job that can wear the item when yours can't. Arrows on the window",
                 "(or L1/R1) flip through the jobs that can wear it.");
    }

    private void UpgradeSlotCheckboxes()
    {
        var style = ImGui.GetStyle();
        var column = UpgradeSlots.SelectMany(row => row).Max(s => ImGui.CalcTextSize(s.Name).X) +
                     ImGui.GetFrameHeight() + style.ItemInnerSpacing.X + style.ItemSpacing.X * 2;
        foreach (var row in UpgradeSlots)
        {
            var start = ImGui.GetCursorPosX();
            for (var i = 0; i < row.Length; i++)
            {
                if (i > 0)
                    ImGui.SameLine(start + i * column);
                var (name, slot) = row[i];
                var shown = !config.HiddenUpgradeSlots.Contains((int)slot);
                if (!ImGui.Checkbox(name, ref shown))
                    continue;
                if (shown)
                    config.HiddenUpgradeSlots.Remove((int)slot);
                else
                    config.HiddenUpgradeSlots.Add((int)slot);
                save();
            }
        }
    }

    private static bool LevelSlider(string before, string after, ref int value)
    {
        var start = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(before);
        ImGui.SameLine(start + ImGui.CalcTextSize("Yellow up to").X + ImGui.GetStyle().ItemSpacing.X);
        ImGui.SetNextItemWidth(120);
        var changed = ImGui.SliderInt($"##{before}", ref value, 0, 30);
        ImGui.SameLine();
        ImGui.TextUnformatted(after);
        return changed;
    }

    private static void Describe(params string[] lines)
    {
        ImGui.Indent();
        foreach (var line in lines)
            ImGui.TextDisabled(line);
        ImGui.Unindent();
    }
}
