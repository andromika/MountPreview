using System;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MountPreview.Services;

public sealed class TooltipIconController : IDisposable
{
    private readonly Configuration configuration;
    private readonly IPluginLog log;

    private bool isIconReplaced;
    private uint savedOriginalIconId;
    private uint replacedMountIconId;

    public TooltipIconController(Configuration configuration, IPluginLog log)
    {
        this.configuration = configuration;
        this.log = log;
    }

    public unsafe void UpdateForItem(AtkUnitBase* addon, MountItemInfo? mountInfo)
    {
        if (addon == null)
        {
            ClearState();
            return;
        }

        if (!configuration.ReplaceItemIcon || mountInfo == null || !mountInfo.HasMountIconTexture || mountInfo.MountIconId == 0)
        {
            // game already loaded the new item's icon, just drop our saved state
            ClearState();
            return;
        }

        var iconComponent = FindItemIconComponent(addon, mountInfo.ItemIconId, mountInfo.MountIconId);
        if (iconComponent == null)
        {
            log.Warning("Could not find item icon component in ItemDetail.");
            return;
        }

        var originalIconId = iconComponent->IconId;
        if (originalIconId == 0 || originalIconId == mountInfo.MountIconId)
            originalIconId = mountInfo.ItemIconId;

        savedOriginalIconId = originalIconId;
        replacedMountIconId = mountInfo.MountIconId;

        if (iconComponent->IconId != mountInfo.MountIconId)
            iconComponent->LoadIcon(mountInfo.MountIconId);

        isIconReplaced = true;
    }

    public unsafe void RestoreIcon(AtkUnitBase* addon)
    {
        if (!isIconReplaced)
            return;

        var originalId = savedOriginalIconId;
        var mountId = replacedMountIconId;
        ClearState();

        if (addon == null || originalId == 0)
            return;

        var iconComponent = FindItemIconComponent(addon, mountId, originalId);
        if (iconComponent != null && iconComponent->IconId == mountId)
            iconComponent->LoadIcon(originalId);
    }

    public unsafe void Dispose()
    {
        var addon = RaptureAtkUnitManager.Instance()->GetAddonByName(TooltipDetector.AddonName);
        RestoreIcon(addon);
    }

    private void ClearState()
    {
        isIconReplaced = false;
        savedOriginalIconId = 0;
        replacedMountIconId = 0;
    }

    private static unsafe AtkComponentIcon* FindItemIconComponent(AtkUnitBase* addon, uint primaryIconId, uint secondaryIconId)
    {
        if (addon == null || addon->UldManager.NodeList == null)
            return null;

        AtkComponentIcon* fallback = null;
        var count = addon->UldManager.NodeListCount;

        for (var i = 0; i < count; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null)
                continue;

            var compNode = node->GetAsAtkComponentNode();
            if (compNode == null || compNode->Component == null)
                continue;

            if (compNode->Component->GetComponentType() != ComponentType.Icon)
                continue;

            var iconComp = (AtkComponentIcon*)compNode->Component;
            if ((primaryIconId != 0 && iconComp->IconId == primaryIconId) ||
                (secondaryIconId != 0 && iconComp->IconId == secondaryIconId))
            {
                return iconComp;
            }

            if (fallback == null)
                fallback = iconComp;
        }

        return fallback;
    }
}
