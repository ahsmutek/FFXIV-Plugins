using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Controller;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using IconAtlasClient;
using Icons;
using Maps;
using ContentFinderCondition = Lumina.Excel.Sheets.ContentFinderCondition;

namespace ClueMage;

internal enum Tab { Here, Tracked, Spells, Settings }

internal sealed class MainWindow : Window
{
    private static readonly Vector4 Dim = new(0.6f, 0.6f, 0.6f, 1f);
    private static readonly Vector4 Seen = new(1f, 0.45f, 0.3f, 1f);
    private static readonly Vector4 White = new(1f, 1f, 1f, 1f);
    // FFXIV Collect rounds coordinates, so a source covers about this many map units around its point.
    private const float AreaRadius = 0.8f;
    // Below twice this, the side panel is left out.
    private const float MinListWidth = 260f;

    private static readonly (DiscoveryMode Mode, string Name)[] Modes =
    [
        (DiscoveryMode.Combined, "Any spell you haven't learned, tracked ones starred"),
        (DiscoveryMode.Discovery, "Any spell you haven't learned, none starred"),
        (DiscoveryMode.Focused, "Only spells you're tracking"),
        (DiscoveryMode.Off, "Nothing (no markers)"),
    ];

    private static readonly (MarkerIcon Icon, string Name)[] MarkerIcons =
    [
        (MarkerIcon.Spell, "Each spell's own icon"),
        (MarkerIcon.Job, "The Blue Mage job icon"),
        (MarkerIcon.FramedJob, "The Blue Mage job icon, framed"),
        (MarkerIcon.Custom, "An icon you pick"),
    ];

    private static readonly (SourceGroup Group, string Name)[] Groups =
    [
        (SourceGroup.OpenWorld, "Open world"),
        (SourceGroup.Dungeons, "Dungeons"),
        (SourceGroup.TrialsAndRaids, "Trials & raids"),
        (SourceGroup.Other, "Other"),
    ];

    private readonly SpellData data;
    private readonly Learned learned;
    private readonly Tracking tracking;
    private readonly Access access;
    private readonly Detector detector;
    private readonly Configuration config;
    private readonly Action save;
    private readonly Action mapSettingsChanged;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IGameGui gameGui;
    private readonly IDataManager gameData;
    private readonly ITextureProvider textures;
    private readonly IconPicker iconPicker;
    private readonly MapView mapView;
    private readonly PadTabs padTabs = new();

    private Tab tab = Tab.Here;
    private bool selectTab = true;
    private string query = string.Empty;

    private List<Spell> rows = [];
    private bool rowsStale = true;
    private Tab rowsTab;
    private uint rowsTerritory;
    private Spell? card;

    // A spell's sources, shown in its tab in place of the list until Back.
    private Spell? spell;
    private Tab spellTab;
    private int sourceIndex;
    private Source? framed;

    public MainWindow(SpellData data, Learned learned, Tracking tracking, Access access, Detector detector, Configuration config,
                      Action save, Action mapSettingsChanged, IClientState client, IObjectTable objects, IGameGui gameGui,
                      IDataManager gameData, ITextureProvider textures, IconPicker iconPicker)
        : base("ClueMage###ClueMage")
    {
        this.iconPicker = iconPicker;
        this.data = data;
        this.learned = learned;
        this.tracking = tracking;
        this.access = access;
        this.detector = detector;
        this.config = config;
        this.save = save;
        this.mapSettingsChanged = mapSettingsChanged;
        this.client = client;
        this.objects = objects;
        this.gameGui = gameGui;
        this.gameData = gameData;
        this.textures = textures;
        mapView = new MapView(textures, zoomable: true);
        Size = new Vector2(760, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 300) };
    }

    public void Invalidate() => rowsStale = true;

    public void Show(Tab which)
    {
        tab = which;
        selectTab = true;
        if (spellTab == which)
            spell = null;
        Bring();
    }

    public void Search(string text)
    {
        query = text;
        Invalidate();
        Show(Tab.Spells);
    }

    // From the spellbook, the window opens beside the book; B closes it and gives the controller back to the book.
    public void OpenSpell(Spell shown, Vector2? beside = null)
    {
        ShowSpell(shown, Tab.Spells);
        if (!IsOpen && beside != null)
        {
            Position = beside;
            PositionCondition = ImGuiCond.Appearing;
        }
        Bring();
    }

    // Brings the window back to the controller rather than closing it, since B only hands the controller back to the game.
    public void Cycle()
    {
        if (!IsOpen)
            Bring();
        else if (!IsFocused)
            BringToFront();
        else
            IsOpen = false;
    }

    public override void OnOpen() => Invalidate();

    public override void OnClose() => Position = null;

    public override void Draw()
    {
        if (ImGui.BeginTabBar("##tabs"))
        {
            DrawTab(Tab.Here, "Here", DrawHere);
            DrawTab(Tab.Tracked, "Tracked", DrawTracked);
            DrawTab(Tab.Spells, "Spells", DrawSpells);
            DrawTab(Tab.Settings, "Settings", DrawSettings);
            padTabs.End();
            ImGui.EndTabBar();
        }
        selectTab = false;
    }

    private void Bring()
    {
        IsOpen = true;
        BringToFront();
    }

    private void ShowSpell(Spell shown, Tab inTab)
    {
        if (spell != shown)
        {
            sourceIndex = Math.Max(0, shown.Sources.FindIndex(s => s.Map != null));
            framed = null;
        }
        spell = shown;
        spellTab = inTab;
        tab = inTab;
        selectTab = true;
    }

    private void DrawTab(Tab which, string label, Action draw)
    {
        if (!padTabs.Item(label, selectTab && tab == which))
            return;
        if (!selectTab && tab != which)
            tab = which;
        if (spell != null && spellTab == which)
            DrawSpell(spell);
        else
            draw();
        ImGui.EndTabItem();
    }

    private void DrawHere()
    {
        var here = Rows();
        if (here.Count == 0)
            ImGui.TextColored(Dim, "No known Blue Magic sources in this zone or duty.");
        else
            DrawSpellList(here);
    }

    private void DrawTracked()
    {
        var tracked = Rows();
        if (tracked.Count == 0)
            Wrapped("Track a spell from its page to star its enemies' markers and put its spots on the game's map.");
        else
            DrawSpellList(tracked);
    }

    private void DrawSpells()
    {
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##query", "Spell, number, enemy, zone or duty", ref query, 64))
            Invalidate();

        var unlearnedOnly = config.UnlearnedOnly;
        if (ImGui.Checkbox("Unlearned only", ref unlearnedOnly))
        {
            config.UnlearnedOnly = unlearnedOnly;
            Changed();
        }
        foreach (var (group, name) in Groups)
        {
            ImGui.SameLine();
            var shown = !config.HiddenGroups.Contains(group);
            if (!ImGui.Checkbox(name, ref shown))
                continue;
            if (shown)
                config.HiddenGroups.Remove(group);
            else
                config.HiddenGroups.Add(group);
            Changed();
        }
        if (config.HiddenExpansions.Count > 0 || config.ReachableOnly)
            ImGui.TextColored(Dim, "Some expansions or places you haven't unlocked are left out; see Settings.");

        var found = Rows();
        if (found.Count == 0)
            ImGui.TextColored(Dim, "No matches.");
        else
            DrawSpellList(found);
    }

    private List<Spell> Rows()
    {
        if (!rowsStale && rowsTab == tab && rowsTerritory == client.TerritoryType)
            return rows;
        rowsStale = false;
        rowsTab = tab;
        rowsTerritory = client.TerritoryType;

        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<Spell> found = tab switch
        {
            Tab.Here => data.In(client.TerritoryType),
            Tab.Tracked => data.Spells.Where(tracking.Has),
            _ => data.Spells.Where(s => (!config.UnlearnedOnly || learned.State(s) != SpellState.Learned) && Shown(s) &&
                                        SpellData.Matches(s, words)),
        };
        rows = found.ToList();
        return rows;
    }

    private bool Shown(Spell shown) =>
        shown.Sources.Count == 0 ? !config.HiddenGroups.Contains(SourceGroup.Other) : shown.Sources.Exists(Listed);

    private bool Listed(Source source) =>
        !config.HiddenGroups.Contains(source.Group) &&
        (source.Expansion is not { } expansion || !config.HiddenExpansions.Contains(expansion)) &&
        (!config.ReachableOnly || access.Reachable(source));

    private void DrawSpellList(List<Spell> list)
    {
        var avail = ImGui.GetContentRegionAvail();
        var side = avail.X >= MinListWidth * 2 ? avail.X / 2 : 0;
        var listWidth = side > 0 ? avail.X - side - ImGui.GetStyle().ItemSpacing.X : 0;
        Spell? clicked = null;
        if (card == null || !list.Contains(card))
            card = list[0];

        if (ImGui.BeginChild("##spells", new Vector2(listWidth, avail.Y)))
        {
            var height = ImGui.GetFrameHeight();
            var right = ImGui.GetContentRegionAvail().X;
            foreach (var row in list)
            {
                var start = ImGui.GetCursorPos();
                if (ImGui.Selectable($"##spell{row.Id}", false, ImGuiSelectableFlags.None, new Vector2(0, height)))
                    clicked = row;
                if (ImGui.IsItemHovered() || ImGui.IsItemFocused())
                    card = row;
                DrawTrackMenu(row);
                ImGui.SetCursorPos(start);
                DrawSpellRow(row, height, right);
            }
        }
        ImGui.EndChild();

        if (side > 0)
        {
            ImGui.SameLine();
            if (ImGui.BeginChild("##card", new Vector2(side, avail.Y)))
                DrawCard(card);
            ImGui.EndChild();
        }
        if (clicked != null)
            ShowSpell(clicked, tab);
    }

    private void DrawTrackMenu(Spell row)
    {
        if (!PadNav.ContextMenu($"##menu{row.Id}"))
            return;
        var tracked = tracking.Has(row);
        if (learned.State(row) == SpellState.Learned)
            ImGui.TextColored(Dim, "Learned");
        else if (ImGui.Selectable(tracked ? "Untrack" : "Track"))
            tracking.Set(row, !tracked);
        ImGui.EndPopup();
    }

    private void DrawSpellRow(Spell row, float height, float right)
    {
        var learnedIt = learned.State(row) == SpellState.Learned;
        var tracked = tracking.Has(row);
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var note = learnedIt ? "Learned" : row.Summary;
        var noteWidth = ImGui.CalcTextSize(note).X + (tracked ? TablerIcons.Width + spacing : 0);

        ImGui.Image(Icon(row), new Vector2(height));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        var room = right - noteWidth - spacing - ImGui.GetCursorPosX();
        ImGui.TextColored(learnedIt ? Dim : White, Fit(row.Label, room));
        ImGui.SameLine(right - noteWidth);
        if (tracked)
        {
            TablerIcons.Draw(TablerIcon.Star, WorldMarkers.Tracked);
            ImGui.SameLine();
        }
        ImGui.TextColored(Dim, note);
    }

    private void DrawCard(Spell shown)
    {
        DrawHeader(shown);
        ImGui.Separator();
        if (shown.Sources.Count == 0)
            ImGui.TextColored(Dim, "No known sources.");
        foreach (var source in shown.Sources)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            Wrapped(Describe(source), !access.Reachable(source));
        }
    }

    private void DrawHeader(Spell shown)
    {
        ImGui.Image(Icon(shown), new Vector2(ImGui.GetTextLineHeightWithSpacing() * 2));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextUnformatted(shown.Label);
        ImGui.TextColored(Dim, learned.State(shown) switch
        {
            SpellState.Learned => "Learned",
            SpellState.Unlearned => tracking.Has(shown) ? "Not learned · tracked" : "Not learned",
            _ => "Log in to see if it's learned",
        });
        ImGui.EndGroup();
    }

    private void DrawSpell(Spell shown)
    {
        if (ImGui.Button("‹ Back"))
        {
            spell = null;
            return;
        }
        if (learned.State(shown) != SpellState.Learned)
        {
            ImGui.SameLine();
            var tracked = tracking.Has(shown);
            if (ImGui.Button(tracked ? "Untrack" : "Track"))
                tracking.Set(shown, !tracked);
        }
        DrawHeader(shown);
        ImGui.Separator();
        if (shown.Sources.Count == 0)
        {
            ImGui.TextColored(Dim, "No known sources.");
            return;
        }

        sourceIndex = Math.Clamp(sourceIndex, 0, shown.Sources.Count - 1);
        var avail = ImGui.GetContentRegionAvail();
        var side = avail.X >= MinListWidth * 2 ? avail.X / 2 : 0;
        var listWidth = side > 0 ? avail.X - side - ImGui.GetStyle().ItemSpacing.X : 0;
        if (ImGui.BeginChild("##sources", new Vector2(listWidth, side > 0 ? avail.Y : avail.Y / 2)))
        {
            for (var i = 0; i < shown.Sources.Count; i++)
            {
                var reachable = access.Reachable(shown.Sources[i]);
                if (!reachable)
                    ImGui.PushStyleColor(ImGuiCol.Text, Dim);
                if (ImGui.Selectable($"{Describe(shown.Sources[i])}##source{i}", i == sourceIndex))
                    sourceIndex = i;
                if (!reachable)
                    ImGui.PopStyleColor();
                if (ImGui.IsItemFocused() && PadNav.Navigating)
                    sourceIndex = i;
            }
        }
        ImGui.EndChild();

        if (side > 0)
            ImGui.SameLine();
        if (ImGui.BeginChild("##source", new Vector2(side, 0)))
            DrawSource(shown, shown.Sources[sourceIndex]);
        ImGui.EndChild();
    }

    private void DrawSource(Spell shown, Source source)
    {
        if (!access.Reachable(source))
            ImGui.TextColored(WorldMarkers.Tracked, source.DutyId != 0
                                                        ? "Not unlocked yet: you can't queue for this duty."
                                                        : "Not unlocked yet: no aetheryte attuned in this zone.");
        var avail = ImGui.GetContentRegionAvail();
        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetTextLineHeightWithSpacing() * 2;
        if (source.Map is { } map)
            DrawSourceMap(shown, source, map, MathF.Max(0, MathF.Min(avail.X, avail.Y - footer)));
        else
            DrawSourceText(source);

        var first = true;
        if (source.Map is { } flagMap && source.Pixel is { } pixel && Button("Flag", ref first))
            Flag(flagMap, pixel);
        if (source.Map is { } openMap && Button("Open map", ref first))
            OpenMap(openMap);
        if (source.DutyId != 0 && Button("Duty Finder", ref first))
            OpenDutyFinder(source.DutyId);
        if (source.Aetheryte != null)
            ImGui.TextColored(Dim, $"Nearest aetheryte: {source.Aetheryte}");
        if (source.Map != null && source.Note != null)
            Wrapped(source.Note);
    }

    private void DrawSourceMap(Spell shown, Source source, MapInfo map, float size)
    {
        if (framed != source)
        {
            framed = source;
            mapView.Frame(map, source.Pixel is { } at ? [at] : []);
        }

        mapView.Begin(map, size);
        var drawList = ImGui.GetWindowDrawList();
        var dot = MathF.Max(3f, size / 90f);
        if (source.Pixel is { } pixel)
        {
            var center = mapView.ScreenOf(pixel);
            var edge = mapView.ScreenOf(pixel + new Vector2(AreaRadius * map.Scale / 41f * 2048f, 0));
            var radius = MathF.Max(dot * 2, edge.X - center.X);
            drawList.AddCircleFilled(center, radius, ImGui.GetColorU32(WorldMarkers.Unlearned with { W = 0.25f }));
            drawList.AddCircle(center, radius, ImGui.GetColorU32(WorldMarkers.Unlearned), 0, 2f);
        }
        if (client.TerritoryType == map.TerritoryId)
        {
            foreach (var found in detector.Found)
            {
                if (!Teaches(found, shown) || detector.Live(found) is not { } enemy)
                    continue;
                DrawDiamond(drawList, mapView.ScreenOf(map.PixelOfWorld(new Vector2(enemy.Position.X, enemy.Position.Z))), dot * 1.8f);
            }
            if (objects.LocalPlayer is { } me)
                mapView.DrawPlayer(map.PixelOfWorld(new Vector2(me.Position.X, me.Position.Z)), dot);
        }
        mapView.End();

        ImGui.TextColored(Dim, source.Pixel != null ? "Ring: where it's found · diamond: seen nearby now" : "No known spot in this zone");
    }

    private static bool Teaches(Found found, Spell shown)
    {
        foreach (var (taught, _, _) in found.Spells)
        {
            if (taught == shown)
                return true;
        }
        return false;
    }

    private static void DrawDiamond(ImDrawListPtr drawList, Vector2 at, float radius)
    {
        var top = at - new Vector2(0, radius);
        var right = at + new Vector2(radius, 0);
        var bottom = at + new Vector2(0, radius);
        var left = at - new Vector2(radius, 0);
        drawList.AddQuadFilled(top, right, bottom, left, ImGui.GetColorU32(Seen));
        drawList.AddQuad(top, right, bottom, left, ImGui.GetColorU32(White), 1.5f);
    }

    private void DrawSourceText(Source source)
    {
        ImGui.TextUnformatted(source.Where);
        if (source.DutyId != 0 && gameData.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(source.DutyId) is { } duty)
        {
            var level = $"{source.Kind} · level {duty.ClassJobLevelRequired}";
            ImGui.TextColored(Dim, duty.ItemLevelRequired > 0 ? $"{level} · item level {duty.ItemLevelRequired}" : level);
        }
        if (source.Enemy.Length > 0)
            ImGui.TextUnformatted(source.Enemy);
        if (source.Note != null)
            Wrapped(source.Note);
        ImGui.Spacing();
    }

    private void DrawSettings()
    {
        ImGui.TextDisabled("Spells tab");
        ImGui.TextUnformatted("Show spells learned in");
        if (ImGui.BeginTable("##expansions", 3))
        {
            foreach (var (id, name) in data.Expansions)
            {
                ImGui.TableNextColumn();
                var shown = !config.HiddenExpansions.Contains(id);
                if (!ImGui.Checkbox(name, ref shown))
                    continue;
                if (shown)
                    config.HiddenExpansions.Remove(id);
                else
                    config.HiddenExpansions.Add(id);
                Changed();
            }
            ImGui.EndTable();
        }
        Check("Only places you can get to now", config.ReachableOnly, v => config.ReachableOnly = v);
        Describe("Leaves out duties you can't queue for yet and zones where you haven't attuned to an aetheryte. " +
                 "The Here and Tracked tabs still show everything.");

        Heading("Markers over enemies");
        ImGui.TextUnformatted("Mark enemies that teach");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##mode", Array.Find(Modes, m => m.Mode == config.Mode).Name))
        {
            foreach (var (option, name) in Modes)
            {
                if (ImGui.Selectable(name, option == config.Mode))
                {
                    config.Mode = option;
                    Changed();
                }
            }
            ImGui.EndCombo();
        }
        ImGui.BeginDisabled(config.Mode == DiscoveryMode.Off);
        DrawMarkerIconSetting();
        Check("Also when you're not on Blue Mage", config.OnAllJobs, v => config.OnAllJobs = v);
        Check("Also inside duties", config.InDuties, v => config.InDuties = v);
        Check("Spell names under the icons", config.ShowNames, v => config.ShowNames = v);
        Slider("Size", config.MarkerSize, 16f, 64f, "%.0f px", v => config.MarkerSize = v);
        Slider("Opacity", config.MarkerOpacity * 100, 20f, 100f, "%.0f%%", v => config.MarkerOpacity = v / 100);
        Slider("Height above the enemy", config.MarkerHeight, 0f, 5f, "%.1f yalms", v => config.MarkerHeight = v);
        Slider("Only enemies within", config.MaxDistance, 10f, 120f, "%.0f yalms", v => config.MaxDistance = v);
        ImGui.EndDisabled();

        Heading("Game map");
        var onMap = Check("Show tracked spells' spots on the map", config.NativeMap, v => config.NativeMap = v);
        var onMinimap = Check("Show tracked spells' spots on the minimap", config.NativeMinimap, v => config.NativeMinimap = v);
        if (onMap || onMinimap)
            mapSettingsChanged();

        Heading("Blue Magic Spellbook");
        Check("Look up unlearned spells from the spellbook", config.SpellbookLink, v => config.SpellbookLink = v);
        Describe("Point at an unlearned spell and click its magnifier, or select it with the controller and press X.");
    }

    private void DrawMarkerIconSetting()
    {
        ImGui.TextUnformatted("Marker icon");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##markerIcon", Array.Find(MarkerIcons, m => m.Icon == config.MarkerIcon).Name))
        {
            foreach (var (option, name) in MarkerIcons)
            {
                if (ImGui.Selectable(name, option == config.MarkerIcon))
                {
                    config.MarkerIcon = option;
                    save();
                }
            }
            ImGui.EndCombo();
        }
        if (WorldMarkers.SharedIcon(config) is not { } icon)
            return;

        var size = new Vector2(ImGui.GetFrameHeight());
        if (textures.TryGetFromGameIcon(new GameIconLookup(icon), out var texture))
            ImGui.Image(texture.GetWrapOrEmpty().Handle, size);
        else
            ImGui.Dummy(size);
        if (config.MarkerIcon != MarkerIcon.Custom)
            return;

        void Set(uint id)
        {
            config.CustomMarkerIcon = id;
            save();
        }
        ImGui.SameLine();
        var id = (int)icon;
        ImGui.SetNextItemWidth(110f);
        if (ImGui.InputInt("##markerIconId", ref id, 0, 0) && id > 0)
            Set((uint)id);
        ImGui.SameLine();
        iconPicker.Button("Choose…", "ClueMage, markers over enemies", icon, Set);
    }

    private static void Heading(string text)
    {
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextDisabled(text);
    }

    private static void Describe(string text)
    {
        ImGui.Indent();
        Wrapped(text);
        ImGui.Unindent();
    }

    private bool Check(string label, bool value, Action<bool> set)
    {
        if (!ImGui.Checkbox(label, ref value))
            return false;
        set(value);
        Changed();
        return true;
    }

    private void Slider(string label, float value, float min, float max, string format, Action<float> set)
    {
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.5f);
        if (ImGui.SliderFloat(label, ref value, min, max, format))
            set(value);
        if (ImGui.IsItemDeactivatedAfterEdit())
            save();
    }

    private void Changed()
    {
        save();
        Invalidate();
    }

    private static bool Button(string label, ref bool first)
    {
        if (!first)
            ImGui.SameLine();
        first = false;
        return ImGui.Button(label);
    }

    private void Flag(MapInfo map, Vector2 pixel)
    {
        var world = map.WorldOf(pixel);
        gameGui.OpenMapWithMapLink(map.TerritoryId, map.MapId, new Vector3(world.X, 0, world.Y));
    }

    private static unsafe void OpenMap(MapInfo map)
    {
        var agent = AgentMap.Instance();
        if (agent != null)
            agent->OpenMapByMapId(map.MapId, territoryId: map.TerritoryId);
    }

    // Only opens the Duty Finder on the duty; queueing is left to the player.
    private static unsafe void OpenDutyFinder(uint dutyId)
    {
        var agent = AgentContentsFinder.Instance();
        if (agent != null)
            agent->OpenRegularDuty(dutyId);
    }

    private ImTextureID Icon(Spell shown) => textures.GetFromGameIcon(new GameIconLookup(shown.Icon)).GetWrapOrEmpty().Handle;

    private static string Describe(Source source)
    {
        var where = source.Coord is { } c ? $"{source.Where} ({c.X:0}, {c.Y:0})" : source.Where;
        var line = source.Enemy.Length > 0 ? $"{source.Enemy} · {where}" : where;
        return source.Kind is SourceKind.Dungeon or SourceKind.Trial or SourceKind.Raid ? $"{line} ({source.Kind.ToString().ToLowerInvariant()})" : line;
    }

    private static void Wrapped(string text, bool dim = true)
    {
        ImGui.PushTextWrapPos();
        if (dim)
            ImGui.TextColored(Dim, text);
        else
            ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    private static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
            return text;
        for (var length = text.Length - 1; length > 0; length--)
        {
            var trimmed = text[..length].TrimEnd() + "…";
            if (ImGui.CalcTextSize(trimmed).X <= width)
                return trimmed;
        }
        return "…";
    }
}
