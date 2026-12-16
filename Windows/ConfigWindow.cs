using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;

namespace MountPreview.Windows;

public class ConfigWindow : Window, IDisposable
{
    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin)
        : base("MountPreview###MountPreviewConfigWindow", ImGuiWindowFlags.AlwaysAutoResize)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(360, 160),
            MaximumSize = new Vector2(640, 600),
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
        var artwork = plugin.ArtworkController;

        ImGui.TextColored(ImGuiColors.DalamudViolet, "Milestone 2: Artwork Preview");
        ImGui.Separator();

        var showArtwork = config.ShowArtwork;
        if (ImGui.Checkbox("Show artwork", ref showArtwork))
        {
            config.ShowArtwork = showArtwork;
            config.Save();
            detector.RefreshActiveTooltip(config.ShowArtwork);
        }

        ImGui.Spacing();
        ImGui.TextDisabled($"Renderer: {(artwork.IsUsingFallback ? "ImGui Overlay Fallback" : artwork.IsNativeNodeAttached ? "KamiToolKit Native Node" : "Idle")}");

        ImGui.Separator();
        ImGui.TextUnformatted($"ItemDetail Active: {(detector.IsTooltipVisible ? "Yes" : "No")}");
        ImGui.TextUnformatted($"Source: {detector.CurrentSource}");

        if (detector.CurrentMount is { } mount)
        {
            ImGui.TextColored(ImGuiColors.HealerGreen, $"Mount: #{mount.MountId} ({mount.MountName})");
            ImGui.TextUnformatted($"Artwork Icon ID: {mount.ArtworkIconId} ({(mount.HasArtworkTexture ? "OK" : "Missing")})");
        }
        else if (detector.CurrentNormalizedItemId != 0)
        {
            ImGui.TextColored(ImGuiColors.DalamudGrey, $"Non-mount item: {detector.CurrentItemName} ({detector.CurrentNormalizedItemId})");
        }
        else
        {
            ImGui.TextDisabled("Hover a mount item or click a chat item link to preview.");
        }
    }
}
