using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using Lumina.Excel.Sheets;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace Shortcuts;

internal readonly record struct ShortcutChoice(ShortcutKind Kind, uint RowId, string Name, uint IconId, string Category);

internal sealed class ShortcutCatalog
{
    private static readonly uint[] PickerActions =
    [
        26988, // the Aether Compass
    ];

    private const uint ChatLogToggleRow = 0;
    private const uint ChatLogIcon = 45;

    private static readonly (AgentId Agent, uint NameRow, uint Icon)[] Windows =
    [
        (AgentId.WeeklyBingo, 5600, 25987),       // Wondrous Tails
        (AgentId.MoogleCollection, 15870, 26067), // Mogpendium
    ];
    private const uint WondrousTailsRow = 0;
    private const uint WondrousTailsJournal = 2002023; // EventItem row

    private readonly IDataManager data;
    private readonly ICommandManager commands;
    private readonly IBuddyList buddies;
    private readonly ChatLogToggle? chatLog;
    private readonly HashSet<uint> menuIcons;
    private readonly Dictionary<uint, (uint Icon, long Until)> macroIcons = new();

    public ShortcutCatalog(IDataManager data, ICommandManager commands, IBuddyList buddies, ChatLogToggle? chatLog = null)
    {
        this.data = data;
        this.commands = commands;
        this.buddies = buddies;
        this.chatLog = chatLog;
        menuIcons = data.GetExcelSheet<MainCommand>().Where(row => row.Icon > 0).Select(row => (uint)row.Icon).ToHashSet();
    }

    public unsafe (string Name, uint IconId, bool KeyOutIcon)? Describe(IShortcut entry)
    {
        (string Name, uint Icon)? found = entry.Kind switch
        {
            ShortcutKind.MainCommand => data.GetExcelSheet<MainCommand>().TryGetRow(entry.RowId, out var row)
                ? (row.Name.ExtractText(), (uint)row.Icon) : null,
            ShortcutKind.GeneralAction => data.GetExcelSheet<GeneralAction>().TryGetRow(entry.RowId, out var row)
                ? (row.Name.ExtractText(), (uint)row.Icon) : null,
            ShortcutKind.Action => data.GetExcelSheet<LuminaAction>().TryGetRow(entry.RowId, out var row)
                ? (ActionName(row), (uint)row.Icon) : null,
            ShortcutKind.Item => data.GetExcelSheet<Item>().TryGetRow(entry.RowId, out var row)
                ? (row.Name.ExtractText(), (uint)row.Icon) : null,
            ShortcutKind.Command or ShortcutKind.Text => (entry.Command?.Trim() ?? string.Empty, 0u),
            ShortcutKind.Macro => entry.RowId < MacroSlots * 2 ? DescribeMacro(entry.RowId) : null,
            ShortcutKind.Toggle => entry.RowId == ChatLogToggleRow && chatLog != null
                ? (chatLog.Hidden ? "Show chat log" : "Hide chat log", ChatLogIcon) : null,
            ShortcutKind.Window => entry.RowId < Windows.Length
                ? (WindowName(entry.RowId), Windows[entry.RowId].Icon) : null,
            ShortcutKind.BuddyAction => data.GetExcelSheet<BuddyAction>().TryGetRow(entry.RowId, out var row)
                ? (row.Name.ExtractText(), (uint)row.Icon) : null,
            ShortcutKind.Emote => data.GetExcelSheet<Emote>().TryGetRow(entry.RowId, out var row)
                ? (row.Name.ExtractText(), (uint)row.Icon) : null,
            ShortcutKind.Mount => data.GetExcelSheet<Mount>().TryGetRow(entry.RowId, out var row)
                ? (TitleCase(row.Singular.ExtractText()), (uint)row.Icon) : null,
            ShortcutKind.Minion => data.GetExcelSheet<Companion>().TryGetRow(entry.RowId, out var row)
                ? (TitleCase(row.Singular.ExtractText()), (uint)row.Icon) : null,
            _ => null,
        };

        if (found is not { } info)
            return null;

        var name = string.IsNullOrWhiteSpace(entry.Label) ? info.Name : entry.Label;
        var icon = entry.IconId != 0 ? entry.IconId : info.Icon;
        return (name, icon, menuIcons.Contains(icon));
    }

    public unsafe bool Available(IShortcut entry)
    {
        switch (entry.Kind)
        {
            case ShortcutKind.MainCommand:
                var ui = UIModule.Instance();
                return ui != null && ui->IsMainCommandUnlocked(entry.RowId);
            case ShortcutKind.Command:
                return CommandName(entry.Command) is { } name && commands.Commands.ContainsKey(name);
            case ShortcutKind.Text:
                return entry.Command?.TrimStart().StartsWith('/') == true;
            case ShortcutKind.Macro:
                var macro = MacroOf(entry.RowId);
                return macro != null && macro->IsNotEmpty();
            case ShortcutKind.Window when entry.RowId == WondrousTailsRow:
                var player = PlayerState.Instance();
                return player != null && player->HasWeeklyBingoJournal;
            case ShortcutKind.BuddyAction:
                return buddies.CompanionBuddy != null;
            case ShortcutKind.Emote:
                var state = UIState.Instance();
                return state != null && state->IsEmoteUnlocked((ushort)entry.RowId);
            case ShortcutKind.Mount:
                return MountUnlocked(entry.RowId);
            case ShortcutKind.Minion:
                return MinionUnlocked(entry.RowId);
            default:
                return true;
        }
    }

    public unsafe int? Count(IShortcut entry)
    {
        if (entry.Kind != ShortcutKind.Item)
            return null;
        var inventory = InventoryManager.Instance();
        if (inventory == null)
            return null;
        return inventory->GetInventoryItemCount(entry.RowId) + inventory->GetInventoryItemCount(entry.RowId, true);
    }

    public unsafe void Run(IShortcut entry)
    {
        var actions = ActionManager.Instance();
        switch (entry.Kind)
        {
            case ShortcutKind.MainCommand:
                var ui = UIModule.Instance();
                if (ui != null)
                    ui->ExecuteMainCommand(entry.RowId);
                break;
            case ShortcutKind.GeneralAction when actions != null:
                actions->UseAction(ActionType.GeneralAction, entry.RowId);
                break;
            case ShortcutKind.Action when actions != null:
                actions->UseAction(ActionType.Action, entry.RowId);
                break;
            case ShortcutKind.BuddyAction when actions != null:
                actions->UseAction(ActionType.BuddyAction, entry.RowId);
                break;
            case ShortcutKind.Item:
                var agent = AgentInventoryContext.Instance();
                if (agent != null)
                    agent->UseItem(entry.RowId);
                break;
            case ShortcutKind.Command:
                if (!string.IsNullOrWhiteSpace(entry.Command))
                    commands.ProcessCommand(entry.Command.Trim());
                break;
            case ShortcutKind.Text:
                if (entry.Command is { } line)
                    RunLine(line);
                break;
            case ShortcutKind.Emote:
                var emotes = AgentEmote.Instance();
                if (emotes != null && emotes->CanUseEmote((ushort)entry.RowId))
                    emotes->ExecuteEmote((ushort)entry.RowId, null, true, true);
                break;
            // Using the minion that's already out dismisses it. Where minions aren't allowed, nothing happens rather than an error.
            case ShortcutKind.Minion when actions != null && CurrentMinion() != entry.RowId &&
                                          actions->GetActionStatus(ActionType.Companion, entry.RowId) == 0:
                actions->UseAction(ActionType.Companion, entry.RowId);
                break;
            case ShortcutKind.Macro:
                var macro = MacroOf(entry.RowId);
                var shell = RaptureShellModule.Instance();
                if (macro != null && macro->IsNotEmpty() && shell != null)
                    shell->ExecuteMacro(macro);
                break;
            case ShortcutKind.Toggle when entry.RowId == ChatLogToggleRow && chatLog != null:
                chatLog.Toggle();
                break;
            case ShortcutKind.Window when entry.RowId < Windows.Length:
                var agents = AgentModule.Instance();
                var window = agents == null ? null : agents->GetAgentByInternalId(Windows[entry.RowId].Agent);
                if (window == null)
                    break;
                if (window->IsAgentActive())
                    window->Hide();
                else if (entry.RowId == WondrousTailsRow)
                {
                    // Showing its window directly leaves it empty; using the journal makes the game fetch this week's card.
                    if (actions != null)
                        actions->UseAction(ActionType.EventItem, WondrousTailsJournal);
                }
                else
                    window->Show();
                break;
        }
    }

    public List<ShortcutChoice> Menus()
    {
        var categories = data.GetExcelSheet<MainCommandCategory>();
        var menus = data.GetExcelSheet<MainCommand>()
                        .Where(row => row.Icon > 0 && row.MainCommandCategory.RowId != 0 && row.Name.ExtractText().Trim().Length > 0)
                        .Select(row => new ShortcutChoice(
                            ShortcutKind.MainCommand, row.RowId, row.Name.ExtractText(), (uint)row.Icon,
                            categories.TryGetRow(row.MainCommandCategory.RowId, out var category) ? category.Name.ExtractText() : string.Empty))
                        .OrderBy(choice => choice.Category)
                        .ThenBy(choice => choice.Name);
        var other = Enumerable.Range(0, Windows.Length)
                              .Select(i => new ShortcutChoice(ShortcutKind.Window, (uint)i, WindowName((uint)i), Windows[i].Icon, "Other"));
        return menus.Concat(other).ToList();
    }

    private string WindowName(uint id) =>
        data.GetExcelSheet<Addon>().TryGetRow(Windows[id].NameRow, out var row) ? row.Text.ExtractText() : string.Empty;

    public List<ShortcutChoice> Actions()
    {
        var general = data.GetExcelSheet<GeneralAction>()
                          .Where(row => row.Name.ExtractText().Length > 0)
                          .Select(row => new ShortcutChoice(ShortcutKind.GeneralAction, row.RowId, row.Name.ExtractText(), (uint)row.Icon, "General"))
                          .DistinctBy(choice => choice.Name);
        var actions = data.GetExcelSheet<LuminaAction>();
        var other = PickerActions.Where(id => actions.HasRow(id))
                                 .Select(id => actions.GetRow(id))
                                 .Select(row => new ShortcutChoice(ShortcutKind.Action, row.RowId, ActionName(row), (uint)row.Icon, "Other"));
        var chocobo = data.GetExcelSheet<BuddyAction>()
                          .Where(row => row.Icon > 0 && row.Name.ExtractText().Length > 0)
                          .Select(row => new ShortcutChoice(ShortcutKind.BuddyAction, row.RowId, row.Name.ExtractText(), (uint)row.Icon, "Companion"));
        var toggles = chatLog == null ? []
            : new[] { new ShortcutChoice(ShortcutKind.Toggle, ChatLogToggleRow, "Hide or show chat log", ChatLogIcon, "Toggles") };
        return general.Concat(chocobo).Concat(other).Concat(toggles).ToList();
    }

    public unsafe List<ShortcutChoice> Items()
    {
        var choices = new List<ShortcutChoice>();
        var inventory = InventoryManager.Instance();
        if (inventory == null)
            return choices;

        var sheet = data.GetExcelSheet<Item>();
        var seen = new HashSet<uint>();
        foreach (var type in new[] { InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4 })
        {
            var container = inventory->GetInventoryContainer(type);
            if (container == null)
                continue;
            for (var i = 0; i < container->Size; i++)
            {
                var id = container->GetInventorySlot(i)->ItemId;
                if (id == 0 || !seen.Add(id) || !sheet.TryGetRow(id, out var item) || item.ItemAction.RowId == 0)
                    continue;
                choices.Add(new ShortcutChoice(ShortcutKind.Item, id, item.Name.ExtractText(), (uint)item.Icon, "Items"));
            }
        }

        return choices.OrderBy(choice => choice.Name).ToList();
    }

    public unsafe List<ShortcutChoice> FavoriteEmotes()
    {
        var choices = new List<ShortcutChoice>();
        var history = EmoteHistoryModule.Instance();
        if (history == null)
            return choices;

        var sheet = data.GetExcelSheet<Emote>();
        foreach (var id in history->Favorites)
        {
            if (id != 0 && sheet.TryGetRow(id, out var emote))
                choices.Add(new ShortcutChoice(ShortcutKind.Emote, id, emote.Name.ExtractText(), (uint)emote.Icon, "Favorites"));
        }

        return choices;
    }

    public unsafe List<ShortcutChoice> UnlockedEmotes()
    {
        var state = UIState.Instance();
        if (state == null)
            return [];

        var choices = new List<ShortcutChoice>();
        foreach (var emote in data.GetExcelSheet<Emote>())
        {
            var name = emote.Name.ExtractText();
            if (emote.Icon > 0 && name.Length > 0 && state->IsEmoteUnlocked((ushort)emote.RowId))
                choices.Add(new ShortcutChoice(ShortcutKind.Emote, emote.RowId, name, (uint)emote.Icon, "All emotes"));
        }

        return choices.OrderBy(choice => choice.Name).ToList();
    }

    public List<ShortcutChoice> OwnedMounts() =>
        data.GetExcelSheet<Mount>()
            .Where(row => row.Icon > 0 && MountUnlocked(row.RowId))
            .Select(row => new ShortcutChoice(ShortcutKind.Mount, row.RowId, TitleCase(row.Singular.ExtractText()), (uint)row.Icon, "Mounts"))
            .Where(choice => choice.Name.Length > 0)
            .OrderBy(choice => choice.Name)
            .ToList();

    public List<ShortcutChoice> OwnedMinions() =>
        data.GetExcelSheet<Companion>()
            .Where(row => row.Icon > 0 && MinionUnlocked(row.RowId))
            .Select(row => new ShortcutChoice(ShortcutKind.Minion, row.RowId, TitleCase(row.Singular.ExtractText()), (uint)row.Icon, "Minions"))
            .Where(choice => choice.Name.Length > 0)
            .OrderBy(choice => choice.Name)
            .ToList();

    public unsafe uint? CurrentMinion()
    {
        var player = Control.GetLocalPlayer();
        var minion = player == null ? null : player->CompanionData.CompanionObject;
        return minion == null ? null : minion->BaseId;
    }

    private static unsafe bool MountUnlocked(uint id)
    {
        var player = PlayerState.Instance();
        return player != null && player->IsMountUnlocked(id);
    }

    private static unsafe bool MinionUnlocked(uint id)
    {
        var state = UIState.Instance();
        return state != null && state->IsCompanionUnlocked(id);
    }

    // English mount and minion names are lower case.
    private static string TitleCase(string name) => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name);

    public unsafe List<ShortcutChoice> Macros()
    {
        var choices = new List<ShortcutChoice>();
        for (uint id = 0; id < MacroSlots * 2; id++)
        {
            var macro = MacroOf(id);
            if (macro == null || !macro->IsNotEmpty())
                continue;
            choices.Add(new ShortcutChoice(ShortcutKind.Macro, id, MacroName(macro, id), MacroIcon(macro, id),
                                           id < MacroSlots ? "Individual" : "Shared"));
        }
        return choices;
    }

    public List<string> PluginCommands() => commands.Commands.Keys.Order().ToList();

    public bool IsPluginCommand(string? line) => CommandName(line) is { } name && commands.Commands.ContainsKey(name);

    // Only lines starting with / run, so nothing is ever said in chat by accident.
    private unsafe void RunLine(string line)
    {
        line = line.Trim();
        if (!line.StartsWith('/') || line.Contains('\n') || line.Contains('\r') ||
            Encoding.UTF8.GetByteCount(line) > MaxChatBytes || commands.ProcessCommand(line))
            return;

        var ui = UIModule.Instance();
        if (ui == null)
            return;
        var text = Utf8String.FromString(line);
        // The server can flag text the chat box itself would never send, so a line it would alter isn't sent.
        text->SanitizeString(ChatEntities);
        if (text->ToString() == line)
            ui->ProcessChatBoxEntry(text);
        text->Dtor(true);
    }

    private const int MaxChatBytes = 500;

    private const AllowedEntities ChatEntities =
        AllowedEntities.UppercaseLetters | AllowedEntities.LowercaseLetters | AllowedEntities.Numbers |
        AllowedEntities.SpecialCharacters | AllowedEntities.OtherCharacters | AllowedEntities.CJK;

    private static string ActionName(LuminaAction row)
    {
        var name = row.Name.ExtractText();
        return name.StartsWith("the ", StringComparison.Ordinal) ? char.ToUpper(name[4]) + name[5..] : name;
    }

    private const uint MacroSlots = 100;

    // RowId 0–99 is individual macro slot N, 100–199 shared slot N − 100.
    private static unsafe RaptureMacroModule.Macro* MacroOf(uint id)
    {
        var module = RaptureMacroModule.Instance();
        return module == null || id >= MacroSlots * 2 ? null : module->GetMacro(id / MacroSlots, id % MacroSlots);
    }

    private unsafe (string, uint) DescribeMacro(uint id)
    {
        var macro = MacroOf(id);
        return macro != null && macro->IsNotEmpty() ? (MacroName(macro, id), MacroIcon(macro, id)) : (MacroName(null, id), 0u);
    }

    private const long MacroIconRefreshMs = 1000;

    // A /micon line sets the icon hotbars show; resolving it looks its name up, so it isn't redone every frame.
    private unsafe uint MacroIcon(RaptureMacroModule.Macro* macro, uint id)
    {
        var now = Environment.TickCount64;
        if (macroIcons.TryGetValue(id, out var cached) && now < cached.Until)
            return cached.Icon;

        var icon = macro->IconId;
        var module = RaptureMacroModule.Instance();
        var ui = UIModule.Instance();
        var hotbars = RaptureHotbarModule.Instance();
        RaptureHotbarModule.HotbarSlotType type;
        uint row, item;
        if (module != null && ui != null && hotbars != null &&
            module->TryResolveMacroIcon(ui, &type, &row, (int)(id / MacroSlots), id % MacroSlots, &item) &&
            hotbars->ScratchSlot.GetIconIdForSlot(type, row) is > 0 and var resolved)
            icon = (uint)resolved;

        macroIcons[id] = (icon, now + MacroIconRefreshMs);
        return icon;
    }

    private static unsafe string MacroName(RaptureMacroModule.Macro* macro, uint id)
    {
        var name = macro != null ? macro->Name.ToString().Trim() : string.Empty;
        return name.Length > 0 ? name : $"{(id < MacroSlots ? "Individual" : "Shared")} macro {id % MacroSlots}";
    }

    private static string? CommandName(string? command) =>
        command?.Trim().Split(' ', 2)[0] is { Length: > 0 } name ? name : null;
}
