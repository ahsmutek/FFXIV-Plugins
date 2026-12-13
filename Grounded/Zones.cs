using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace Grounded;

internal sealed record Zone(uint Id, string Name, uint Expansion);

internal sealed class Zones
{
    private readonly IUnlockState unlocks;
    private readonly ExcelSheet<TerritoryType> territories;
    private readonly Dictionary<uint, string> expansionNames;
    private readonly HashSet<uint> flightZoneIds;

    public Zones(IDataManager data, IUnlockState unlocks)
    {
        this.unlocks = unlocks;
        territories = data.GetExcelSheet<TerritoryType>();
        Expansions = data.GetExcelSheet<ExVersion>()
                         .Select(row => (row.RowId, Name: row.Name.ExtractText()))
                         .Where(e => e.Name.Length > 0)
                         .ToList();
        expansionNames = Expansions.ToDictionary(e => e.Id, e => e.Name);
        // Field zones with aether currents are where flying is unlocked.
        FlightZones = territories.Where(row => row.AetherCurrentCompFlgSet.RowId != 0)
                                 .Select(ToZone)
                                 .Where(zone => zone.Name.Length > 0)
                                 .OrderBy(zone => zone.Expansion)
                                 .ThenBy(zone => zone.Id)
                                 .ToList();
        flightZoneIds = FlightZones.Select(zone => zone.Id).ToHashSet();
    }

    public IReadOnlyList<(uint Id, string Name)> Expansions { get; }

    public IReadOnlyList<Zone> FlightZones { get; }

    public bool IsFlightZone(uint territory) => flightZoneIds.Contains(territory);

    public bool FlyingUnlocked(uint territory) =>
        territories.GetRowOrDefault(territory)?.AetherCurrentCompFlgSet.ValueNullable is { } currents &&
        unlocks.IsAetherCurrentCompFlgSetUnlocked(currents);

    public Zone? Get(uint territory) =>
        territories.GetRowOrDefault(territory) is { } row ? ToZone(row) : null;

    public uint? ExpansionOf(uint territory) => territories.GetRowOrDefault(territory)?.ExVersion.RowId;

    public string ExpansionName(uint expansion) => expansionNames.GetValueOrDefault(expansion, "");

    private static Zone ToZone(TerritoryType row) =>
        new(row.RowId, row.PlaceName.ValueNullable?.Name.ExtractText() ?? "", row.ExVersion.RowId);
}
