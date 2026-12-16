using System;
using Dalamud.Configuration;

namespace MountPreview;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    public bool ReplaceItemIcon { get; set; } = true;
    public bool ShowArtwork { get; set; } = true;
    public float ArtworkScale { get; set; } = 0.8f;

    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
