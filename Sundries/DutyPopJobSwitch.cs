using System;
using System.Globalization;
using Dalamud.Game.Addon.Events;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace Sundries;

// The game refuses Commence on the wrong job, so that click is held back, the queued job's gear set equipped, and
// Commence pressed again once the job has changed.
internal sealed unsafe class DutyPopJobSwitch : IModule
{
    private const string AddonName = "ContentsFinderConfirm";
    private const long SwitchTimeoutMs = 5000;

    private readonly IAddonLifecycle lifecycle;
    private readonly IFramework framework;
    private readonly IGameGui gameGui;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IToastGui toasts;
    private readonly Configuration config;

    private uint switchingTo;
    private long switchDeadline;

    public DutyPopJobSwitch(IAddonLifecycle lifecycle, IFramework framework, IGameGui gameGui, IObjectTable objects,
                            IDataManager data, IToastGui toasts, Configuration config)
    {
        this.lifecycle = lifecycle;
        this.framework = framework;
        this.gameGui = gameGui;
        this.objects = objects;
        this.data = data;
        this.toasts = toasts;
        this.config = config;
        lifecycle.RegisterListener(AddonEvent.PreReceiveEvent, AddonName, OnPreReceiveEvent);
        framework.Update += OnUpdate;
    }

    public string Name => "Duty Pop Job Switch";

    public string[] Description =>
    [
        "When a duty pops for a job you're not on, Commence switches to that job's gear set",
        "(highest item level if there are several) and then commences.",
    ];

    public bool Enabled
    {
        get => config.DutyPopJobSwitchEnabled;
        set
        {
            config.DutyPopJobSwitchEnabled = value;
            switchingTo = 0;
        }
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        lifecycle.UnregisterListener(OnPreReceiveEvent);
    }

    private void OnPreReceiveEvent(AddonEvent type, AddonArgs args)
    {
        if (!config.DutyPopJobSwitchEnabled || args is not AddonReceiveEventArgs click ||
            click.AtkEventType != AddonEventType.ButtonClick)
            return;
        var commence = CommenceClick((AddonContentsFinderConfirm*)args.Addon.Address);
        if (commence == null || click.EventParam != commence->Param)
            return;

        var finder = ContentsFinder.Instance();
        var current = CurrentJob();
        if (finder == null || current == 0)
            return;
        var queued = finder->QueueInfo.QueuedClassJobId;
        if (queued == 0 || queued == current)
            return;

        if (switchingTo != 0)
        {
            click.PreventOriginal();
            return;
        }

        var gearset = BestGearset(queued);
        if (gearset < 0)
        {
            toasts.ShowError($"No gear set for {JobName(queued)}.");
            return;
        }
        if (RaptureGearsetModule.Instance()->EquipGearset(gearset) < 0)
            return;

        click.PreventOriginal();
        switchingTo = queued;
        switchDeadline = Environment.TickCount64 + SwitchTimeoutMs;
    }

    private void OnUpdate(IFramework _)
    {
        if (switchingTo == 0)
            return;

        var addon = (AddonContentsFinderConfirm*)gameGui.GetAddonByName(AddonName).Address;
        if (addon == null || !addon->IsVisible)
        {
            switchingTo = 0;
            return;
        }

        if (CurrentJob() == switchingTo)
        {
            switchingTo = 0;
            PressCommence(addon);
            return;
        }

        if (Environment.TickCount64 < switchDeadline)
            return;
        toasts.ShowError($"Couldn't switch to {JobName(switchingTo)}.");
        switchingTo = 0;
    }

    private uint CurrentJob() => objects.LocalPlayer?.ClassJob.RowId ?? 0;

    private static AtkEvent* CommenceClick(AddonContentsFinderConfirm* addon)
    {
        if (addon == null || addon->CommenceButton == null || addon->CommenceButton->OwnerNode == null)
            return null;
        for (var e = addon->CommenceButton->OwnerNode->AtkEventManager.Event; e != null; e = e->NextEvent)
        {
            if (e->State.EventType == AtkEventType.ButtonClick)
                return e;
        }
        return null;
    }

    private static void PressCommence(AddonContentsFinderConfirm* addon)
    {
        var commence = CommenceClick(addon);
        if (commence == null)
            return;
        var eventData = new AtkEventData();
        addon->ReceiveEvent(AtkEventType.ButtonClick, (int)commence->Param, commence, &eventData);
    }

    private static int BestGearset(uint job)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return -1;
        var best = -1;
        short bestLevel = -1;
        for (var i = 0; i < module->Entries.Length; i++)
        {
            if (!module->IsValidGearset(i))
                continue;
            ref var entry = ref module->Entries[i];
            if (entry.ClassJob != job || entry.ItemLevel <= bestLevel)
                continue;
            best = i;
            bestLevel = entry.ItemLevel;
        }
        return best;
    }

    private string JobName(uint job) =>
        data.GetExcelSheet<ClassJob>().TryGetRow(job, out var row)
            ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(row.Name.ExtractText())
            : "that job";
}
