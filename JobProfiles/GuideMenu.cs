using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Shortcuts;

namespace JobProfiles;

internal sealed class GuideMenu : IDisposable
{
    private readonly IContextMenu contextMenu;
    private readonly Action<ShortcutKind, uint> open;
    private readonly IPlayerState player;
    private readonly JobGroups groups;
    private readonly Action save;
    private readonly ProfilePages pages;

    public GuideMenu(IContextMenu contextMenu, Action<ShortcutKind, uint> open, IPlayerState player, JobGroups groups,
                     Configuration config, Action save)
    {
        this.contextMenu = contextMenu;
        this.open = open;
        this.player = player;
        this.groups = groups;
        this.save = save;
        pages = new ProfilePages(config);
        contextMenu.OnMenuOpened += OnMenuOpened;
    }

    public void Dispose() => contextMenu.OnMenuOpened -= OnMenuOpened;

    private unsafe void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.MenuType != ContextMenuType.Default)
            return;

        // Right-clicking an entry in the guides selects it.
        AgentMinionMountBase.SelectionData* selection;
        ShortcutKind kind;
        if (args.AddonName == "MountNoteBook")
        {
            var agent = AgentMountNoteBook.Instance();
            selection = agent == null ? null : agent->CurrentSelection;
            kind = ShortcutKind.Mount;
        }
        else if (args.AddonName == "MinionNoteBook")
        {
            var agent = AgentMinionNoteBook.Instance();
            selection = agent == null ? null : agent->CurrentSelection;
            kind = ShortcutKind.Minion;
        }
        else
        {
            return;
        }
        if (selection == null || selection->Id == 0)
            return;

        var id = selection->Id;
        args.AddMenuItem(new MenuItem
        {
            Name = "Job Profiles",
            Prefix = SeIconChar.BoxedLetterJ,
            PrefixColor = 37,
            OnClicked = _ => open(kind, id),
        });
        AddJobItem(args, kind, id);
    }

    private void AddJobItem(IMenuOpenedArgs args, ShortcutKind kind, uint id)
    {
        if (!player.IsLoaded || groups.Of(player.ClassJob.RowId) is not var (job, _))
            return;

        var who = $"j:{job}";
        var used = Effective(kind, who) ?? [];
        var label = groups.Job(job) is { } row ? row.Abbreviation.ExtractText() : job;
        List<uint> ids = [.. used.Where(i => i != id)];
        if (!used.Contains(id))
        {
            ids.Add(id);
        }
        // An empty list follows the page above, so removing can't stop a job using what its role still has.
        else if (ids.Count == 0 && Effective(kind, ProfilePages.ParentOf(who)!)?.Contains(id) == true)
        {
            return;
        }

        args.AddMenuItem(new MenuItem
        {
            Name = used.Contains(id) ? $"Remove from {label}" : $"Add to {label}",
            Prefix = SeIconChar.BoxedLetterJ,
            PrefixColor = 37,
            OnClicked = _ =>
            {
                Set(kind, pages.Create(who), ids.Count == 0 ? null : ids);
                save();
            },
        });
    }

    private List<uint>? Effective(ShortcutKind kind, string who) =>
        (pages.ProfileOf(who) is { } profile ? Get(kind, profile) : null) ??
        (ProfilePages.ParentOf(who) is { } parent ? Effective(kind, parent) : null);

    private static List<uint>? Get(ShortcutKind kind, Profile profile) =>
        kind == ShortcutKind.Mount ? profile.Mounts : profile.Minions;

    private static void Set(ShortcutKind kind, Profile profile, List<uint>? ids)
    {
        if (kind == ShortcutKind.Mount)
            profile.Mounts = ids;
        else
            profile.Minions = ids;
    }
}
