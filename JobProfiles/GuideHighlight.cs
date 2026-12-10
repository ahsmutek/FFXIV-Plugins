using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Inventory;
using Lumina.Excel.Sheets;

namespace JobProfiles;

internal sealed unsafe class GuideHighlight(IGameGui gameGui, IDataManager data, Configuration config, Func<Resolved> current)
{
    private readonly HashSet<uint> icons = [];

    public void Draw()
    {
        if (!config.HighlightGuides)
            return;
        DrawIn("MountNoteBook", true);
        DrawIn("MinionNoteBook", false);
    }

    private void DrawIn(string addonName, bool mounts)
    {
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(addonName).Address;
        if (addon == null || !addon->IsVisible || addon->Alpha == 0)
            return;

        icons.Clear();
        var resolved = current();
        foreach (var id in mounts ? resolved.Mounts : resolved.Minions)
        {
            var icon = mounts
                ? data.GetExcelSheet<Mount>().GetRowOrDefault(id)?.Icon
                : data.GetExcelSheet<Companion>().GetRowOrDefault(id)?.Icon;
            if (icon is > 0)
                icons.Add(icon.Value);
        }
        if (icons.Count > 0)
            DrawSlots(addon, &addon->UldManager, ImGui.GetColorU32(config.GuideHighlightColor));
    }

    private void DrawSlots(AtkUnitBase* addon, AtkUldManager* uld, uint color)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || (ushort)node->Type < 1000 || !InventorySlots.Shown(node))
                continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
                continue;
            if (component->GetComponentType() != ComponentType.DragDrop)
            {
                DrawSlots(addon, &component->UldManager, color);
                continue;
            }

            var slot = (AtkComponentDragDrop*)component;
            // Inset so Sundries' border for the one you're riding or have out stays visible around it.
            if (icons.Contains(InventorySlots.IconOf(slot)) && InventorySlots.Bounds(addon, slot, 0) is { } bounds)
                InventorySlots.DrawBorder(ImGui.GetBackgroundDrawList(), bounds, color, 1);
        }
    }
}
