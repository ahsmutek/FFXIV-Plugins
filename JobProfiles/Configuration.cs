using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.GamePad;
using Dalamud.Game.ClientState.Keys;
using Shortcuts;

namespace JobProfiles;

public sealed class Step : IShortcut
{
    public ShortcutKind Kind { get; set; }
    public uint RowId { get; set; }
    public string? Command { get; set; }
    public string? Label { get; set; }
    public uint IconId { get; set; }

    public static Step From(PickedShortcut picked) => new()
    {
        Kind = picked.Kind, RowId = picked.RowId, Command = picked.Command, Label = picked.Label, IconId = picked.IconId,
    };

    public Step Copy() => new() { Kind = Kind, RowId = RowId, Command = Command, Label = Label, IconId = IconId };
}

// On a group, null = do nothing; on a job, null = use the group's.
public sealed class Profile
{
    public const int NoHudLayout = -1;

    // 0-based HUD layout (the game's Layout 1 is 0).
    public int? HudLayout { get; set; }

    // Mount and Companion sheet rows; null rather than empty when following the page above.
    public List<uint>? Mounts { get; set; }
    public List<uint>? Minions { get; set; }
}

public sealed class Rule
{
    public string Uid { get; set; } = Guid.NewGuid().ToString("N");
    // The line's creation time, so a page lists its lines in a fixed order whichever button they're on.
    public long Created { get; set; }
    // When set, Group is ignored.
    public string? Job { get; set; }
    // Both null = anyone.
    public JobGroup? Group { get; set; }
    // Any one matching is enough; empty = anywhere. "o" outside duties, "d" any duty, "c" in combat,
    // "p" in a party, "f" flying not unlocked in this zone, "t:5" one duty type.
    public List<string> Places { get; set; } = new();

    // Legacy, read by Migrate only: 1 outside duties, 2 any duty, 3 the duty type in ContentType,
    // 4 combat, duty or party.
    public int Where { get; set; }
    public uint ContentType { get; set; }
    public bool ShouldSerializeWhere() => false;
    public bool ShouldSerializeContentType() => false;

    public VirtualKey HoldKey { get; set; }
    public bool HoldCtrl { get; set; }
    public bool HoldShift { get; set; }
    public bool HoldAlt { get; set; }

    public bool ActsAsKey => HoldKey != 0;

    // A Flick Wheel hotkey's Uid; empty while one is still to be chosen.
    public string? WheelHotkey { get; set; }
    public bool OpensWheel => !string.IsNullOrEmpty(WheelHotkey);
    public List<Step> Steps { get; set; } = new();

    // Steps stay saved while another mode is chosen, so switching back restores them.
    public bool RunsSteps => WheelHotkey == null && !ActsAsKey && Steps.Count > 0;
    public bool DoesSomething => OpensWheel || ActsAsKey || RunsSteps;

    public Rule CopyFor(string? job, JobGroup? group, long created) => new()
    {
        Created = created, Job = job, Group = group, Places = [.. Places], HoldKey = HoldKey, HoldCtrl = HoldCtrl,
        HoldShift = HoldShift, HoldAlt = HoldAlt, WheelHotkey = WheelHotkey, Steps = Steps.Select(s => s.Copy()).ToList(),
    };
}

public sealed class Binding
{
    public string Uid { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public bool HideFromGame { get; set; } = true;
    // Modifiers are stored as CONTROL, SHIFT, MENU.
    public GamepadButtons Buttons { get; set; }
    public List<VirtualKey> Keys { get; set; } = new();
    // A page's rules for this button are an if / else if / else: the first that matches, in this order, wins.
    public List<Rule> Rules { get; set; } = new();

    // Legacy, read by Migrate only.
    public VirtualKey Key { get; set; }
    public bool Ctrl { get; set; }
    public bool Shift { get; set; }
    public bool Alt { get; set; }
    public bool ShouldSerializeKey() => false;
    public bool ShouldSerializeCtrl() => false;
    public bool ShouldSerializeShift() => false;
    public bool ShouldSerializeAlt() => false;

    public bool HasKeys => Keys.Count > 0;
    public bool IsSet => Keys.Count > 0 || Buttons != 0;

    public int Size => Keys.Count + BitOperations.PopCount((uint)Buttons);
}

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 4;

    public bool Enabled { get; set; } = true;

    public bool ApplyOnLogin { get; set; } = true;

    public static readonly Vector4 DefaultGuideHighlightColor = new(1f, 1f, 1f, 1f);
    public bool HighlightGuides { get; set; } = true;
    public Vector4 GuideHighlightColor { get; set; } = DefaultGuideHighlightColor;

    public string[] HudLayoutNames { get; set; } = ["", "", "", ""];

    public Dictionary<JobGroup, Profile> Groups { get; set; } = new();

    public Dictionary<string, Profile> Jobs { get; set; } = new();

    public bool BindingsEnabled { get; set; } = true;
    public List<Binding> Bindings { get; set; } = new();

    public bool Migrate()
    {
        var changed = false;
        foreach (var profile in Groups.Values.Concat(Jobs.Values))
        {
            if (profile.Mounts is { Count: 0 })
            {
                profile.Mounts = null;
                changed = true;
            }
            if (profile.Minions is { Count: 0 })
            {
                profile.Minions = null;
                changed = true;
            }
        }

        foreach (var binding in Bindings)
        {
            if (binding.Key == 0)
                continue;
            var keys = new List<VirtualKey>();
            if (binding.Ctrl)
                keys.Add(VirtualKey.CONTROL);
            if (binding.Shift)
                keys.Add(VirtualKey.SHIFT);
            if (binding.Alt)
                keys.Add(VirtualKey.MENU);
            keys.Add(binding.Key);
            binding.Keys = keys;
            binding.Key = 0;
            binding.Ctrl = binding.Shift = binding.Alt = false;
            changed = true;
        }

        foreach (var rule in Bindings.SelectMany(b => b.Rules).Where(r => r.Where != 0))
        {
            rule.Places = rule.Where switch
            {
                1 => ["o"],
                2 => ["d"],
                3 => [$"t:{rule.ContentType}"],
                4 => ["d", "c", "p"],
                _ => [],
            };
            rule.Where = 0;
            rule.ContentType = 0;
            changed = true;
        }

        // Duty types used to win over other places, and those over anywhere, whatever the order.
        if (Version < 4)
        {
            foreach (var binding in Bindings)
                binding.Rules = binding.Rules.OrderByDescending(PlaceRank).ToList();
            Version = 4;
            changed = true;
        }

        return changed;

        static int PlaceRank(Rule rule) =>
            rule.Places.Count == 0 ? 0 : rule.Places.All(p => p == "f" || p.StartsWith("t:")) ? 2 : 1;
    }
}
