using System.Collections.Generic;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace MountPreview.Services;

public sealed class MountDetector
{
    public const uint MountUnlockActionId = 1322;
    public const uint ArtworkIconOffset = 64000;

    private readonly IDataManager dataManager;
    private readonly ITextureProvider textureProvider;
    private readonly Dictionary<uint, MountItemInfo?> cache = new();

    public MountDetector(IDataManager dataManager, ITextureProvider textureProvider)
    {
        this.dataManager = dataManager;
        this.textureProvider = textureProvider;
    }

    /// <summary>
    /// Normalizes raw item IDs from <see cref="IGameGui.HoveredItem"/> or <c>AgentItemDetail</c>,
    /// stripping HQ (+1,000,000) and collectible (+500,000) offsets and ignoring event items (>= 2,000,000).
    /// </summary>
    public static uint NormalizeItemId(ulong rawItemId)
    {
        if (rawItemId is 0 or >= 2_000_000)
            return 0;

        return (uint)(rawItemId % 500_000);
    }

    public bool TryGetItemName(uint baseItemId, out string itemName)
    {
        itemName = string.Empty;
        if (baseItemId == 0)
            return false;

        var itemSheet = dataManager.GetExcelSheet<Item>();
        if (!itemSheet.TryGetRow(baseItemId, out var item))
            return false;

        itemName = item.Name.ExtractText();
        return true;
    }

    public bool TryGetMountInfo(uint baseItemId, out MountItemInfo? info)
    {
        info = null;
        if (baseItemId == 0)
            return false;

        if (cache.TryGetValue(baseItemId, out info))
            return info != null;

        var itemSheet = dataManager.GetExcelSheet<Item>();
        if (!itemSheet.TryGetRow(baseItemId, out var item))
        {
            cache[baseItemId] = null;
            return false;
        }

        if (item.ItemAction.RowId == 0 || !item.ItemAction.IsValid)
        {
            cache[baseItemId] = null;
            return false;
        }

        var itemAction = item.ItemAction.Value;
        if (itemAction.Action.RowId != MountUnlockActionId || itemAction.Data.Count == 0)
        {
            cache[baseItemId] = null;
            return false;
        }

        uint mountId = itemAction.Data[0];
        if (mountId == 0)
        {
            cache[baseItemId] = null;
            return false;
        }

        var mountSheet = dataManager.GetExcelSheet<Mount>();
        if (!mountSheet.TryGetRow(mountId, out var mount) || mount.Icon == 0)
        {
            cache[baseItemId] = null;
            return false;
        }

        uint mountIconId = mount.Icon;
        uint artworkIconId = mountIconId + ArtworkIconOffset;

        var mountIconPath = ResolveIconPath(mountIconId);
        var artworkIconPath = ResolveIconPath(artworkIconId);

        info = new MountItemInfo(
            ItemId: baseItemId,
            ItemName: item.Name.ExtractText(),
            ItemIconId: item.Icon,
            MountId: mountId,
            MountName: mount.Singular.ExtractText(),
            MountIconId: mountIconId,
            ArtworkIconId: artworkIconId,
            MountIconPath: mountIconPath,
            ArtworkIconPath: artworkIconPath);

        cache[baseItemId] = info;
        return true;
    }

    private string? ResolveIconPath(uint iconId)
    {
        if (textureProvider.TryGetIconPath(new GameIconLookup(iconId, hiRes: true), out var hiResPath) &&
            !string.IsNullOrEmpty(hiResPath))
        {
            return hiResPath;
        }

        if (textureProvider.TryGetIconPath(new GameIconLookup(iconId, hiRes: false), out var loResPath) &&
            !string.IsNullOrEmpty(loResPath))
        {
            return loResPath;
        }

        return null;
    }
}
