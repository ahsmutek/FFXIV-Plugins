using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace Maps;

// A square map preview; callers draw their markers at ScreenOf between Begin and End. Without zooming it always shows the
// whole map; with it, the wheel zooms around the mouse and dragging pans.
internal sealed class MapView(ITextureProvider textures, bool zoomable = false)
{
    private const float Full = 2048f;
    private const float MaxZoom = 8f;
    private const float WheelStep = 1.25f;
    // Framing keeps at least this much of the map around the points, so a single spot isn't zoomed all the way in.
    private const float MinFramedSpan = 400f;
    private static readonly Vector4 PlayerColor = new(0.3f, 0.7f, 1f, 1f);
    private static readonly Vector4 White = new(1f, 1f, 1f, 1f);

    private uint mapId;
    private float zoom = 1f;
    private Vector2 center = new(Full / 2);
    private Vector2 min;
    private float size;

    public void Begin(MapInfo map, float size)
    {
        if (map.MapId != mapId)
        {
            mapId = map.MapId;
            zoom = 1f;
            center = new Vector2(Full / 2);
        }
        this.size = size;
        min = ImGui.GetCursorScreenPos();
        if (zoomable)
            Interact();
        else
            ImGui.Dummy(new Vector2(size));

        var half = new Vector2(Full / 2 / zoom);
        if (zoomable)
            ImGui.PushClipRect(min, min + new Vector2(size), true);
        ImGui.GetWindowDrawList().AddImage(textures.GetFromGame(map.Texture).GetWrapOrEmpty().Handle, min, min + new Vector2(size),
                                           (center - half) / Full, (center + half) / Full);
    }

    public void End()
    {
        if (zoomable)
            ImGui.PopClipRect();
    }

    public Vector2 ScreenOf(Vector2 pixel) => min + ((pixel - center) * zoom / Full + new Vector2(0.5f)) * size;

    public void DrawPlayer(Vector2 pixel, float radius)
    {
        var drawList = ImGui.GetWindowDrawList();
        var at = ScreenOf(pixel);
        drawList.AddCircleFilled(at, radius, ImGui.GetColorU32(PlayerColor));
        drawList.AddCircle(at, radius, ImGui.GetColorU32(White), 0, 1.5f);
    }

    // Zooms to fit the points, for when the map is next drawn.
    public void Frame(MapInfo map, IReadOnlyCollection<Vector2> pixels)
    {
        mapId = map.MapId;
        zoom = 1f;
        center = new Vector2(Full / 2);
        if (pixels.Count == 0)
            return;

        var low = new Vector2(float.MaxValue);
        var high = new Vector2(float.MinValue);
        foreach (var pixel in pixels)
        {
            low = Vector2.Min(low, pixel);
            high = Vector2.Max(high, pixel);
        }
        var span = MathF.Max(MathF.Max(high.X - low.X, high.Y - low.Y) * 1.5f, MinFramedSpan);
        zoom = Math.Clamp(Full / span, 1f, MaxZoom);
        center = Clamp((low + high) / 2);
    }

    private void Interact()
    {
        // Keeps the D-pad on the window's buttons and lists.
        ImGuiP.PushItemFlag(ImGuiItemFlags.NoNav, true);
        ImGui.InvisibleButton("##map", new Vector2(size));
        ImGuiP.PopItemFlag();

        var io = ImGui.GetIO();
        if (ImGui.IsItemHovered() && io.MouseWheel != 0)
        {
            var under = PixelAt(io.MousePos);
            zoom = Math.Clamp(zoom * MathF.Pow(WheelStep, io.MouseWheel), 1f, MaxZoom);
            center = under - ((io.MousePos - min) / size - new Vector2(0.5f)) * Full / zoom;
        }
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f))
            center -= io.MouseDelta / size * Full / zoom;
        center = Clamp(center);
    }

    private Vector2 PixelAt(Vector2 screen) => center + ((screen - min) / size - new Vector2(0.5f)) * Full / zoom;

    private Vector2 Clamp(Vector2 at)
    {
        var half = Full / 2 / zoom;
        return Vector2.Clamp(at, new Vector2(half), new Vector2(Full - half));
    }
}
