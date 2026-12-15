using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using Shortcuts;

namespace FlickWheel;

internal readonly record struct PluginGlyph(char Glyph, uint Color);

// A plugin can give its command an icon by providing IPC "FlickWheel.Icon /command", which returns a
// FontAwesome glyph and its ABGR colour (glyph 0 = none). Used for command shortcuts without an icon of their own;
// otherwise they show their plugin's own icon, where it's on this PC.
internal sealed class PluginIcons : IDisposable
{
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly PluginIconFiles files;
    private readonly Dictionary<string, ICallGateSubscriber<(uint Glyph, uint Color)>> subscribers = new();

    public PluginIcons(IDalamudPluginInterface pluginInterface, ICommandManager commands)
    {
        this.pluginInterface = pluginInterface;
        files = new PluginIconFiles(pluginInterface, commands);
    }

    public void Dispose() => files.Dispose();

    public PluginGlyph? Of(ShortcutEntry entry)
    {
        if (entry.Kind != ShortcutKind.Command || entry.IconId != 0 || entry.IconPlugin != null ||
            PluginIconFiles.CommandName(entry.Command) is not { } name)
            return null;

        if (!subscribers.TryGetValue(name, out var subscriber))
            subscribers[name] = subscriber =
                pluginInterface.GetIpcSubscriber<(uint Glyph, uint Color)>($"FlickWheel.Icon {name}");
        if (!subscriber.HasFunction)
            return null;

        try
        {
            var (glyph, color) = subscriber.InvokeFunc();
            return glyph is > 0 and <= char.MaxValue ? new PluginGlyph((char)glyph, color) : null;
        }
        catch (IpcError)
        {
            return null;
        }
    }

    // The plugin whose own icon the entry shows: one chosen for it, or for a command, the plugin that runs it.
    public string? PluginOf(ShortcutEntry entry)
    {
        if (entry.IconId != 0)
            return null;
        if (entry.IconPlugin != null)
            return entry.IconPlugin;
        return entry.Kind == ShortcutKind.Command ? files.OwnerOf(entry.Command) : null;
    }

    public string? FileOf(ShortcutEntry entry) => PluginOf(entry) is { } plugin ? FileOfPlugin(plugin) : null;

    public string? FileOfPlugin(string internalName) => files.Of(internalName);
}
