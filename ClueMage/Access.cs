using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using ContentFinderCondition = Lumina.Excel.Sheets.ContentFinderCondition;

namespace ClueMage;

// Whether the character can get to a source yet: a duty they can queue for, or a zone where they've attuned to an aetheryte.
// Anything else, and everything before the character is loaded, counts as reachable.
internal sealed unsafe class Access(IPlayerState player, IUnlockState unlocks, IDataManager data)
{
    // ContentFinderCondition.ContentLinkType for an InstanceContent row, the only kind the unlock state answers for.
    private const byte InstanceContent = 1;

    public bool Reachable(Source source)
    {
        if (!player.IsLoaded)
            return true;
        if (source.DutyId != 0)
        {
            return data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(source.DutyId) is not { } duty ||
                   duty.ContentLinkType != InstanceContent || unlocks.IsRowRefUnlocked(duty.Content);
        }

        var ui = UIState.Instance();
        if (source.Aetherytes.Length == 0 || ui == null)
            return true;
        foreach (var aetheryte in source.Aetherytes)
        {
            if (ui->IsAetheryteUnlocked(aetheryte))
                return true;
        }
        return false;
    }
}
