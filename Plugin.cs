using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using KamiToolKit;
using MountPreview.Services;
using MountPreview.Windows;

namespace MountPreview;

public sealed class Plugin : IAsyncDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const string CommandName = "/mountpreview";

    public Configuration Configuration { get; private set; } = null!;
    public MountDetector MountDetector { get; private set; } = null!;
    public TooltipArtworkController ArtworkController { get; private set; } = null!;
    public TooltipIconController IconController { get; private set; } = null!;
    public InventoryLootIconController InventoryLootIconController { get; private set; } = null!;
    public TooltipDetector TooltipDetector { get; private set; } = null!;

    public readonly WindowSystem WindowSystem = new("MountPreview");
    private ConfigWindow? configWindow;
    private bool isLoaded;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        await KamiToolKitLibrary.InitializeAsync(PluginInterface, "MountPreview");

        MountDetector = new MountDetector(DataManager, TextureProvider);
        ArtworkController = new TooltipArtworkController(Configuration, TextureProvider, Framework, AddonLifecycle, Log);
        IconController = new TooltipIconController(Configuration, Log);
        InventoryLootIconController = new InventoryLootIconController(Configuration, MountDetector, GameGui, Framework);
        TooltipDetector = new TooltipDetector(AddonLifecycle, GameGui, MountDetector, ArtworkController, IconController, Log);

        configWindow = new ConfigWindow(this);
        WindowSystem.AddWindow(configWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open MountPreview configuration window.",
        });

        PluginInterface.UiBuilder.Draw += OnDraw;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUi;

        isLoaded = true;
        Log.Information("MountPreview loaded.");
    }

    public async ValueTask DisposeAsync()
    {
        if (isLoaded)
        {
            PluginInterface.UiBuilder.Draw -= OnDraw;
            PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
            PluginInterface.UiBuilder.OpenMainUi -= ToggleConfigUi;

            WindowSystem.RemoveAllWindows();
            configWindow?.Dispose();
            configWindow = null;

            CommandManager.RemoveHandler(CommandName);

            await Framework.RunOnTick(() =>
            {
                TooltipDetector.Dispose();
                InventoryLootIconController.Dispose();
                IconController.Dispose();
                ArtworkController.Dispose();
            });
        }

        await KamiToolKitLibrary.DisposeAsync();
    }

    private void OnDraw()
    {
        WindowSystem.Draw();
        ArtworkController.DrawFallbackOverlay();
    }

    private void OnCommand(string command, string args)
    {
        ToggleConfigUi();
    }

    public void ToggleConfigUi() => configWindow?.Toggle();
}
