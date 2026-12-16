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

    // strip HQ (+1m) and collectible (+500k) offsets; ignore event items (>= 2m)
    public static uint NormalizeItemId(ulong rawItemId)
    {
        if (rawItemId is 0 or >= 2_000_000)
            return 0;

        return (uint)(rawItemId % 500_000);
    }

    public bool TryGetMountInfo(uint baseItemId, out MountItemInfo? info)
    {
        info = null;
        if (baseItemId == 0)
            return false;

        if (!cache.TryGetValue(baseItemId, out info))
        {
            info = LookupMount(baseItemId);
            cache[baseItemId] = info;
        }

        return info != null;
    }

    private MountItemInfo? LookupMount(uint baseItemId)
    {
        var itemSheet = dataManager.GetExcelSheet<Item>();
        if (!itemSheet.TryGetRow(baseItemId, out var item))
            return null;

        if (item.ItemAction.RowId == 0 || !item.ItemAction.IsValid)
            return null;

        var itemAction = item.ItemAction.Value;
        if (itemAction.Action.RowId != MountUnlockActionId || itemAction.Data.Count == 0)
            return null;

        uint mountId = itemAction.Data[0];
        if (mountId == 0)
            return null;

        var mountSheet = dataManager.GetExcelSheet<Mount>();
        if (!mountSheet.TryGetRow(mountId, out var mount) || mount.Icon == 0)
            return null;

        uint mountIconId = mount.Icon;
        uint artworkIconId = mountIconId + ArtworkIconOffset;

        return new MountItemInfo(
            baseItemId,
            item.Name.ExtractText(),
            item.Icon,
            mountId,
            mount.Singular.ExtractText(),
            mountIconId,
            artworkIconId,
            ResolveIconPath(mountIconId),
            ResolveIconPath(artworkIconId));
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
