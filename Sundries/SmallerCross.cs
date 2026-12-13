using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVClientStructs.Interop;
using Inventory;
using Lumina.Data.Files;

namespace Sundries;

// The X is baked into the slot frame texture as its own part, so it can't be scaled apart from the frame. For each
// window draw the frame is swapped to the plain part, and the X is cut out of the same texture and drawn smaller.
internal sealed unsafe class SmallerCross : IModule
{
    private const string Saddlebag = "InventoryBuddy";
    private const string Armoury = "ArmouryBoard";
    private static readonly string[] Addons = [.. InventorySlots.Grids, Saddlebag, Armoury];

    private const uint FrameNodeId = 12;
    private const ushort PlainFramePart = 0;
    private const ushort CrossFramePart = 2;
    private const string FrameTexture = "ui/uld/IconA_Frame_hr1.tex";

    // In texture pixels: the bottom-left quarter of the frame with the X, which holds the whole X.
    private const int CrossAreaLeft = 0;
    private const int CrossAreaTop = 144;
    private const int CrossAreaSize = 48;
    private const int CrossOutline = 2;

    private const float FrameSize = 48f;
    private const float CrossInset = 5f;
    private const float HighResScale = 2f;

    private readonly IAddonLifecycle lifecycle;
    private readonly IGameGui gameGui;
    private readonly IDataManager data;
    private readonly ITextureProvider textures;
    private readonly Configuration config;
    private readonly Action save;
    private readonly List<Pointer<AtkImageNode>> swapped = [];
    private readonly List<Pointer<AtkImageNode>> crossFrames = [];
    private IDalamudTextureWrap? cross;
    private bool crossLoaded;

    public SmallerCross(IAddonLifecycle lifecycle, IGameGui gameGui, IDataManager data, ITextureProvider textures,
                        Configuration config, Action save)
    {
        this.lifecycle = lifecycle;
        this.gameGui = gameGui;
        this.data = data;
        this.textures = textures;
        this.config = config;
        this.save = save;
        lifecycle.RegisterListener(AddonEvent.PreDraw, Addons, OnPreDraw);
        lifecycle.RegisterListener(AddonEvent.PostDraw, Addons, OnPostDraw);
    }

    public string Name => "Smaller Can't-Equip X";

    public string[] Description =>
    [
        "Shrinks the blue X on gear your current job can't wear, in your bags, Armoury Chest,",
        "saddlebag and retainer.",
    ];

    public bool Enabled
    {
        get => config.SmallerCrossEnabled;
        set => config.SmallerCrossEnabled = value;
    }

    public void DrawSettings()
    {
        var percent = (int)MathF.Round(config.CrossScale * 100);
        ImGui.SetNextItemWidth(160f);
        if (ImGui.SliderInt("Size", ref percent, 30, 100, "%d%%"))
        {
            config.CrossScale = percent / 100f;
            save();
        }
    }

    public void Draw()
    {
        if (!config.SmallerCrossEnabled)
            return;
        if (Cross() is not { } texture)
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        foreach (var name in Addons)
        {
            var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
            if (addon == null || !addon->IsVisible)
                continue;
            crossFrames.Clear();
            CrossFrames(addon, name, crossFrames);
            foreach (var frame in crossFrames)
            {
                if (InventorySlots.Bounds(addon, (AtkResNode*)frame.Value, 0) is not { } bounds)
                    continue;
                var unit = (bounds.Max.X - bounds.Min.X) / FrameSize;
                var size = texture.Size / HighResScale * unit * config.CrossScale;
                var inset = unit * CrossInset;
                var min = new Vector2(bounds.Min.X + inset, bounds.Max.Y - inset - size.Y);
                foreach (var (clipMin, clipMax) in InventorySlots.Uncovered(bounds))
                {
                    drawList.PushClipRect(clipMin, clipMax, true);
                    drawList.AddImage(texture.Handle, min, min + size);
                    drawList.PopClipRect();
                }
            }
        }
    }

    public void Dispose()
    {
        lifecycle.UnregisterListener(OnPreDraw, OnPostDraw);
        RestoreFrames();
        cross?.Dispose();
    }

    // The X overlaps the frame's border, so it's cut out by colour: its blue plus the dark outline around it.
    private IDalamudTextureWrap? Cross()
    {
        if (crossLoaded)
            return cross;
        crossLoaded = true;

        var file = data.GetFile<TexFile>(FrameTexture);
        if (file == null || file.Header.Width < CrossAreaLeft + CrossAreaSize ||
            file.Header.Height < CrossAreaTop + CrossAreaSize)
            return null;
        var width = file.Header.Width;
        var bgra = file.ImageData;
        int Pixel(int x, int y) => ((CrossAreaTop + y) * width + CrossAreaLeft + x) * 4;
        bool IsBlue(int x, int y) => bgra[Pixel(x, y)] - bgra[Pixel(x, y) + 2] > 80 && bgra[Pixel(x, y) + 3] > 128;

        var keep = new bool[CrossAreaSize, CrossAreaSize];
        int minX = CrossAreaSize, minY = CrossAreaSize, maxX = -1, maxY = -1;
        for (var y = 0; y < CrossAreaSize; y++)
        {
            for (var x = 0; x < CrossAreaSize; x++)
            {
                if (!NearBlue(x, y))
                    continue;
                keep[x, y] = true;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }
        if (maxX < 0)
            return null;

        var cutWidth = maxX - minX + 1;
        var cutHeight = maxY - minY + 1;
        var cut = new byte[cutWidth * cutHeight * 4];
        for (var y = 0; y < cutHeight; y++)
        {
            for (var x = 0; x < cutWidth; x++)
            {
                if (!keep[minX + x, minY + y])
                    continue;
                Array.Copy(bgra, Pixel(minX + x, minY + y), cut, (y * cutWidth + x) * 4, 4);
            }
        }
        cross = textures.CreateFromRaw(RawImageSpecification.Bgra32(cutWidth, cutHeight), cut, "Sundries can't-equip X");
        return cross;

        bool NearBlue(int x, int y)
        {
            for (var dy = -CrossOutline; dy <= CrossOutline; dy++)
            {
                for (var dx = -CrossOutline; dx <= CrossOutline; dx++)
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < CrossAreaSize && ny < CrossAreaSize && IsBlue(nx, ny))
                        return true;
                }
            }
            return false;
        }
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        if (!config.SmallerCrossEnabled)
            return;
        var first = swapped.Count;
        CrossFrames((AtkUnitBase*)args.Addon.Address, args.AddonName, swapped);
        for (var i = first; i < swapped.Count; i++)
            swapped[i].Value->PartId = PlainFramePart;
    }

    private void OnPostDraw(AddonEvent type, AddonArgs args) => RestoreFrames();

    private void RestoreFrames()
    {
        foreach (var frame in swapped)
            frame.Value->PartId = CrossFramePart;
        swapped.Clear();
    }

    private static void CrossFrames(AtkUnitBase* addon, string name, List<Pointer<AtkImageNode>> into)
    {
        if (addon == null)
            return;
        foreach (var pointer in Slots(addon, name))
        {
            var slot = pointer.Value;
            if (slot == null || slot->AtkComponentIcon == null)
                continue;
            var frame = slot->AtkComponentIcon->GetImageNodeById(FrameNodeId);
            if (frame != null && frame->PartId == CrossFramePart)
                into.Add(frame);
        }
    }

    private static Span<Pointer<AtkComponentDragDrop>> Slots(AtkUnitBase* addon, string name) => name switch
    {
        Saddlebag => ((AddonInventoryBuddy*)addon)->Slots,
        Armoury => ((AddonArmouryBoard*)addon)->Slots,
        _ => ((AddonInventoryGrid*)addon)->Slots,
    };
}
