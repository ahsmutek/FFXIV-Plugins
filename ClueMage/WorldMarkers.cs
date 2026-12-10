using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Icons;

namespace ClueMage;

// Icons over enemies that teach a spell: one per spell, or one per enemy when every marker uses the same icon. Tracked
// spells get a gold star, and spells the enemy has used on Blue Mage a green tick.
internal sealed unsafe class WorldMarkers(IGameGui gameGui, ICondition condition, ITextureProvider textures, Detector detector,
                                          Configuration config)
{
    public const uint JobIcon = 62036;
    public const uint FramedJobIcon = 62136;
    public static readonly Vector4 Unlearned = new(0.35f, 0.7f, 1f, 1f);
    public static readonly Vector4 Tracked = new(1f, 0.8f, 0.25f, 1f);
    private static readonly Vector4 Used = new(0.3f, 0.8f, 0.35f, 1f);
    private static readonly Vector4 Shadow = new(0f, 0f, 0f, 0.75f);

    public void Draw()
    {
        if (detector.Found.Count == 0 || gameGui.GameUiHidden ||
            condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene] ||
            condition[ConditionFlag.WatchingCutscene78] || condition[ConditionFlag.BetweenAreas] ||
            condition[ConditionFlag.BetweenAreas51])
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var offset = ImGui.GetMainViewport().Pos;
        var size = config.MarkerSize * ImGuiHelpers.GlobalScale;
        var gap = size * 0.15f;
        foreach (var found in detector.Found)
        {
            if (detector.Live(found) is not { } enemy)
                continue;
            var head = enemy.Position + new Vector3(0, ((GameObject*)enemy.Address)->Height + config.MarkerHeight, 0);
            if (!gameGui.WorldToScreen(head, out var screen, out var inView) || !inView)
                continue;

            var shared = SharedIcon(config);
            var count = shared == null ? found.Spells.Count : 1;
            var min = offset + screen - new Vector2((count * size + (count - 1) * gap) / 2, size);
            if (shared is { } icon)
            {
                DrawIcon(drawList, icon, Any(found, s => s.Tracked), Any(found, s => s.Used), min, size);
            }
            else
            {
                foreach (var (spell, tracked, used) in found.Spells)
                {
                    DrawIcon(drawList, spell.Icon, tracked, used, min, size);
                    min.X += size + gap;
                }
            }

            if (config.ShowNames)
                DrawLabel(drawList, string.Join(", ", found.Spells.Select(s => s.Spell.Name)), offset + screen + new Vector2(0, gap));
        }
    }

    // The icon every marker uses, or null when each spell shows its own.
    public static uint? SharedIcon(Configuration config) => config.MarkerIcon switch
    {
        MarkerIcon.Job => JobIcon,
        MarkerIcon.FramedJob => FramedJobIcon,
        MarkerIcon.Custom => config.CustomMarkerIcon,
        _ => null,
    };

    private static bool Any(Found found, Func<(Spell Spell, bool Tracked, bool Used), bool> predicate)
    {
        foreach (var spell in found.Spells)
        {
            if (predicate(spell))
                return true;
        }
        return false;
    }

    private void DrawIcon(ImDrawListPtr drawList, uint iconId, bool tracked, bool used, Vector2 min, float size)
    {
        var alpha = config.MarkerOpacity;
        // A chosen icon ID may not exist.
        if (textures.TryGetFromGameIcon(new GameIconLookup(iconId), out var icon))
            drawList.AddImage(icon.GetWrapOrEmpty().Handle, min, min + new Vector2(size), Vector2.Zero, Vector2.One,
                              ImGui.GetColorU32(new Vector4(1, 1, 1, alpha)));
        if (used)
            DrawCheck(drawList, min + new Vector2(size), size * 0.5f, alpha);
        if (!tracked)
            return;

        var star = size * 0.5f;
        var at = new Vector2(min.X + size - star * 0.6f, min.Y - star * 0.4f);
        drawList.AddCircleFilled(at + new Vector2(star / 2), star * 0.55f, ImGui.GetColorU32(Fade(Shadow, alpha)));
        TablerIcons.DrawAt(drawList, TablerIcon.Star, at, star, ImGui.GetColorU32(Fade(Tracked, alpha)));
    }

    private static void DrawCheck(ImDrawListPtr drawList, Vector2 corner, float badge, float alpha)
    {
        var center = corner - new Vector2(badge * 0.2f);
        var radius = badge * 0.5f;
        drawList.AddCircleFilled(center, radius + 1.5f, ImGui.GetColorU32(Fade(Shadow, alpha)));
        drawList.AddCircleFilled(center, radius, ImGui.GetColorU32(Fade(Used, alpha)));
        var white = ImGui.GetColorU32(new Vector4(1, 1, 1, alpha));
        var thickness = MathF.Max(1.5f, badge * 0.14f);
        var left = center + new Vector2(-0.5f, 0f) * radius;
        var bottom = center + new Vector2(-0.12f, 0.38f) * radius;
        var right = center + new Vector2(0.52f, -0.4f) * radius;
        drawList.AddLine(left, bottom, white, thickness);
        drawList.AddLine(bottom, right, white, thickness);
    }

    private void DrawLabel(ImDrawListPtr drawList, string text, Vector2 top)
    {
        var at = top - new Vector2(ImGui.CalcTextSize(text).X / 2, 0);
        drawList.AddText(at + Vector2.One, ImGui.GetColorU32(Fade(Shadow, config.MarkerOpacity)), text);
        drawList.AddText(at, ImGui.GetColorU32(new Vector4(1, 1, 1, config.MarkerOpacity)), text);
    }

    private static Vector4 Fade(Vector4 color, float alpha) => color with { W = color.W * alpha };
}
