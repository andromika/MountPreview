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
    private bool useImGuiFallback;
    private MountItemInfo? activeMount;
    private uint loadedArtworkIconId;
    private int loadGeneration;

    // Track only the height delta we added so we coexist cleanly with other tooltip plugins.
    private ushort lastAddedHeight;

    // Saved RootNode Y for PreUpdate -> PostDraw screen-bounds clamping.
    private bool hasSavedRootY;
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
            ClearArtwork(null, restoreHeight: false);
            return;
        }

        if (!configuration.ShowArtwork || mountInfo == null || !mountInfo.HasArtworkTexture)
        {
            // During PostRequestedUpdate for a non-mount item, the game already recalculated ItemDetail's height.
            // If we were toggled off while the same mount tooltip is still open, RefreshActiveTooltip calls ClearArtwork(..., restoreHeight: true).
            ClearArtwork(addon, restoreHeight: false);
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

        if (!ApplyNativeLayout(addon))
        {
            HideNativeNode();
            useImGuiFallback = true;
            isArtworkActive = true;
            return;
        }

        isArtworkActive = true;

        if (loadedArtworkIconId != mountInfo.ArtworkIconId)
        {
            LoadArtworkTextureAsync(mountInfo.ArtworkIconId);
        }
        else if (IsNodeValid())
        {
            artworkNode!.IsVisible = true;
        }
    }

    public unsafe void OnToggleOff(AtkUnitBase* addon)
    {
        ClearArtwork(addon, restoreHeight: true);
    }

    public unsafe void OnTooltipHidden(AtkUnitBase* addon)
    {
        ClearArtwork(addon, restoreHeight: true);
    }

    public unsafe void OnTooltipFinalizing(AtkUnitBase* addon)
    {
        RestoreClampedY(addon);
        RestoreAddedHeight(addon);
        DisposeNativeNode();
        isArtworkActive = false;
        useImGuiFallback = false;
        activeMount = null;
    }

    public unsafe void ClearArtwork(AtkUnitBase* addon, bool restoreHeight = true)
    {
        RestoreClampedY(addon);
        if (restoreHeight)
            RestoreAddedHeight(addon);
        else
            lastAddedHeight = 0;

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
        RestoreClampedY(addon);
        RestoreAddedHeight(addon);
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
            return true;
        }
        catch (Exception ex)
        {
            log.Error(ex, "[Artwork] Failed to attach KamiToolKit ImGuiImageNode; falling back to ImGui overlay.");
            DisposeNativeNode();
            return false;
        }
    }

    private unsafe bool ApplyNativeLayout(AtkUnitBase* addon)
    {
        if (!IsNodeValid())
            return false;

        var rootNode = addon->RootNode;
        var windowNode = addon->WindowNode;
        var insertNode = addon->GetNodeById(2);
        if (rootNode == null || windowNode == null || windowNode->Component == null || insertNode == null)
            return false;

        // First undo any height we previously added if ItemDetail did not reset its own height
        // (for example, when reappearing after pressing/releasing Alt or refreshing after a slider change).
        RestoreAddedHeight(addon);

        var bgNode = windowNode->Component->UldManager.SearchNodeById(2);
        var currentWindowHeight = windowNode->AtkResNode.Height;

        // Measure the actual bottom of all visible content nodes (both native ItemDetail groups
        // and any custom nodes added by other plugins such as marketboard price plugins).
        var contentBottomY = MeasureContentBottomY(addon, insertNode, currentWindowHeight);
        var artY = contentBottomY > 0f
            ? contentBottomY + 8f
            : Math.Max(8f, currentWindowHeight - 10f);

        var scale = Math.Clamp(configuration.ArtworkScale, 0.3f, 1.0f);
        var maxWidth = Math.Max(48f, rootNode->Width - 20f);
        var artSize = MathF.Round(maxWidth * scale);

        // Mount Guide artwork textures (068xxx) are 1:1 square (192x192 NQ / 384x384 HR1).
        var artX = (rootNode->Width - artSize) * 0.5f;
        var neededHeight = (ushort)Math.Clamp(MathF.Ceiling(artY + artSize + 14f), 0f, ushort.MaxValue);
        var expandedHeight = Math.Max(currentWindowHeight, neededHeight);

        artworkNode!.Position = new Vector2(artX, artY);
        artworkNode.Size = new Vector2(artSize, artSize);

        if (expandedHeight > currentWindowHeight)
        {
            lastAddedHeight = (ushort)(expandedHeight - currentWindowHeight);
            SetTooltipHeight(addon, bgNode, insertNode, expandedHeight);
        }
        else
        {
            lastAddedHeight = 0;
        }

        log.Debug(
            $"[Artwork] Layout: contentBottomY={contentBottomY:F1}, artY={artY:F1}, artSize={artSize:F0}, " +
            $"winH={currentWindowHeight} -> {expandedHeight} (+{lastAddedHeight})");

        return true;
    }

    private unsafe float MeasureContentBottomY(AtkUnitBase* addon, AtkResNode* insertNode, ushort currentWindowHeight)
    {
        var rootNode = addon->RootNode;
        if (rootNode == null)
            return 0f;

        var windowResNode = addon->WindowNode != null ? &addon->WindowNode->AtkResNode : null;
        var collisionNode = addon->WindowCollisionNode != null ? &addon->WindowCollisionNode->AtkResNode : null;
        var headerCollisionNode = addon->WindowHeaderCollisionNode != null ? &addon->WindowHeaderCollisionNode->AtkResNode : null;
        var artworkResNode = IsNodeValid() ? &artworkNode!.Node->AtkResNode : null;
        var maxBottom = 0f;

        var firstChild = rootNode->ChildNode;
        if (firstChild == null)
            return 0f;

        // Walk to the start of the sibling list and traverse forward so every child is visited regardless of insertion end.
        while (firstChild->PrevSiblingNode != null)
            firstChild = firstChild->PrevSiblingNode;

        for (var child = firstChild; child != null; child = child->NextSiblingNode)
        {
            if (child == windowResNode || child == collisionNode || child == headerCollisionNode || child == insertNode || child == artworkResNode)
                continue;

            if (child->NodeId == ArtworkNodeId || child->Type == NodeType.Collision)
                continue;

            if (!child->IsVisible())
                continue;

            // Skip full-window background frames/borders that span the entire tooltip height.
            if (child->Y <= 2f && child->Height >= currentWindowHeight - 4 && child->Type is NodeType.NineGrid or NodeType.Image)
                continue;

            var bottom = MeasureNodeTreeBottomY(child, 0f, artworkResNode);
            if (bottom > maxBottom)
                maxBottom = bottom;
        }

        return maxBottom;
    }

    private unsafe float MeasureNodeTreeBottomY(AtkResNode* node, float parentY, AtkResNode* artworkResNode)
    {
        if (node == null || node == artworkResNode || !node->IsVisible())
            return 0f;

        var absY = parentY + node->Y;
        var scaleY = node->ScaleY > 0f ? node->ScaleY : 1f;
        var maxBottom = node->Height > 0 ? absY + node->Height * scaleY : 0f;

        // Container ResNodes may have Height smaller than their dynamic text children.
        if (node->Type == NodeType.Res && node->ChildNode != null)
        {
            var firstChild = node->ChildNode;
            while (firstChild->PrevSiblingNode != null)
                firstChild = firstChild->PrevSiblingNode;

            for (var child = firstChild; child != null; child = child->NextSiblingNode)
            {
                if (child == artworkResNode || child->NodeId == ArtworkNodeId || child->Type == NodeType.Collision || !child->IsVisible())
                    continue;

                var childBottom = MeasureNodeTreeBottomY(child, absY, artworkResNode);
                if (childBottom > maxBottom)
                    maxBottom = childBottom;
            }
        }

        return maxBottom;
    }

    private static unsafe void SetTooltipHeight(AtkUnitBase* addon, AtkResNode* bgNode, AtkResNode* insertNode, ushort height)
    {
        if (addon->WindowNode != null)
            addon->WindowNode->AtkResNode.SetHeight(height);

        if (bgNode != null)
            bgNode->SetHeight(height);

        if (insertNode != null)
            insertNode->SetPositionFloat(insertNode->X, height - 20f);

        if (addon->RootNode != null)
            addon->RootNode->SetHeight(height);
    }

    private void LoadArtworkTextureAsync(uint artworkIconId)
    {
        var generation = Interlocked.Increment(ref loadGeneration);
        loadedArtworkIconId = artworkIconId;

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
        if (!isArtworkActive || useImGuiFallback || args.Addon.IsNull)
            return;

        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsVisible || addon->RootNode == null || addon->WindowNode == null)
            return;

        var uiScale = addon->Scale > 0f ? addon->Scale : 1f;
        var screenHeight = (float)Device.Instance()->Height;
        var padding = 8f * uiScale;
        var top = (float)addon->RootNode->GetYShort();
        var scaledHeight = addon->WindowNode->AtkResNode.Height * uiScale;

        if (top + scaledHeight > screenHeight - padding)
        {
            var clampedY = (short)Math.Max(padding, screenHeight - padding - scaledHeight);
            savedRootY = addon->RootNode->GetYShort();
            hasSavedRootY = true;
            addon->RootNode->SetYShort(clampedY);
        }
    }

    private unsafe void OnPostDraw(AddonEvent type, AddonArgs args)
    {
        if (!hasSavedRootY || args.Addon.IsNull)
            return;

        var addon = (AtkUnitBase*)args.Addon.Address;
        RestoreClampedY(addon);
    }

    private unsafe void RestoreClampedY(AtkUnitBase* addon)
    {
        if (!hasSavedRootY)
            return;

        hasSavedRootY = false;
        if (addon != null && addon->RootNode != null)
            addon->RootNode->SetYShort(savedRootY);
    }

    private unsafe void RestoreAddedHeight(AtkUnitBase* addon)
    {
        if (lastAddedHeight == 0)
            return;

        var delta = lastAddedHeight;
        lastAddedHeight = 0;

        if (addon == null || addon->WindowNode == null)
            return;

        var currentHeight = addon->WindowNode->AtkResNode.Height;
        if (currentHeight <= delta + 20)
            return;

        var restoredHeight = (ushort)(currentHeight - delta);
        var bgNode = addon->WindowNode->Component != null
            ? addon->WindowNode->Component->UldManager.SearchNodeById(2)
            : null;
        var insertNode = addon->GetNodeById(2);

        SetTooltipHeight(addon, bgNode, insertNode, restoredHeight);
    }

    private void HideNativeNode()
    {
        if (IsNodeValid())
            artworkNode!.IsVisible = false;
    }

    private void DisposeNativeNode()
    {
        loadedArtworkIconId = 0;
        attachedAddonPtr = nint.Zero;

        if (IsNodeValid())
        {
            artworkNode!.Dispose();
        }

        artworkNode = null;
    }
}
