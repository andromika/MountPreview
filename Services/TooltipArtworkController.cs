using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using Bounds = FFXIVClientStructs.FFXIV.Common.Math.Bounds;

namespace MountPreview.Services;

public sealed class TooltipArtworkController : IDisposable
{
    private const uint ArtworkNodeId = 900420;

    private readonly Configuration configuration;
    private readonly ITextureProvider textureProvider;
    private readonly IFramework framework;
    private readonly IAddonLifecycle addonLifecycle;
    private readonly IPluginLog log;

    private ImGuiImageNode? artworkNode;
    private nint attachedAddonPtr;

    private bool isArtworkActive;
    private bool isTextureLoaded;
    private bool useImGuiFallback;
    private MountItemInfo? activeMount;
    private uint loadedArtworkIconId;
    private int loadGeneration;

    // Temporary PreUpdate -> PostDraw expansion/clamping state so other plugins
    // (e.g. Price Insight) and Alt-hide/show never see our expanded tooltip height.
    private bool hasTemporaryLayout;
    private ushort savedWindowHeight;
    private ushort savedBgHeight;
    private ushort savedRootHeight;
    private float savedInsertNodeY;
    private short savedRootY;

    public bool IsNativeNodeAttached => IsNodeValid() && attachedAddonPtr != nint.Zero;
    public bool IsUsingFallback => useImGuiFallback;

    public TooltipArtworkController(
        Configuration configuration,
        ITextureProvider textureProvider,
        IFramework framework,
        IAddonLifecycle addonLifecycle,
        IPluginLog log)
    {
        this.configuration = configuration;
        this.textureProvider = textureProvider;
        this.framework = framework;
        this.addonLifecycle = addonLifecycle;
        this.log = log;

        this.addonLifecycle.RegisterListener(AddonEvent.PreUpdate, TooltipDetector.AddonName, OnPreUpdate);
        this.addonLifecycle.RegisterListener(AddonEvent.PostDraw, TooltipDetector.AddonName, OnPostDraw);
    }

    public unsafe void UpdateForItem(AtkUnitBase* addon, MountItemInfo? mountInfo)
    {
        if (addon == null)
        {
            ClearArtwork(null);
            return;
        }

        if (!configuration.ShowArtwork || mountInfo == null || !mountInfo.HasArtworkTexture)
        {
            ClearArtwork(addon);
            return;
        }

        activeMount = mountInfo;

        if (!EnsureNativeNodeAttached(addon))
        {
            useImGuiFallback = true;
            isArtworkActive = true;
            return;
        }

        useImGuiFallback = false;
        isArtworkActive = true;

        if (loadedArtworkIconId != mountInfo.ArtworkIconId)
        {
            LoadArtworkTextureAsync(mountInfo.ArtworkIconId);
        }
        else if (isTextureLoaded && IsNodeValid())
        {
            artworkNode!.IsVisible = true;
        }
    }

    public unsafe void OnToggleOff(AtkUnitBase* addon)
    {
        ClearArtwork(addon);
    }

    public unsafe void OnTooltipHidden(AtkUnitBase* addon)
    {
        ClearArtwork(addon);
    }

    public unsafe void OnTooltipFinalizing(AtkUnitBase* addon)
    {
        RestoreTemporaryLayout(addon);
        DisposeNativeNode();
        isArtworkActive = false;
        useImGuiFallback = false;
        activeMount = null;
    }

    public unsafe void ClearArtwork(AtkUnitBase* addon)
    {
        RestoreTemporaryLayout(addon);
        HideNativeNode();
        isArtworkActive = false;
        useImGuiFallback = false;
        activeMount = null;
    }

    /// <summary>
    /// Renders the ImGui overlay fallback if native node attachment was unavailable.
    /// </summary>
    public unsafe void DrawFallbackOverlay()
    {
        if (!useImGuiFallback || !isArtworkActive || !configuration.ShowArtwork || activeMount is not { HasArtworkTexture: true } mount)
            return;

        var addon = RaptureAtkUnitManager.Instance()->GetAddonByName(TooltipDetector.AddonName);
        if (addon == null || !addon->IsVisible)
            return;

        var wrap = textureProvider.GetFromGameIcon(new GameIconLookup(mount.ArtworkIconId, hiRes: true)).GetWrapOrDefault()
                   ?? textureProvider.GetFromGameIcon(new GameIconLookup(mount.ArtworkIconId, hiRes: false)).GetWrapOrDefault();
        if (wrap == null)
            return;

        Bounds bounds;
        addon->GetWindowBounds(&bounds);

        var uiScale = addon->Scale > 0f ? addon->Scale : 1f;
        var scale = Math.Clamp(configuration.ArtworkScale, 0.3f, 1.0f);
        var tooltipWidth = Math.Max(80f, (float)bounds.Width);
        var artSize = Math.Clamp((tooltipWidth - 16f * uiScale) * scale, 64f * uiScale, tooltipWidth);
        var padding = 8f * uiScale;
        var frameSize = artSize + padding * 2f;

        var viewport = ImGui.GetMainViewport();
        var vpPos = viewport.Pos;
        var vpSize = viewport.Size;

        var posX = bounds.Pos1.X + (tooltipWidth - frameSize) * 0.5f;
        var posY = bounds.Pos2.Y + 4f * uiScale;

        if (posY + frameSize > vpPos.Y + vpSize.Y - padding)
            posY = bounds.Pos1.Y - frameSize - 4f * uiScale;

        posX = Math.Clamp(posX, vpPos.X + padding, Math.Max(vpPos.X + padding, vpPos.X + vpSize.X - frameSize - padding));
        posY = Math.Clamp(posY, vpPos.Y + padding, Math.Max(vpPos.Y + padding, vpPos.Y + vpSize.Y - frameSize - padding));

        var drawList = ImGui.GetForegroundDrawList();
        var min = new Vector2(posX, posY);
        var max = min + new Vector2(frameSize, frameSize);

        drawList.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(0.08f, 0.08f, 0.09f, 0.92f)), 4f * uiScale);
        drawList.AddRect(min, max, ImGui.GetColorU32(new Vector4(0.55f, 0.49f, 0.36f, 0.9f)), 4f * uiScale);
        drawList.AddImage(wrap.Handle, min + new Vector2(padding, padding), max - new Vector2(padding, padding));
    }

    public unsafe void Dispose()
    {
        addonLifecycle.UnregisterListener(AddonEvent.PreUpdate, TooltipDetector.AddonName, OnPreUpdate);
        addonLifecycle.UnregisterListener(AddonEvent.PostDraw, TooltipDetector.AddonName, OnPostDraw);

        Interlocked.Increment(ref loadGeneration);

        var addon = RaptureAtkUnitManager.Instance()->GetAddonByName(TooltipDetector.AddonName);
        RestoreTemporaryLayout(addon);
        DisposeNativeNode();

        isArtworkActive = false;
        useImGuiFallback = false;
        activeMount = null;
    }

    private unsafe bool IsNodeValid() => artworkNode != null && artworkNode.Node != null;

    private unsafe bool EnsureNativeNodeAttached(AtkUnitBase* addon)
    {
        if (IsNodeValid() && attachedAddonPtr == (nint)addon)
            return true;

        DisposeNativeNode();

        var insertNode = addon->GetNodeById(2);
        if (insertNode == null)
        {
            log.Warning("[Artwork] ItemDetail node #2 not found; falling back to ImGui overlay.");
            return false;
        }

        try
        {
            var node = new ImGuiImageNode
            {
                NodeId = ArtworkNodeId,
                NodeFlags = NodeFlags.AnchorTop | NodeFlags.AnchorLeft,
                WrapMode = WrapMode.Stretch,
                FitTexture = true,
                IsVisible = false,
            };

            node.AttachNode(insertNode, NodePosition.AfterTarget);
            artworkNode = node;
            attachedAddonPtr = (nint)addon;
            loadedArtworkIconId = 0;
            isTextureLoaded = false;
            return true;
        }
        catch (Exception ex)
        {
            log.Error(ex, "[Artwork] Failed to attach KamiToolKit ImGuiImageNode; falling back to ImGui overlay.");
            DisposeNativeNode();
            return false;
        }
    }

    private void LoadArtworkTextureAsync(uint artworkIconId)
    {
        var generation = Interlocked.Increment(ref loadGeneration);
        loadedArtworkIconId = artworkIconId;
        isTextureLoaded = false;

        if (IsNodeValid())
            artworkNode!.IsVisible = false;

        _ = Task.Run(async () =>
        {
            try
            {
                var tex = await textureProvider
                    .GetFromGameIcon(new GameIconLookup(artworkIconId, hiRes: true))
                    .RentAsync()
                    .ConfigureAwait(false);

                await framework.RunOnTick(() =>
                {
                    if (generation != loadGeneration || !IsNodeValid() || !isArtworkActive)
                    {
                        tex.Dispose();
                        return;
                    }

                    artworkNode!.LoadTexture(tex);
                    artworkNode.TextureSize = tex.Size;
                    artworkNode.FitTexture = true;
                    artworkNode.IsVisible = true;
                    artworkNode.MarkDirty();
                    isTextureLoaded = true;
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                log.Warning(ex, $"[Artwork] Failed to load artwork icon {artworkIconId}.");
            }
        });
    }

    private unsafe void OnPreUpdate(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.IsNull)
            return;

        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null)
            return;

        // Safety net in case a previous frame ran PreUpdate without PostDraw.
        if (hasTemporaryLayout)
            RestoreTemporaryLayout(addon);

        if (!isArtworkActive || useImGuiFallback || !configuration.ShowArtwork || !addon->IsVisible || !IsNodeValid())
            return;

        var rootNode = addon->RootNode;
        var windowNode = addon->WindowNode;
        var insertNode = addon->GetNodeById(2);
        if (rootNode == null || windowNode == null || windowNode->Component == null || insertNode == null)
            return;

        var bgNode = windowNode->Component->UldManager.SearchNodeById(2);

        // Save the untouched height & Y (after the game and any other tooltip plugins laid out their content).
        savedWindowHeight = windowNode->AtkResNode.Height;
        savedBgHeight = bgNode != null ? bgNode->Height : savedWindowHeight;
        savedRootHeight = rootNode->Height;
        savedInsertNodeY = insertNode->Y;
        savedRootY = rootNode->GetYShort();
        hasTemporaryLayout = true;

        var scale = Math.Clamp(configuration.ArtworkScale, 0.3f, 1.0f);
        var maxWidth = Math.Max(48f, rootNode->Width - 20f);
        var artSize = MathF.Round(maxWidth * scale);

        // Mount Guide artwork textures (068xxx) are 1:1 square (192x192 NQ / 384x384 HR1).
        var artX = (rootNode->Width - artSize) * 0.5f;
        var artY = Math.Max(8f, savedWindowHeight - 12f);
        var expandedHeight = (ushort)Math.Clamp(MathF.Ceiling(artY + artSize + 16f), savedWindowHeight, ushort.MaxValue);

        artworkNode!.Position = new Vector2(artX, artY);
        artworkNode.Size = new Vector2(artSize, artSize);
        if (isTextureLoaded)
            artworkNode.IsVisible = true;

        windowNode->AtkResNode.SetHeight(expandedHeight);
        if (bgNode != null)
            bgNode->SetHeight(expandedHeight);

        insertNode->SetPositionFloat(insertNode->X, expandedHeight - 20f);
        rootNode->SetHeight(expandedHeight);

        // Keep the expanded tooltip on-screen, respecting UI scale.
        var uiScale = addon->Scale > 0f ? addon->Scale : 1f;
        var screenHeight = (float)Device.Instance()->Height;
        var padding = 8f * uiScale;
        var scaledHeight = expandedHeight * uiScale;

        if (savedRootY + scaledHeight > screenHeight - padding)
        {
            var clampedY = (short)Math.Max(padding, screenHeight - padding - scaledHeight);
            rootNode->SetYShort(clampedY);
        }
    }

    private unsafe void OnPostDraw(AddonEvent type, AddonArgs args)
    {
        if (!hasTemporaryLayout || args.Addon.IsNull)
            return;

        var addon = (AtkUnitBase*)args.Addon.Address;
        RestoreTemporaryLayout(addon);
    }

    private unsafe void RestoreTemporaryLayout(AtkUnitBase* addon)
    {
        if (!hasTemporaryLayout)
            return;

        hasTemporaryLayout = false;

        if (addon == null)
            return;

        if (addon->WindowNode != null)
        {
            addon->WindowNode->AtkResNode.SetHeight(savedWindowHeight);
            if (addon->WindowNode->Component != null)
            {
                var bgNode = addon->WindowNode->Component->UldManager.SearchNodeById(2);
                if (bgNode != null)
                    bgNode->SetHeight(savedBgHeight);
            }
        }

        var insertNode = addon->GetNodeById(2);
        if (insertNode != null)
            insertNode->SetPositionFloat(insertNode->X, savedInsertNodeY);

        if (addon->RootNode != null)
        {
            addon->RootNode->SetHeight(savedRootHeight);
            addon->RootNode->SetYShort(savedRootY);
        }
    }

    private void HideNativeNode()
    {
        if (IsNodeValid())
            artworkNode!.IsVisible = false;
    }

    private void DisposeNativeNode()
    {
        loadedArtworkIconId = 0;
        isTextureLoaded = false;
        attachedAddonPtr = nint.Zero;

        if (IsNodeValid())
        {
            artworkNode!.Dispose();
        }

        artworkNode = null;
    }
}
