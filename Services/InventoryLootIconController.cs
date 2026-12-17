using System;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MountPreview.Services;

public sealed class InventoryLootIconController : IDisposable // maybe separate this
{
    private const uint SlotNodeIdOffset = 3;
    private const uint DragDropIconNodeId = 2;
    private const uint NeedGreedListNodeId = 6;
    private const uint NeedGreedItemIconNodeId = 13;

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
        var unitManager = RaptureAtkUnitManager.Instance(); // idk if intercept ok
        if (unitManager == null)
            return;

        // Open All (4 bags)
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
                        UpdateBagAddon(info->AtkUnitBase, bagIndex, replace);
                }
            }

            return;
        }

        // Expanded (2 bags)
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
                    UpdateBagAddon(info->AtkUnitBase, baseBag + offset, replace);
            }

            return;
        }

        // Normal (1 bag)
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
        /*
        var invManager = InventoryManager.Instance();
        if (invManager == null)
            return;

        // /isort is client-side only, so map visual slot -> real bag/slot through ItemOrderModule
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
            ApplyIconSwap(GetIconFromDragDrop(dragDrop), dragDrop, mountInfo, replace);
        }
        */
    }

    private unsafe void UpdateNeedGreed(bool replace)
    {
        var unitManager = RaptureAtkUnitManager.Instance();
        if (unitManager == null)
            return;

        var addon = (AddonNeedGreed*)unitManager->GetAddonByName("NeedGreed");
        if (addon == null || !addon->IsVisible)
            return;

        var list = addon->GetComponentListById(NeedGreedListNodeId);
        if (list == null)
            list = FindFirstListComponent(&addon->UldManager);
        if (list == null || list->ItemRendererList == null)
            return;

        var listCount = Math.Min(list->ListLength, 16);
        if (listCount <= 0)
            return;

        Span<uint> itemIds = stackalloc uint[16];
        var addonItems = addon->Items;
        var hasAddonItemIds = false;
        var addonCount = Math.Min(addon->NumItems, addonItems.Length);
        for (var i = 0; i < addonCount; i++)
        {
            itemIds[i] = addonItems[i].ItemId;
            if (itemIds[i] != 0)
                hasAddonItemIds = true;
        }

        if (!hasAddonItemIds)
        {
            var loot = Loot.Instance();
            if (loot != null)
            {
                var lootItems = loot->Items;
                var idx = 0;
                for (var i = 0; i < lootItems.Length && idx < 16; i++)
                {
                    if (lootItems[i].ItemId != 0)
                        itemIds[idx++] = lootItems[i].ItemId;
                }
            }
        }

        for (var i = 0; i < listCount; i++)
        {
            var baseItemId = MountDetector.NormalizeItemId(itemIds[i]);
            if (baseItemId == 0 ||
                !mountDetector.TryGetMountInfo(baseItemId, out var mountInfo) ||
                mountInfo == null ||
                !mountInfo.HasMountIconTexture ||
                mountInfo.MountIconId == 0)
            {
                continue;
            }

            var targetIconId = replace ? mountInfo.MountIconId : mountInfo.ItemIconId;
            var hasAddonSlot = i < addonCount && addonItems[i].ItemId != 0;
            var addonIconId = hasAddonSlot ? addonItems[i].IconId : 0u;
            var listIconId = list->ItemRendererList[i].IconId;

            if ((!hasAddonSlot || addonIconId == targetIconId) && listIconId == targetIconId)
                continue;

            if (replace)
            {
                var addonMatches = !hasAddonSlot || addonIconId == mountInfo.ItemIconId || addonIconId == mountInfo.MountIconId || addonIconId == 0;
                var listMatches = listIconId == mountInfo.ItemIconId || listIconId == mountInfo.MountIconId || listIconId == 0;
                if (!addonMatches || !listMatches)
                    continue;
            }
            else if (addonIconId != mountInfo.MountIconId && listIconId != mountInfo.MountIconId)
            {
                continue;
            }

            // NeedGreed redraws node #13 from addon->Items[i].IconId on its own tick, so update both
            if (hasAddonSlot)
                addonItems[i].IconId = targetIconId;

            list->SetItemIcon(i, targetIconId);

            var renderer = list->GetItemRenderer(i);
            if (renderer != null)
            {
                var iconResNode = renderer->UldManager.SearchNodeById(NeedGreedItemIconNodeId);
                if (iconResNode != null && iconResNode->Type == NodeType.Image)
                {
                    var iconImage = (AtkImageNode*)iconResNode;
                    iconImage->LoadIconTexture(targetIconId, 0);
                    iconImage->AtkResNode.IsDirty = true;
                }
            }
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

        SwapMatchingIconsInNodeList(&dragDropAddon->UldManager, mountInfo, replace);
    }

    private static unsafe void SwapMatchingIconsInNodeList(AtkUldManager* uldManager, MountItemInfo mountInfo, bool replace)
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
                ApplyIconSwap((AtkComponentIcon*)compNode->Component, null, mountInfo, replace);
            }
            else if (type == ComponentType.DragDrop)
            {
                var dragDrop = (AtkComponentDragDrop*)compNode->Component;
                ApplyIconSwap(GetIconFromDragDrop(dragDrop), dragDrop, mountInfo, replace);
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
        bool replace)
    {
        if (icon == null)
            return;

        var targetIconId = replace ? mountInfo.MountIconId : mountInfo.ItemIconId;
        var currentIconId = icon->IconId;
        if (currentIconId == targetIconId)
            return;

        if (replace && currentIconId != mountInfo.ItemIconId)
            return;
        if (!replace && currentIconId != mountInfo.MountIconId)
            return;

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
