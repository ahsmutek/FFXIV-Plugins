using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using IconAtlasClient;

namespace Shortcuts;

internal sealed class PluginIconFiles : IDisposable
{
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly Dictionary<string, string?> owners = new();
    private readonly Dictionary<string, string?> files = new();
    // Set by an event that can come from Dalamud's loading thread; the caches are cleared on ours.
    private volatile bool stale;

    public PluginIconFiles(IDalamudPluginInterface pluginInterface, ICommandManager commands)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        pluginInterface.ActivePluginsChanged += OnPluginsChanged;
    }

    public void Dispose() => pluginInterface.ActivePluginsChanged -= OnPluginsChanged;

    public string? OfCommand(string? command) => OwnerOf(command) is { } plugin ? Of(plugin) : null;

    public string? Of(string internalName)
    {
        ClearIfStale();
        if (!files.TryGetValue(internalName, out var file))
            files[internalName] = file = pluginInterface.InstalledPlugins
                                                        .Where(p => p.InternalName == internalName)
                                                        .Select(PluginIconFile.Of)
                                                        .FirstOrDefault(path => path != null);
        return file;
    }

    public string? OwnerOf(string? command)
    {
        ClearIfStale();
        if (CommandName(command) is not { } name || !commands.Commands.TryGetValue(name, out var info))
            return null;
        if (!owners.TryGetValue(name, out var owner))
            owners[name] = owner = pluginInterface.GetPlugin(info.Handler.Method.Module.Assembly)?.InternalName;
        return owner;
    }

    public static string? CommandName(string? command) =>
        command?.Trim().Split(' ', 2)[0].ToLowerInvariant() is { Length: > 1 } name && name[0] == '/' ? name : null;

    private void OnPluginsChanged(IActivePluginsChangedEventArgs args) => stale = true;

    private void ClearIfStale()
    {
        if (!stale)
            return;
        stale = false;
        owners.Clear();
        files.Clear();
    }
}
