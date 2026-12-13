using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace JobProfiles;

internal sealed class Flight(IClientState clientState, IDataManager data, IUnlockState unlocks)
{
    // Only zones where flying can be unlocked have a set of aether currents, so towns and duties don't count as locked.
    public bool Locked() =>
        data.GetExcelSheet<TerritoryType>().TryGetRow(clientState.TerritoryType, out var zone) &&
        zone.AetherCurrentCompFlgSet is { RowId: not 0, ValueNullable: { } currents } &&
        !unlocks.IsAetherCurrentCompFlgSetUnlocked(currents);
}
