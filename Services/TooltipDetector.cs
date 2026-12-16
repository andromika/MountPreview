using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MountPreview.Services;

public sealed unsafe class TooltipDetector : IDisposable
{
    public const string AddonName = "ItemDetail";

    private readonly IAddonLifecycle addonLifecycle;
    private readonly IGameGui gameGui;
    private readonly MountDetector mountDetector;
    private readonly TooltipArtworkController artworkController;
    private readonly TooltipIconController iconController;

    public MountItemInfo? CurrentMount { get; private set; }

    public TooltipDetector(
        IAddonLifecycle addonLifecycle,
        IGameGui gameGui,
        MountDetector mountDetector,
        TooltipArtworkController artworkController,
        TooltipIconController iconController)
    {
        this.addonLifecycle = addonLifecycle;
        this.gameGui = gameGui;
        this.mountDetector = mountDetector;
        this.artworkController = artworkController;
        this.iconController = iconController;

        this.addonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, AddonName, OnPostRequestedUpdate);
        this.addonLifecycle.RegisterListener(AddonEvent.PostHide, AddonName, OnTooltipHidden);
        this.addonLifecycle.RegisterListener(AddonEvent.PreFinalize, AddonName, OnTooltipFinalizing);
    }

    public void RefreshActiveTooltip(Configuration configuration)
    {
        var addon = RaptureAtkUnitManager.Instance()->GetAddonByName(AddonName);
        if (addon == null || !addon->IsVisible)
            return;

        if (!configuration.ShowArtwork)
            artworkController.ClearArtwork(addon);
        else
            artworkController.UpdateForItem(addon, CurrentMount);

        if (!configuration.ReplaceItemIcon)
            iconController.RestoreIcon(addon);
        else
            iconController.UpdateForItem(addon, CurrentMount);
    }

    public void Dispose()
    {
        addonLifecycle.UnregisterListener(AddonEvent.PostRequestedUpdate, AddonName, OnPostRequestedUpdate);
        addonLifecycle.UnregisterListener(AddonEvent.PostHide, AddonName, OnTooltipHidden);
        addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, AddonName, OnTooltipFinalizing);
        CurrentMount = null;
    }

    private void OnPostRequestedUpdate(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.IsNull)
        {
            CurrentMount = null;
            artworkController.ClearArtwork(null);
            iconController.UpdateForItem(null, null);
            return;
        }

        var addon = (AtkUnitBase*)args.Addon.Address;
        var normalizedId = ResolveTooltipItemId();
        if (normalizedId != 0 && mountDetector.TryGetMountInfo(normalizedId, out var mountInfo) && mountInfo != null)
        {
            CurrentMount = mountInfo;
            iconController.UpdateForItem(addon, mountInfo);
            artworkController.UpdateForItem(addon, mountInfo);
        }
        else
        {
            CurrentMount = null;
            iconController.UpdateForItem(addon, null);
            artworkController.UpdateForItem(addon, null);
        }
    }

    private void OnTooltipHidden(AddonEvent type, AddonArgs args)
    {
        var addon = args.Addon.IsNull ? null : (AtkUnitBase*)args.Addon.Address;
        iconController.RestoreIcon(addon);
        artworkController.ClearArtwork(addon);
        CurrentMount = null;
    }

    private void OnTooltipFinalizing(AddonEvent type, AddonArgs args)
    {
        var addon = args.Addon.IsNull ? null : (AtkUnitBase*)args.Addon.Address;
        iconController.RestoreIcon(addon);
        artworkController.OnTooltipFinalizing(addon);
        CurrentMount = null;
    }

    private uint ResolveTooltipItemId()
    {
        var hoveredNormalized = MountDetector.NormalizeItemId(gameGui.HoveredItem);
        if (hoveredNormalized != 0)
            return hoveredNormalized;

        // clicked chat links keep ItemDetail open after the mouse moves away, so check AgentItemDetail too
        var agent = AgentItemDetail.Instance();
        if (agent != null && agent->DetailKind is >= DetailKind.Item and <= DetailKind.LetterView)
            return MountDetector.NormalizeItemId(agent->ItemId);

        return 0;
    }
}
