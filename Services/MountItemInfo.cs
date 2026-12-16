namespace MountPreview.Services;

public sealed record MountItemInfo(
    uint ItemId,
    string ItemName,
    ushort ItemIconId,
    uint MountId,
    string MountName,
    uint MountIconId,
    uint ArtworkIconId,
    string? MountIconPath,
    string? ArtworkIconPath)
{
    public bool HasMountIconTexture => !string.IsNullOrEmpty(MountIconPath);
    public bool HasArtworkTexture => !string.IsNullOrEmpty(ArtworkIconPath);
}
