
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
