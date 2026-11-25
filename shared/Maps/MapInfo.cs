using System.Numerics;
using Lumina.Excel.Sheets;

namespace Maps;

// Pixels are on the 2048px map texture; coords are the 1–42 map coordinates the game shows; world is (X, Z).
internal sealed record MapInfo(uint TerritoryId, uint MapId, string Texture, float Scale, Vector2 Offset)
{
    public static MapInfo Of(Map map)
    {
        var id = map.Id.ExtractText();
        return new MapInfo(map.TerritoryType.RowId, map.RowId, $"ui/map/{id}/{id.Replace("/", "")}_m.tex", map.SizeFactor / 100f,
                           new Vector2(map.OffsetX, map.OffsetY));
    }

    public Vector2 CoordOf(Vector2 world) => 41f / Scale * (((world + Offset) * Scale + new Vector2(1024)) / 2048f) + Vector2.One;

    public Vector2 CoordOfPixel(Vector2 pixel) => 41f / Scale * (pixel / 2048f) + Vector2.One;

    public Vector2 PixelOf(Vector2 coord) => (coord - Vector2.One) * Scale / 41f * 2048f;

    public Vector2 PixelOfWorld(Vector2 world) => (world + Offset) * Scale + new Vector2(1024);

    public Vector2 WorldOf(Vector2 pixel) => (pixel - new Vector2(1024)) / Scale - Offset;
}
