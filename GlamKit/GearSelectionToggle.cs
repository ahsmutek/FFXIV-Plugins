using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.GamePad;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Inventory;

namespace GlamKit;

// Gear Selection is the dresser opened from the plate editor, and the game gives it no item menu.
internal sealed unsafe class GearSelectionToggle(IGameGui gameGui, IGamepadState gamepad, IDataManager data, Configuration config,
                                                 Wardrobe wardrobe, SlotHighlight highlight)
{
    private const uint Outline = 0xFFFFFFFF;
    private const uint HintBacking = 0xC0000000;
    private const float HintPadding = 3f;
    private const float StickMoved = 0.04f;

    private static readonly GamepadButtons[] CursorButtons =
    [
        GamepadButtons.DpadUp, GamepadButtons.DpadDown, GamepadButtons.DpadLeft, GamepadButtons.DpadRight,
        GamepadButtons.South, GamepadButtons.West, GamepadButtons.L1, GamepadButtons.R1,
    ];

    private bool usingPad;

    public void Draw()
    {
        if (!config.RemovalEnabled || !PlateShown())
            return;
        var addon = ItemLists.ShownDresser(gameGui);
        if (addon == null)
            return;
        UpdateInputMode();
        if (usingPad)
            DrawForPad(addon);
        else
            DrawForMouse(addon);
    }

    private void UpdateInputMode()
    {
        if (ImGui.GetIO().MouseDelta != Vector2.Zero)
        {
            usingPad = false;
            return;
        }
        if (gamepad.LeftStick.LengthSquared() > StickMoved)
        {
            usingPad = true;
            return;
        }
        foreach (var button in CursorButtons)
        {
            if (gamepad.Raw(button) > 0)
            {
                usingPad = true;
                return;
            }
        }
    }

    private void DrawForPad(AddonMiragePrismPrismBox* addon)
    {
        if (ImGui.GetIO().NavActive)
            return;
        var slot = ItemLists.DresserSlotAtPadCursor(addon, gameGui);
        if (slot < 0 || Piece(addon, slot) is not { } piece)
            return;

        var marked = wardrobe.IsMarkedForRemoval(piece.ItemId);
        DrawHint(ImGui.GetBackgroundDrawList(), piece, marked ? "X: Unmark for Removal" : "X: Mark for Removal");
        if (gamepad.Pressed(GamepadButtons.West) > 0)
            wardrobe.SetMarkedForRemoval(piece.ItemId, !marked);
    }

    private static void DrawHint(ImDrawListPtr drawList, InventorySlots.Slot piece, string text)
    {
        var padding = new Vector2(HintPadding);
        var position = new Vector2(piece.Min.X, piece.Max.Y) + padding;
        drawList.AddRectFilled(position - padding, position + ImGui.CalcTextSize(text) + padding, HintBacking, HintPadding);
        drawList.AddText(position, Outline, text);
    }

    private void DrawForMouse(AddonMiragePrismPrismBox* addon)
    {
        if (HoveredPiece(addon) is not { } piece)
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        SlotHighlight.DrawRemovalIcon(drawList, piece, ImGui.GetColorU32(config.RemovalColor));
        var (min, max) = SlotHighlight.RemovalIconRect(piece);
        if (!Contains(min, max, ImGui.GetMousePos()))
            return;

        drawList.AddRect(min, max, Outline, (max.X - min.X) / 4);
        ImGui.SetNextFrameWantCaptureMouse(true);
        var marked = wardrobe.IsMarkedForRemoval(piece.ItemId);
        ImGui.SetTooltip(marked ? "Unmark for Removal" : "Mark for Removal");
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            wardrobe.SetMarkedForRemoval(piece.ItemId, !marked);
    }

    private InventorySlots.Slot? HoveredPiece(AddonMiragePrismPrismBox* addon)
    {
        var offset = ImGui.GetMainViewport().Pos;
        var mouse = ImGui.GetMousePos();
        var slots = addon->ItemSlots;
        for (var i = 0; i < slots.Length; i++)
        {
            var node = ItemLists.SlotNode(slots[i]);
            if (node == null || !InventorySlots.Shown(node))
                continue;
            var min = offset + new Vector2(node->ScreenX, node->ScreenY);
            var max = min + new Vector2(node->Width, node->Height) * addon->Scale * node->ScaleX;
            if (Contains(min, max, mouse))
                return Piece(addon, i);
        }
        return null;
    }

    private InventorySlots.Slot? Piece(AddonMiragePrismPrismBox* addon, int slot)
    {
        var node = ItemLists.SlotNode(addon->ItemSlots[slot]);
        var itemId = ItemLists.DresserItemAt(slot);
        return node != null && Markable(itemId) && highlight.DresserSlotShows(addon, slot, itemId) &&
               InventorySlots.Bounds(&addon->AtkUnitBase, node, itemId) is { } bounds && !InventorySlots.Covered(bounds)
            ? bounds
            : null;
    }

    private static bool Contains(Vector2 min, Vector2 max, Vector2 point) =>
        point.X >= min.X && point.X < max.X && point.Y >= min.Y && point.Y < max.Y;

    private bool Markable(uint itemId) =>
        KeeperMenu.IsGear(data, itemId) && (wardrobe.Holds(itemId) || wardrobe.IsMarkedForRemoval(itemId));

    private bool PlateShown()
    {
        var plate = (AtkUnitBase*)gameGui.GetAddonByName(ItemLists.Plate).Address;
        return plate != null && plate->IsVisible;
    }
}
