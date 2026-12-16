using System;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MountPreview.Services;

public sealed class InventoryLootIconController : IDisposable
{
    private const uint SlotNodeIdOffset = 3;
    private const uint DragDropIconNodeId = 2;

    private readonly Configuration configuration;
    private readonly MountDetector mountDetector;
    private readonly IGameGui gameGui;
    private readonly IFramework framework;

    public InventoryLootIconController(
        Configuration configuration,
        MountDetector mountDetector,
        IGameGui gameGui,
        IFramework framework)
    {
        this.configuration = configuration;
        this.mountDetector = mountDetector;
        this.gameGui = gameGui;
        this.framework = framework;

        this.framework.Update += OnFrameworkUpdate;
    }

    public unsafe void RefreshAll()
    {
        UpdateInventoryWindow(replace: configuration.ReplaceItemIcon);
        UpdateNeedGreed(replace: configuration.ReplaceItemIcon);
        UpdateDragDropPreview(replace: configuration.ReplaceItemIcon);
    }

    public unsafe void Dispose()
    {
        framework.Update -= OnFrameworkUpdate;
        UpdateInventoryWindow(replace: false);
        UpdateNeedGreed(replace: false);
        UpdateDragDropPreview(replace: false);
    }

    private unsafe void OnFrameworkUpdate(IFramework _)
    {
        if (!configuration.ReplaceItemIcon)
            return;

        UpdateInventoryWindow(replace: true);
        UpdateNeedGreed(replace: true);
        UpdateDragDropPreview(replace: true);
    }

    private unsafe void UpdateInventoryWindow(bool replace)
    {
        var unitManager = RaptureAtkUnitManager.Instance();
        if (unitManager == null)
            return;

        // Open All inventory (InventoryExpansion): 4 bags via GridChildInfo[0..3].
        var expansion = (AddonInventoryExpansion*)unitManager->GetAddonByName("InventoryExpansion");
        if (expansion != null && expansion->IsVisible)
        {
            var matchedAny = false;
            var children = expansion->GridChildInfo;
            for (var bagIndex = 0; bagIndex < children.Length && bagIndex < 4; bagIndex++)
            {
                var info = children[bagIndex].Value;
                if (info == null || info->AtkUnitBase == null || !info->AtkUnitBase->IsVisible)
                    continue;

                matchedAny = true;
                UpdateBagAddon(info->AtkUnitBase, bagIndex, replace);
            }

            if (!matchedAny)
            {
                foreach (var childPtr in expansion->AddonControl.ChildAddons)
                {
                    var info = childPtr.Value;
                    if (info == null || info->AtkUnitBase == null || !info->AtkUnitBase->IsVisible)
                        continue;

                    var bagIndex = info->AtkUnitBase->NameString switch
                    {
                        "InventoryGrid0E" => 0,
                        "InventoryGrid1E" => 1,
                        "InventoryGrid2E" => 2,
                        "InventoryGrid3E" => 3,
                        _ => -1,
                    };

                    if (bagIndex >= 0)
                    {
                        UpdateBagAddon(info->AtkUnitBase, bagIndex, replace);
                    }
                }
            }

            return;
        }

        // Expanded inventory (InventoryLarge): 2 bags via AddonControl.ChildAddons.
        var large = (AddonInventoryLarge*)unitManager->GetAddonByName("InventoryLarge");
        if (large != null && large->IsVisible && large->TabIndex is 0 or 1)
        {
            var baseBag = large->TabIndex == 0 ? 0 : 2;
            foreach (var childPtr in large->AddonControl.ChildAddons)
            {
                var info = childPtr.Value;
                if (info == null || info->AtkUnitBase == null || !info->AtkUnitBase->IsVisible)
                    continue;

                var offset = info->AtkUnitBase->NameString switch
                {
                    "InventoryGrid0" => 0,
                    "InventoryGrid1" => 1,
                    _ => -1,
                };

                if (offset >= 0)
                {
                    UpdateBagAddon(info->AtkUnitBase, baseBag + offset, replace);
                }
            }

            return;
        }

        // Normal inventory (Inventory): 1 bag via AddonControl.ChildAddons.
        var normal = (AddonInventory*)unitManager->GetAddonByName("Inventory");
        if (normal != null && normal->IsVisible && normal->TabIndex is >= 0 and <= 3)
        {
            foreach (var childPtr in normal->AddonControl.ChildAddons)
            {
                var info = childPtr.Value;
                if (info == null || info->AtkUnitBase == null || !info->AtkUnitBase->IsVisible)
                    continue;

                if (info->AtkUnitBase->NameString == "InventoryGrid")
                {
                    UpdateBagAddon(info->AtkUnitBase, normal->TabIndex, replace);
                    break;
                }
            }
        }
    }

    private unsafe void UpdateBagAddon(AtkUnitBase* bagAddon, int visualBagIndex, bool replace)
    {
        var invManager = InventoryManager.Instance();
        if (invManager == null)
            return;

        var itemOrder = ItemOrderModule.Instance();
        var sorter = itemOrder != null ? itemOrder->InventorySorter : null;

        for (var i = 0; i < 35; i++)
        {
            InventoryItem* item = null;
            var visualIndex = visualBagIndex * 35 + i;

            if (sorter != null && visualIndex >= 0 && visualIndex < sorter->Items.Count)
            {
                var entry = sorter->Items[visualIndex].Value;
                if (entry != null && entry->Page < 4)
                {
                    var realType = (InventoryType)((int)InventoryType.Inventory1 + entry->Page);
                    item = invManager->GetInventorySlot(realType, entry->Slot);
                }
            }
            else
            {
                var fallbackType = (InventoryType)((int)InventoryType.Inventory1 + visualBagIndex);
                item = invManager->GetInventorySlot(fallbackType, i);
            }

            if (item == null || item->ItemId == 0)
                continue;

            var baseItemId = MountDetector.NormalizeItemId(item->ItemId);
            if (baseItemId == 0 || !mountDetector.TryGetMountInfo(baseItemId, out var mountInfo) || mountInfo == null)
                continue;

            if (!mountInfo.HasMountIconTexture || mountInfo.MountIconId == 0)
                continue;

            var slotNode = bagAddon->GetNodeById(SlotNodeIdOffset + (uint)i);
            if (slotNode == null)
                continue;

            var compNode = slotNode->GetAsAtkComponentNode();
            if (compNode == null || compNode->Component == null || compNode->Component->GetComponentType() != ComponentType.DragDrop)
                continue;

            var dragDrop = (AtkComponentDragDrop*)compNode->Component;
            var icon = GetIconFromDragDrop(dragDrop);
            ApplyIconSwap(icon, dragDrop, mountInfo, replace, allowZeroCurrentIconId: false);
        }
    }

    private unsafe void UpdateNeedGreed(bool replace)
    {
        var unitManager = RaptureAtkUnitManager.Instance();
        if (unitManager == null)
            return;

        var addon = (AddonNeedGreed*)unitManager->GetAddonByName("NeedGreed");
        if (addon == null || !addon->IsVisible || addon->NumItems <= 0)
            return;

        var items = addon->Items;
        var itemCount = Math.Min(addon->NumItems, items.Length);

        // Update the selected item icon in the NeedGreed header if it's a mount item.
        if (addon->SelectedItemIndex >= 0 && addon->SelectedItemIndex < itemCount)
        {
            var selectedBaseId = MountDetector.NormalizeItemId(items[addon->SelectedItemIndex].ItemId);
            if (selectedBaseId != 0 && mountDetector.TryGetMountInfo(selectedBaseId, out var selectedMount) && selectedMount != null)
            {
                SwapMatchingIconsInNodeList(&addon->UldManager, selectedMount, replace, allowZeroCurrentIconId: false);
            }
        }

        // Update each loot row inside NeedGreed's AtkComponentList.
        var list = FindFirstListComponent(&addon->UldManager);
        if (list == null || list->ItemRendererList == null)
            return;

        var rows = Math.Min(list->ListLength, itemCount);
        for (var r = 0; r < rows; r++)
        {
            var renderer = list->ItemRendererList[r].AtkComponentListItemRenderer;
            if (renderer == null)
                continue;

            var baseItemId = MountDetector.NormalizeItemId(items[r].ItemId);
            if (baseItemId == 0 || !mountDetector.TryGetMountInfo(baseItemId, out var mountInfo) || mountInfo == null)
                continue;

            SwapMatchingIconsInNodeList(&renderer->UldManager, mountInfo, replace, allowZeroCurrentIconId: true);
        }
    }

    private unsafe void UpdateDragDropPreview(bool replace)
    {
        var unitManager = RaptureAtkUnitManager.Instance();
        if (unitManager == null)
            return;

        var dragDropAddon = unitManager->GetAddonByName("DragDropS");
        if (dragDropAddon == null || !dragDropAddon->IsVisible)
            return;

        var hoveredId = MountDetector.NormalizeItemId(gameGui.HoveredItem);
        if (hoveredId == 0 || !mountDetector.TryGetMountInfo(hoveredId, out var mountInfo) || mountInfo == null)
            return;

        SwapMatchingIconsInNodeList(&dragDropAddon->UldManager, mountInfo, replace, allowZeroCurrentIconId: false);
    }

    private static unsafe void SwapMatchingIconsInNodeList(
        AtkUldManager* uldManager,
        MountItemInfo mountInfo,
        bool replace,
        bool allowZeroCurrentIconId)
    {
        if (uldManager == null || uldManager->NodeList == null || !mountInfo.HasMountIconTexture || mountInfo.MountIconId == 0)
            return;

        var count = uldManager->NodeListCount;
        for (var i = 0; i < count; i++)
        {
            var node = uldManager->NodeList[i];
            if (node == null)
                continue;

            var compNode = node->GetAsAtkComponentNode();
            if (compNode == null || compNode->Component == null)
                continue;

            var type = compNode->Component->GetComponentType();
            if (type == ComponentType.Icon)
            {
                ApplyIconSwap((AtkComponentIcon*)compNode->Component, null, mountInfo, replace, allowZeroCurrentIconId);
            }
            else if (type == ComponentType.DragDrop)
            {
                var dragDrop = (AtkComponentDragDrop*)compNode->Component;
                ApplyIconSwap(GetIconFromDragDrop(dragDrop), dragDrop, mountInfo, replace, allowZeroCurrentIconId);
            }
        }
    }

    private static unsafe AtkComponentList* FindFirstListComponent(AtkUldManager* uldManager)
    {
        if (uldManager == null || uldManager->NodeList == null)
            return null;

        var count = uldManager->NodeListCount;
        for (var i = 0; i < count; i++)
        {
            var node = uldManager->NodeList[i];
            if (node == null)
                continue;

            var compNode = node->GetAsAtkComponentNode();
            if (compNode == null || compNode->Component == null)
                continue;

            if (compNode->Component->GetComponentType() == ComponentType.List)
                return (AtkComponentList*)compNode->Component;
        }

        return null;
    }

    private static unsafe AtkComponentIcon* GetIconFromDragDrop(AtkComponentDragDrop* dragDrop)
    {
        if (dragDrop == null)
            return null;

        if (dragDrop->AtkComponentIcon != null)
            return dragDrop->AtkComponentIcon;

        var iconResNode = dragDrop->UldManager.SearchNodeById(DragDropIconNodeId);
        if (iconResNode != null)
        {
            var iconCompNode = iconResNode->GetAsAtkComponentNode();
            if (iconCompNode != null && iconCompNode->Component != null && iconCompNode->Component->GetComponentType() == ComponentType.Icon)
                return (AtkComponentIcon*)iconCompNode->Component;
        }

        return null;
    }

    private static unsafe void ApplyIconSwap(
        AtkComponentIcon* icon,
        AtkComponentDragDrop* dragDrop,
        MountItemInfo mountInfo,
        bool replace,
        bool allowZeroCurrentIconId)
    {
        if (icon == null)
            return;

        var targetIconId = replace ? mountInfo.MountIconId : mountInfo.ItemIconId;
        var currentIconId = icon->IconId;
        if (currentIconId == targetIconId)
            return;

        if (replace)
        {
            var matchesItemIcon = currentIconId == mountInfo.ItemIconId || (allowZeroCurrentIconId && currentIconId == 0);
            if (!matchesItemIcon)
                return;
        }
        else
        {
            if (currentIconId != mountInfo.MountIconId)
                return;
        }

        var loaded = icon->LoadIcon(targetIconId);
        if (icon->IconImage != null)
        {
            icon->IconImage->LoadIconTexture(targetIconId, 0);
            icon->IconImage->AtkResNode.IsDirty = true;
        }

        if (!loaded && dragDrop != null)
            dragDrop->LoadIcon(targetIconId);
    }
}
