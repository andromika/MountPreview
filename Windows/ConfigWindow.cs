using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace MountPreview.Windows;

public sealed class ConfigWindow : Window, IDisposable
{
    private const float DefaultArtworkScale = 0.8f;

    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin)
        : base("MountPreview###MountPreviewConfigWindow", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(310, 0),
            MaximumSize = new Vector2(500, 400),
        };

        this.plugin = plugin;
    }

    public void Dispose()
    {
    }

    public override void Draw()
    {
        var config = plugin.Configuration;
        var detector = plugin.TooltipDetector;

        var replaceIcon = config.ReplaceItemIcon;
        if (ImGui.Checkbox("Replace item icon", ref replaceIcon))
        {
            config.ReplaceItemIcon = replaceIcon;
            config.Save();
            detector.RefreshActiveTooltip(config);
            plugin.InventoryLootIconController.RefreshAll();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Show the mount's icon instead of the item's in tooltips, inventory, and loot drops.");

        var showArtwork = config.ShowArtwork;
        if (ImGui.Checkbox("Show artwork", ref showArtwork))
        {
            config.ShowArtwork = showArtwork;
            config.Save();
            detector.RefreshActiveTooltip(config);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Attach the Mount Guide artwork to the bottom of mount item tooltips.");

        using (ImRaii.Disabled(!config.ShowArtwork))
        {
            ImGui.SetNextItemWidth(160f * ImGuiHelpers.GlobalScale);
            var sizePercent = Math.Clamp((int)MathF.Round(config.ArtworkScale * 100f), 30, 100);
            if (ImGui.SliderInt("Artwork size", ref sizePercent, 30, 100, "%d%%"))
            {
                config.ArtworkScale = sizePercent / 100f;
                config.Save();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Size of the Mount Guide artwork relative to the tooltip width.");

            ImGui.SameLine();
            if (ImGui.Button("Reset"))
            {
                config.ArtworkScale = DefaultArtworkScale;
                config.Save();
            }
        }
    }
}
