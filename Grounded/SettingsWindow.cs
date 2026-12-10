using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace Grounded;

internal sealed class SettingsWindow : Window
{
    private static readonly string[] DefaultRules = ["Ground only", "Flying allowed"];
    private static readonly string[] ExpansionRules = ["Use default", "Ground only", "Flying allowed"];
    private static readonly string[] ZoneRules = ["Use expansion's", "Ground only", "Flying allowed"];
    private static readonly string[] Durations = ["Until you change zone", "Until you dismount", "Until you end it"];

    private readonly Configuration config;
    private readonly Action changed;
    private readonly Zones zones;
    private readonly Grounding grounding;
    private readonly bool flightLockAvailable;
    private readonly List<Zone> extraZones = [];
    private string search = "";

    public SettingsWindow(Configuration config, Action changed, Zones zones, Grounding grounding,
                          bool flightLockAvailable)
        : base("Grounded###GroundedSettings")
    {
        this.config = config;
        this.changed = changed;
        this.zones = zones;
        this.grounding = grounding;
        this.flightLockAvailable = flightLockAvailable;
        Size = new Vector2(440, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        DrawStatus();
        DrawGeneral();
        DrawTemporary();
        DrawRules();
    }

    private void DrawStatus()
    {
        var color = grounding.ShownState switch
        {
            FlightState.Grounded => ImGuiColors.DalamudOrange,
            FlightState.Temporary => ImGuiColors.TankBlue,
            _ => ImGuiColors.DalamudGrey,
        };
        ImGui.TextColored(color, grounding.Summary());
        if (!flightLockAvailable)
            ImGui.TextColored(ImGuiColors.DalamudRed,
                              "Couldn't find the game's flight check (moved by a game update?), so flying isn't restricted.");
    }

    private void DrawGeneral()
    {
        ImGui.Spacing();
        var enabled = config.Enabled;
        if (ImGui.Checkbox("Enable Grounded", ref enabled))
            grounding.Enabled = enabled;

        var offAway = config.OffAwayFromHome;
        if (ImGui.Checkbox("Off while away from your home world", ref offAway))
        {
            config.OffAwayFromHome = offAway;
            changed();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Flying works as usual while you visit another world or Data Center.");

        var serverBar = config.ShowInServerBar;
        if (ImGui.Checkbox("Show in the server info bar", ref serverBar))
        {
            config.ShowInServerBar = serverBar;
            changed();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Click it there to turn Grounded on or off.");

        var notify = config.Notify;
        if (ImGui.Checkbox("Notify when flying is allowed or not", ref notify))
        {
            config.Notify = notify;
            changed();
        }
        ImGui.TextDisabled("/grounded toggle, on, off, status and fly work from a macro or Flick Wheel.");
    }

    private void DrawTemporary()
    {
        Heading("Temporary flight");
        var duration = (int)config.TemporaryDuration;
        if (Choice("Lasts", ref duration, Durations))
        {
            config.TemporaryDuration = (TemporaryDuration)duration;
            changed();
        }

        if (grounding.Temporary != null)
        {
            if (ImGui.Button("End temporary flight"))
                grounding.EndTemporary(Notice.Always);
            return;
        }

        ImGui.BeginDisabled(grounding.Off);
        if (ImGui.Button("Allow flying now"))
            grounding.AllowTemporarily(config.TemporaryDuration);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("For gathering, sightseeing or a quest that needs flying. Your settings stay as they are.");
    }

    private void DrawRules()
    {
        Heading("Where you can fly");
        var flyingAllowed = config.FlyingAllowed ? 1 : 0;
        if (Choice("Default", ref flyingAllowed, DefaultRules))
        {
            config.FlyingAllowed = flyingAllowed == 1;
            changed();
        }

        ImGui.Spacing();
        if (ImGui.BeginTable("expansions", 2, ImGuiTableFlags.SizingFixedFit))
        {
            foreach (var (id, name) in zones.Expansions)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(name);
                ImGui.TableNextColumn();
                RuleChoice($"##expansion{id}", config.Expansions, id, ExpansionRules);
            }
            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.TextDisabled("A zone's own setting comes first, then its expansion's, then the default.");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", "Search zones or expansions", ref search, 64);
        DrawZones();
    }

    private void DrawZones()
    {
        if (!ImGui.BeginTable("zones", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerH))
            return;

        ImGui.TableSetupScrollFreeze(0, 0);
        ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Expansion", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Rule", ImGuiTableColumnFlags.WidthFixed);

        // Zones without aether currents (the Diadem, Island Sanctuary) show while you're there or once they have a setting.
        extraZones.Clear();
        var here = grounding.Territory;
        if (here != 0 && !zones.IsFlightZone(here) && zones.Get(here) is { Name.Length: > 0 } current)
            extraZones.Add(current);
        foreach (var id in config.Zones.Keys)
            if (id != here && !zones.IsFlightZone(id) && zones.Get(id) is { } zone)
                extraZones.Add(zone);

        foreach (var zone in extraZones)
            DrawZone(zone, here);
        foreach (var zone in zones.FlightZones)
            DrawZone(zone, here);

        ImGui.EndTable();
    }

    private void DrawZone(Zone zone, uint here)
    {
        var expansion = zones.ExpansionName(zone.Expansion);
        if (search.Length > 0 && !zone.Name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
            !expansion.Contains(search, StringComparison.OrdinalIgnoreCase))
            return;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        if (zone.Id == here)
            ImGui.TextColored(ImGuiColors.ParsedGold, $"{zone.Name} (here)");
        else
            ImGui.TextUnformatted(zone.Name);
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(expansion);
        ImGui.TableNextColumn();
        RuleChoice($"##zone{zone.Id}", config.Zones, zone.Id, ZoneRules);
    }

    private static void Heading(string text)
    {
        ImGui.Spacing();
        ImGui.TextUnformatted(text);
        ImGui.Separator();
    }

    private void RuleChoice(string id, Dictionary<uint, bool> rules, uint key, string[] labels)
    {
        var index = rules.TryGetValue(key, out var allowed) ? allowed ? 2 : 1 : 0;
        if (!Choice(id, ref index, labels))
            return;
        if (index == 0)
            rules.Remove(key);
        else
            rules[key] = index == 2;
        changed();
    }

    private static bool Choice(string label, ref int index, string[] options)
    {
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        if (!ImGui.BeginCombo(label, options[index]))
            return false;

        var picked = false;
        for (var i = 0; i < options.Length; i++)
        {
            if (ImGui.Selectable(options[i], i == index) && i != index)
            {
                index = i;
                picked = true;
            }
        }
        ImGui.EndCombo();
        return picked;
    }
}
