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
    private readonly IPluginLog log;

    private uint lastLoggedItemId;

    public bool IsTooltipVisible { get; private set; }
    public ulong CurrentRawItemId { get; private set; }
    public uint CurrentNormalizedItemId { get; private set; }
    public string CurrentSource { get; private set; } = "None";
    public string CurrentItemName { get; private set; } = string.Empty;
    public MountItemInfo? CurrentMount { get; private set; }

    public TooltipDetector(
        IAddonLifecycle addonLifecycle,
        IGameGui gameGui,
        MountDetector mountDetector,
        TooltipArtworkController artworkController,
        TooltipIconController iconController,
        IPluginLog log)
    {
        this.addonLifecycle = addonLifecycle;
        this.gameGui = gameGui;
        this.mountDetector = mountDetector;
        this.artworkController = artworkController;
        this.iconController = iconController;
        this.log = log;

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
            artworkController.OnToggleOff(addon);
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
        ClearState();
    }

    private void OnPostRequestedUpdate(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.IsNull)
        {
            ClearState();
            artworkController.ClearArtwork(null);
            iconController.UpdateForItem(null, null);
            return;
        }

        var addon = (AtkUnitBase*)args.Addon.Address;
        var (rawId, normalizedId, source) = ResolveTooltipItemId();
        if (normalizedId == 0)
        {
            ClearState();
            artworkController.UpdateForItem(addon, null);
            iconController.UpdateForItem(addon, null);
            return;
        }

        IsTooltipVisible = true;
        CurrentRawItemId = rawId;
        CurrentNormalizedItemId = normalizedId;
        CurrentSource = source;

        if (mountDetector.TryGetMountInfo(normalizedId, out var mountInfo) && mountInfo != null)
        {
            CurrentMount = mountInfo;
            CurrentItemName = mountInfo.ItemName;

            if (lastLoggedItemId != normalizedId)
            {
                lastLoggedItemId = normalizedId;
                log.Debug(
                    $"[Detection] Mount item via {source}: '{mountInfo.ItemName}' (ItemId={normalizedId}) -> " +
                    $"Mount #{mountInfo.MountId} '{mountInfo.MountName}' (Icon={mountInfo.MountIconId}, Art={mountInfo.ArtworkIconId})");
            }

            iconController.UpdateForItem(addon, mountInfo);
            artworkController.UpdateForItem(addon, mountInfo);
        }
        else
        {
            CurrentMount = null;
            CurrentItemName = mountDetector.TryGetItemName(normalizedId, out var name) ? name : string.Empty;

            if (lastLoggedItemId != normalizedId)
            {
                lastLoggedItemId = normalizedId;
                log.Debug($"[Detection] Non-mount item via {source}: '{CurrentItemName}' (ItemId={normalizedId})");
            }

            iconController.UpdateForItem(addon, null);
            artworkController.UpdateForItem(addon, null);
        }
    }

    private void OnTooltipHidden(AddonEvent type, AddonArgs args)
    {
        var addon = args.Addon.IsNull ? null : (AtkUnitBase*)args.Addon.Address;
        iconController.OnTooltipHidden(addon);
        artworkController.OnTooltipHidden(addon);
        ClearState();
    }

    private void OnTooltipFinalizing(AddonEvent type, AddonArgs args)
    {
        var addon = args.Addon.IsNull ? null : (AtkUnitBase*)args.Addon.Address;
        iconController.OnTooltipFinalizing(addon);
        artworkController.OnTooltipFinalizing(addon);
        ClearState();
    }

    private void ClearState()
    {
        IsTooltipVisible = false;
        CurrentRawItemId = 0;
        CurrentNormalizedItemId = 0;
        CurrentSource = "None";
        CurrentItemName = string.Empty;
        CurrentMount = null;
        lastLoggedItemId = 0;
    }

    private (ulong RawId, uint NormalizedId, string Source) ResolveTooltipItemId()
    {
        var hoveredRaw = gameGui.HoveredItem;
        var hoveredNormalized = MountDetector.NormalizeItemId(hoveredRaw);
        if (hoveredNormalized != 0)
            return (hoveredRaw, hoveredNormalized, "IGameGui.HoveredItem");

        // Fallback for pinned tooltips such as clicked chat item links after moving the cursor away.
        var agent = AgentItemDetail.Instance();
        if (agent != null && agent->DetailKind is >= DetailKind.Item and <= DetailKind.LetterView)
        {
            var agentRaw = (ulong)agent->ItemId;
            var agentNormalized = MountDetector.NormalizeItemId(agentRaw);
            if (agentNormalized != 0)
                return (agentRaw, agentNormalized, $"AgentItemDetail ({agent->DetailKind})");
        }

        return (0, 0, "None");
    }
}
