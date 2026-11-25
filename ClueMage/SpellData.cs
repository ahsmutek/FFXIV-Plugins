using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Maps;

namespace ClueMage;

internal enum SourceKind { OpenWorld, Hunt, Dungeon, Trial, Raid, Carnivale, Totem, Quest, Other }

public enum SourceGroup { OpenWorld, Dungeons, TrialsAndRaids, Other }

// Coord is FFXIV Collect's map coordinate, rounded, so it stands for an area rather than a spawn point. Expansion is an
// ExVersion row, null for the Masked Carnivale and the like; Aetherytes are the zone's, to tell if it's been reached.
internal sealed record Source(SourceKind Kind, string Enemy, uint[] NameIds, uint TerritoryId, uint DutyId, string Where,
                              MapInfo? Map, Vector2? Coord, Vector2? Pixel, string? Aetheryte, string? Note, uint? Expansion,
                              uint[] Aetherytes)
{
    public SourceGroup Group => Kind switch
    {
        SourceKind.OpenWorld or SourceKind.Hunt => SourceGroup.OpenWorld,
        SourceKind.Dungeon => SourceGroup.Dungeons,
        SourceKind.Trial or SourceKind.Raid => SourceGroup.TrialsAndRaids,
        _ => SourceGroup.Other,
    };
}

internal sealed record Spell(int Index, uint Id, uint ActionId, int Number, string Name, uint Icon, AozAction Row, List<Source> Sources,
                             string Summary, string SearchText)
{
    public string Label { get; } = $"#{Number} {Name}";
}

// Spell sources from FFXIV Collect (spells.json), matched to the game's enemies, zones and duties by their English names.
internal sealed class SpellData
{
    private const byte AetheryteMarker = 3;

    private sealed record Entry(int Number, List<SourceEntry> Sources);

    private sealed record SourceEntry(string Kind, string? Enemy, string? Place, string? Duty, float[]? Coord, int[]? Stages,
                                      string? Rank, string? Note);

    private readonly IDataManager data;
    private readonly Dictionary<int, Spell> byNumber = [];
    private readonly Dictionary<uint, Spell> byAction = [];
    private readonly Dictionary<(uint Territory, uint NameId), List<Spell>> byEnemy = [];
    private readonly Dictionary<uint, List<Spell>> byTerritory = [];
    private readonly Dictionary<string, uint[]> npcs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Map> zones = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ContentFinderCondition> duties = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, uint[]> aetherytes = [];

    public List<Spell> Spells { get; } = [];

    // The expansions sources are in, for the settings.
    public List<(uint Id, string Name)> Expansions { get; } = [];

    // Names from spells.json the game data didn't match, for /cluemage debug.
    public List<string> Unmatched { get; } = [];

    public SpellData(IDataManager data)
    {
        this.data = data;
        using var stream = typeof(SpellData).Assembly.GetManifestResourceStream("spells.json")
                           ?? throw new InvalidOperationException("spells.json isn't embedded.");
        var entries = (JsonSerializer.Deserialize<List<Entry>>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [])
            .ToDictionary(e => e.Number);
        LoadNames(entries.Values);

        var transient = data.GetExcelSheet<AozActionTransient>();
        var rows = data.GetExcelSheet<AozAction>()
                       .Where(r => r.Rank != 0 && transient.GetRowOrDefault(r.RowId) is { Number: > 0 })
                       .Select(r => (Row: r, Info: transient.GetRow(r.RowId)))
                       .OrderBy(r => r.Info.Number)
                       .ToList();
        foreach (var (row, info) in rows)
        {
            var sources = entries.TryGetValue(info.Number, out var entry) ? entry.Sources.Select(Resolve).ToList() : [];
            var name = row.Action.ValueNullable?.Name.ExtractText() is { Length: > 0 } n ? n : $"Spell {info.Number}";
            var searchText = string.Join('\n', sources.SelectMany(s => new[] { s.Enemy, s.Where, s.Note ?? "" }).Prepend(name));
            var spell = new Spell(Spells.Count, row.RowId, row.Action.RowId, info.Number, name, info.Icon, row, sources,
                                  Summarize(sources), searchText);
            Spells.Add(spell);
            byNumber[spell.Number] = spell;
            byAction[spell.ActionId] = spell;
            Index(spell);
        }

        var used = Spells.SelectMany(s => s.Sources).Select(s => s.Expansion).ToHashSet();
        foreach (var expansion in data.GetExcelSheet<ExVersion>())
        {
            if (used.Contains(expansion.RowId))
                Expansions.Add((expansion.RowId, expansion.Name.ExtractText()));
        }

        npcs.Clear();
        zones.Clear();
        duties.Clear();
        aetherytes.Clear();
    }

    public Spell? ByNumber(int number) => byNumber.GetValueOrDefault(number);

    public Spell? ByAction(uint actionId) => byAction.GetValueOrDefault(actionId);

    public IReadOnlyList<Spell> TaughtBy(uint territoryId, uint nameId) =>
        byEnemy.TryGetValue((territoryId, nameId), out var spells) ? spells : [];

    public IReadOnlyList<Spell> In(uint territoryId) => byTerritory.TryGetValue(territoryId, out var spells) ? spells : [];

    // Every word must match: a number matches the spell's number, anything else part of its name or a source.
    public static bool Matches(Spell spell, string[] words) =>
        words.All(w => int.TryParse(w.TrimStart('#'), out var number)
                           ? number == spell.Number
                           : spell.SearchText.Contains(w, StringComparison.OrdinalIgnoreCase));

    private void LoadNames(IEnumerable<Entry> entries)
    {
        var wanted = entries.SelectMany(e => e.Sources)
                            .SelectMany(s => s.Enemy?.Split(" & ") ?? [])
                            .Select(Key)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var npc in data.GetExcelSheet<BNpcName>(ClientLanguage.English))
        {
            var name = Key(npc.Singular.ExtractText());
            if (wanted.Contains(name))
                npcs[name] = npcs.TryGetValue(name, out var ids) ? [.. ids, npc.RowId] : [npc.RowId];
        }

        var places = data.GetExcelSheet<PlaceName>(ClientLanguage.English);
        foreach (var map in data.GetExcelSheet<Map>())
        {
            if (map.TerritoryType.ValueNullable?.TerritoryIntendedUse.RowId == 1 &&
                places.GetRowOrDefault(map.PlaceName.RowId)?.Name.ExtractText() is { Length: > 0 } zone)
                zones.TryAdd(Key(zone), map);
        }

        foreach (var duty in data.GetExcelSheet<ContentFinderCondition>(ClientLanguage.English))
        {
            if (duty.Name.ExtractText() is { Length: > 0 } name)
                duties.TryAdd(Key(name), duty);
        }

        foreach (var group in data.GetExcelSheet<Aetheryte>().Where(a => a.IsAetheryte && a.Territory.RowId != 0)
                                  .GroupBy(a => a.Territory.RowId))
            aetherytes[group.Key] = group.Select(a => a.RowId).ToArray();
    }

    private Source Resolve(SourceEntry entry)
    {
        var kind = Enum.TryParse<SourceKind>(entry.Kind, true, out var parsed) ? parsed : SourceKind.Other;
        var enemies = entry.Enemy?.Split(" & ") ?? [];
        var nameIds = new List<uint>();
        var enemyNames = new List<string>();
        foreach (var enemy in enemies)
        {
            if (npcs.TryGetValue(Key(enemy), out var ids))
            {
                nameIds.AddRange(ids);
                enemyNames.Add(EnemyName(ids[0], enemy));
            }
            else
            {
                if (kind != SourceKind.Carnivale)
                    Unmatched.Add($"enemy \"{enemy}\"");
                enemyNames.Add(enemy);
            }
        }

        uint territory = 0, duty = 0;
        uint? expansion = null;
        uint[] zoneAetherytes = [];
        MapInfo? mapInfo = null;
        Vector2? coord = null, pixel = null;
        string? aetheryte = null;
        string where;
        switch (kind)
        {
            case SourceKind.OpenWorld or SourceKind.Hunt when entry.Place != null:
                where = entry.Place;
                if (!zones.TryGetValue(Key(entry.Place), out var map))
                {
                    Unmatched.Add($"zone \"{entry.Place}\"");
                    break;
                }
                mapInfo = MapInfo.Of(map);
                territory = mapInfo.TerritoryId;
                expansion = map.TerritoryType.ValueNullable?.ExVersion.RowId;
                zoneAetherytes = aetherytes.GetValueOrDefault(territory, []);
                where = map.PlaceName.ValueNullable?.Name.ExtractText() is { Length: > 0 } zone ? zone : entry.Place;
                if (entry.Coord is [var x, var y])
                {
                    coord = new Vector2(x, y);
                    pixel = mapInfo.PixelOf(coord.Value);
                    aetheryte = NearestAetheryte(map, pixel.Value);
                }
                break;
            case SourceKind.Dungeon or SourceKind.Trial or SourceKind.Raid when entry.Duty != null:
                where = entry.Duty;
                if (!duties.TryGetValue(Key(entry.Duty), out var found))
                {
                    Unmatched.Add($"duty \"{entry.Duty}\"");
                    break;
                }
                duty = found.RowId;
                territory = found.TerritoryType.RowId;
                expansion = found.TerritoryType.ValueNullable?.ExVersion.RowId;
                where = Capitalized(data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(duty)?.Name.ExtractText()) ?? entry.Duty;
                break;
            case SourceKind.Carnivale:
                where = entry.Stages is { Length: > 0 } stages
                            ? "Masked Carnivale " + string.Join(" & ", stages.Select(s => $"#{s}"))
                            : "Masked Carnivale";
                break;
            case SourceKind.Totem:
                where = "Whalaqee Totem";
                break;
            default:
                where = entry.Note ?? "";
                return new Source(kind, "", [], 0, 0, where, null, null, null, null, null, null, []);
        }

        var note = kind == SourceKind.Hunt && entry.Rank != null ? $"{entry.Rank} rank hunt" : entry.Note;
        return new Source(kind, string.Join(" & ", enemyNames), nameIds.ToArray(), territory, duty, where, mapInfo, coord, pixel,
                          aetheryte, note, expansion, zoneAetherytes);
    }

    // Most enemy names are stored lowercase, e.g. "killer wespe".
    private string EnemyName(uint nameId, string english) =>
        data.GetExcelSheet<BNpcName>().GetRowOrDefault(nameId)?.Singular.ExtractText() is { Length: > 0 } name
            ? char.IsLower(name[0]) ? string.Join(' ', name.Split(' ').Select(w => Capitalized(w) ?? w)) : name
            : english;

    private string? NearestAetheryte(Map map, Vector2 pixel)
    {
        if (!data.GetSubrowExcelSheet<MapMarker>().TryGetRow(map.MapMarkerRange, out var markers))
            return null;
        var aetherytes = data.GetExcelSheet<Aetheryte>();
        string? nearest = null;
        var nearestDistance = float.MaxValue;
        foreach (var marker in markers)
        {
            if (marker.DataType != AetheryteMarker)
                continue;
            var distance = Vector2.DistanceSquared(new Vector2(marker.X, marker.Y), pixel);
            if (distance < nearestDistance &&
                aetherytes.GetRowOrDefault(marker.DataKey.RowId)?.PlaceName.ValueNullable?.Name.ExtractText() is { Length: > 0 } name)
            {
                nearest = name;
                nearestDistance = distance;
            }
        }
        return nearest;
    }

    private void Index(Spell spell)
    {
        foreach (var source in spell.Sources)
        {
            if (source.TerritoryId == 0)
                continue;
            Add(byTerritory, source.TerritoryId, spell);
            foreach (var nameId in source.NameIds)
                Add(byEnemy, (source.TerritoryId, nameId), spell);
        }
    }

    private static void Add<TKey>(Dictionary<TKey, List<Spell>> index, TKey key, Spell spell) where TKey : notnull
    {
        if (!index.TryGetValue(key, out var spells))
            index[key] = spells = [];
        if (!spells.Contains(spell))
            spells.Add(spell);
    }

    private static string Summarize(List<Source> sources)
    {
        var kinds = sources.Select(s => s.Kind switch
                           {
                               SourceKind.OpenWorld => "Open world",
                               SourceKind.Carnivale => "Carnivale",
                               _ => s.Kind.ToString(),
                           })
                           .Distinct();
        return sources.Count == 0 ? "No known sources" : string.Join(" · ", kinds);
    }

    // FFXIV Collect and the game disagree on a leading "The" and on curly apostrophes, e.g. Sea of Clouds and the Dragon’s Neck.
    private static string Key(string name)
    {
        var plain = name.Replace('’', '\'').Trim();
        return plain.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? plain[4..] : plain;
    }

    // Duty names start lowercase, e.g. "the Burn".
    private static string? Capitalized(string? name) =>
        string.IsNullOrEmpty(name) ? null : char.ToUpperInvariant(name[0]) + name[1..];
}
