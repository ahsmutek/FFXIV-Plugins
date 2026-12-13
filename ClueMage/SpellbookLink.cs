using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.GamePad;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Icons;
using Inventory;

namespace ClueMage;

// Unlearned spells in the Blue Magic Spellbook open in ClueMage the way GlamKit marks gear in Gear Selection: with the mouse,
// a magnifier on the slot under it; with the controller, a hint under the selected slot and X. Nothing is added to the book.
internal sealed unsafe class SpellbookLink(IGameGui gameGui, IGamepadState gamepad, IPluginLog log, SpellData data, Learned learned,
                                           Configuration config, MainWindow window)
{
    private const string AddonName = "AOZNotebook";
    private const float IconShare = 0.38f;
    private const uint Backing = 0xC0000000;
    private const uint Outline = 0xFFFFFFFF;
    private const float HintPadding = 3f;
    private const float StickMoved = 0.04f;

    private static readonly GamepadButtons[] CursorButtons =
    [
        GamepadButtons.DpadUp, GamepadButtons.DpadDown, GamepadButtons.DpadLeft, GamepadButtons.DpadRight,
        GamepadButtons.South, GamepadButtons.West, GamepadButtons.L1, GamepadButtons.R1,
    ];

    private bool usingPad;
    private bool failed;

    public void Draw()
    {
        if (!config.SpellbookLink || failed)
            return;
        var addon = Book();
        if (addon == null)
            return;
        try
        {
            UpdateInputMode();
            if (usingPad)
                DrawForPad(addon);
            else
                DrawForMouse(addon);
        }
        catch (Exception e)
        {
            // A game update can move the book's layout; the rest of the plugin keeps working.
            failed = true;
            log.Error(e, "Couldn't read the Blue Magic Spellbook.");
        }
    }

    public void Dump()
    {
        var addon = Book();
        if (addon == null)
        {
            log.Info("The Blue Magic Spellbook isn't open.");
            return;
        }
        log.Info($"Spellbook page {addon->TabIndex + 1} of {addon->TabCount}, pad slot {SlotAtPadCursor(addon)}");
        var blocks = addon->SpellbookBlocks;
        for (var i = 0; i < blocks.Length; i++)
        {
            var block = blocks[i];
            var text = block.AtkTextNode == null ? "" : block.AtkTextNode->NodeText.ToString();
            log.Info($"  slot {i}: action {block.ActionId}, name \"{block.Name}\", text \"{text}\" -> {SpellAt(addon, i)?.Label ?? "?"}");
        }
    }

    private AddonAOZNotebook* Book()
    {
        var addon = (AddonAOZNotebook*)gameGui.GetAddonByName(AddonName).Address;
        return addon != null && addon->AtkUnitBase.IsVisible ? addon : null;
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

    private void DrawForPad(AddonAOZNotebook* addon)
    {
        if (ImGui.GetIO().NavActive)
            return;
        var slot = SlotAtPadCursor(addon);
        if (slot < 0 || Unlearned(addon, slot) is not { } spell || Bounds(addon, slot, spell) is not { } bounds)
            return;

        DrawHint(ImGui.GetBackgroundDrawList(), bounds, "X: Where to learn");
        if (gamepad.Pressed(GamepadButtons.West) > 0)
            Open(addon, spell);
    }

    private static void DrawHint(ImDrawListPtr drawList, InventorySlots.Slot slot, string text)
    {
        var padding = new Vector2(HintPadding);
        var position = new Vector2(slot.Min.X, slot.Max.Y) + padding;
        drawList.AddRectFilled(position - padding, position + ImGui.CalcTextSize(text) + padding, Backing, HintPadding);
        drawList.AddText(position, Outline, text);
    }

    private void DrawForMouse(AddonAOZNotebook* addon)
    {
        var slot = HoveredSlot(addon);
        if (slot < 0 || Unlearned(addon, slot) is not { } spell || Bounds(addon, slot, spell) is not { } bounds)
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var size = (bounds.Max.X - bounds.Min.X) * IconShare;
        var min = new Vector2(bounds.Max.X - size, bounds.Min.Y);
        var max = min + new Vector2(size);
        drawList.AddRectFilled(min, max, Backing, size / 4);
        TablerIcons.DrawAt(drawList, TablerIcon.Search, min + new Vector2(size * 0.12f), size * 0.76f,
                           ImGui.GetColorU32(WorldMarkers.Unlearned));
        if (!Contains(min, max, ImGui.GetMousePos()))
            return;

        drawList.AddRect(min, max, Outline, size / 4);
        ImGui.SetNextFrameWantCaptureMouse(true);
        ImGui.SetTooltip("Where to learn it");
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            Open(addon, spell);
    }

    private void Open(AddonAOZNotebook* addon, Spell spell) => window.OpenSpell(spell, Beside(&addon->AtkUnitBase));

    private Spell? Unlearned(AddonAOZNotebook* addon, int slot) =>
        SpellAt(addon, slot) is { } spell && learned.State(spell) == SpellState.Unlearned ? spell : null;

    private Spell? SpellAt(AddonAOZNotebook* addon, int slot)
    {
        var block = addon->SpellbookBlocks[slot];
        if (block.ActionId != 0 && data.ByAction(block.ActionId) is { } spell)
            return spell;
        // Unlearned slots may not carry their action; their label still shows the spell's number.
        return block.AtkTextNode != null && Number(block.AtkTextNode->NodeText.AsSpan()) is > 0 and var number
                   ? data.ByNumber(number)
                   : null;
    }

    private static InventorySlots.Slot? Bounds(AddonAOZNotebook* addon, int slot, Spell spell) =>
        SlotNode(addon, slot) is var node && node != null &&
        InventorySlots.Bounds(&addon->AtkUnitBase, node, spell.Id) is { } bounds && !InventorySlots.Covered(bounds)
            ? bounds
            : null;

    private static AtkResNode* SlotNode(AddonAOZNotebook* addon, int slot)
    {
        var component = addon->SpellbookBlocks[slot].AtkComponentBase;
        return component == null || component->OwnerNode == null ? null : &component->OwnerNode->AtkResNode;
    }

    private static int HoveredSlot(AddonAOZNotebook* addon)
    {
        var mouse = ImGui.GetMousePos() - ImGui.GetMainViewport().Pos;
        for (var i = 0; i < addon->SpellbookBlocks.Length; i++)
        {
            var node = SlotNode(addon, i);
            if (node == null || !InventorySlots.Shown(node))
                continue;
            var min = new Vector2(node->ScreenX, node->ScreenY);
            var max = min + new Vector2(node->Width, node->Height) * addon->AtkUnitBase.Scale * node->ScaleX;
            if (Contains(min, max, mouse))
                return i;
        }
        return -1;
    }

    private static int SlotAtPadCursor(AddonAOZNotebook* addon)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return -1;
        if (SlotHolding(addon, manager->CursorFocusNode) is var cursor and >= 0)
            return cursor;
        if (manager->FocusedAddon != &addon->AtkUnitBase)
            return -1;
        if (SlotHolding(addon, addon->AtkUnitBase.CursorTarget) is var target and >= 0)
            return target;
        return SlotHolding(addon, addon->AtkUnitBase.FocusNode);
    }

    private static int SlotHolding(AddonAOZNotebook* addon, AtkResNode* node)
    {
        if (node == null)
            return -1;
        var blocks = addon->SpellbookBlocks;
        for (var i = 0; i < blocks.Length; i++)
        {
            var owner = SlotNode(addon, i);
            if (owner == null)
                continue;
            if (IsWithin(node, owner) || node == (AtkResNode*)blocks[i].AtkCollisionNode ||
                (node->Type == NodeType.Collision && Links((AtkCollisionNode*)node, blocks[i])))
                return i;
        }
        return -1;
    }

    private static bool Links(AtkCollisionNode* collision, AddonAOZNotebook.SpellbookBlock block) =>
        collision->LinkedComponent != null &&
        (collision->LinkedComponent == block.AtkComponentBase ||
         collision->LinkedComponent == (AtkComponentBase*)block.AtkComponentCheckBox);

    private static bool IsWithin(AtkResNode* node, AtkResNode* ancestor)
    {
        for (; node != null; node = node->ParentNode)
        {
            if (node == ancestor)
                return true;
        }
        return false;
    }

    private static bool Contains(Vector2 min, Vector2 max, Vector2 point) =>
        point.X >= min.X && point.X < max.X && point.Y >= min.Y && point.Y < max.Y;

    private static int Number(ReadOnlySpan<byte> text)
    {
        var number = 0;
        foreach (var c in text)
        {
            if (c is >= (byte)'0' and <= (byte)'9')
                number = number * 10 + (c - '0');
            else if (number > 0)
                break;
        }
        return number;
    }

    private static Vector2 Beside(AtkUnitBase* book)
    {
        var viewport = ImGui.GetMainViewport();
        var gap = 8f * ImGuiHelpers.GlobalScale;
        var width = book->RootNode == null ? 0 : book->RootNode->Width * book->Scale;
        var right = new Vector2(book->X + width + gap, book->Y);
        var windowWidth = 760f * ImGuiHelpers.GlobalScale;
        return viewport.Pos + (right.X + windowWidth <= viewport.Size.X
                                   ? right
                                   : new Vector2(MathF.Max(0, book->X - windowWidth - gap), book->Y));
    }
}
