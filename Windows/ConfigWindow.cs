using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace MountPreview.Windows;

public class ConfigWindow : Window, IDisposable
{
    private const float DefaultArtworkScale = 0.8f;

    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin)
        : base("MountPreview Settings###MountPreviewConfigWindow", ImGuiWindowFlags.AlwaysAutoResize)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(340, 140),
            MaximumSize = new Vector2(600, 500),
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
            ImGui.SetTooltip("Attach the Mount Guide artwork to the bottom of the item tooltip.");

        using (ImRaii.Disabled(!config.ShowArtwork))
        {
            ImGui.SetNextItemWidth(180f * ImGuiHelpers.GlobalScale);
            var sizePercent = Math.Clamp((int)MathF.Round(config.ArtworkScale * 100f), 30, 100);
            if (ImGui.SliderInt("Artwork size", ref sizePercent, 30, 100, "%d%%"))
            {
                config.ArtworkScale = sizePercent / 100f;
                config.Save();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Width and height of the Mount Guide artwork relative to the tooltip width.");

            ImGui.SameLine();
            if (ImGui.Button("Reset"))
            {
                config.ArtworkScale = DefaultArtworkScale;
                config.Save();
            }
        }

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Status"))
        {
            var artwork = plugin.ArtworkController;
            var icon = plugin.IconController;

            ImGui.TextUnformatted($"Artwork Renderer: {(artwork.IsUsingFallback ? "ImGui Overlay Fallback" : artwork.IsNativeNodeAttached ? "KamiToolKit Native Node" : "Idle")}");
            ImGui.TextUnformatted($"Tooltip Icon Swapped: {(icon.IsIconReplaced ? "Yes" : "No")}");
            ImGui.TextUnformatted($"Tooltip Active: {(detector.IsTooltipVisible ? "Yes" : "No")} ({detector.CurrentSource})");

            if (detector.CurrentMount is { } mount)
            {
                ImGui.TextColored(ImGuiColors.HealerGreen, $"Mount: #{mount.MountId} ({mount.MountName})");
                ImGui.TextUnformatted($"Icon: {mount.ItemIconId} -> {mount.MountIconId} | Artwork: {mount.ArtworkIconId}");
            }
            else if (detector.CurrentNormalizedItemId != 0)
            {
                ImGui.TextColored(ImGuiColors.DalamudGrey, $"Non-mount: {detector.CurrentItemName} ({detector.CurrentNormalizedItemId})");
            }
            else
            {
                ImGui.TextDisabled("Hover a mount item or click a chat item link to preview.");
            }
        }
    }
}
