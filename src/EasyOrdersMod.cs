using Torpedia.ModLoader;

namespace EasyOrders;

/// <summary>
/// Which area-order type Easy Orders is operating on.
/// </summary>
public enum EasyOrderKind
{
    Harvest,
    Salvage,
    Stow,
}

/// <summary>
/// Main entrypoint for the "Easy Orders" Torpedia mod.
///
/// Inheriting from <see cref="TorpediaMod"/> lets Torpedo Loader automatically:
///   1. Discover this class when loading Assemblies\EasyOrders.dll.
///   2. Apply all [HarmonyPatch] classes in this assembly (see OrderTriggerPatches.cs).
///   3. Call <see cref="OnLoad"/> during boot and <see cref="OnGameLoaded"/> when GameBoot finishes.
/// </summary>
public sealed class EasyOrdersMod : TorpediaMod
{
    /// <summary>Shared logger instance used by static Harmony patch methods and helper classes.</summary>
    internal static ModLogger? SharedLog { get; private set; }

    /// <summary>Active configuration loaded from <c>EasyOrders.ini</c> inside the mod folder.</summary>
    public static EasyOrdersConfig Config { get; private set; } = new();

    private static string _configPath = string.Empty;

    protected override void OnLoad()
    {
        SharedLog = Log;
        _configPath = Mod.GetPath(EasyOrdersConfig.FileName);
        ReloadConfig();

        // Register optional \ console commands for manual triggering or live config reload.
        Context.RegisterConsoleCommand(
            commandName: "easyharvest",
            description: "Queue all visible (non-fog-of-war) harvestable entities on screen",
            callback: () => RunManualCommand(EasyOrderKind.Harvest, "easyharvest"));

        Context.RegisterConsoleCommand(
            commandName: "easysalvage",
            description: "Queue all visible (non-fog-of-war) salvageable structures and piles on screen",
            callback: () => RunManualCommand(EasyOrderKind.Salvage, "easysalvage"));

        Context.RegisterConsoleCommand(
            commandName: "easystow",
            description: "Queue all visible (non-fog-of-war) stowable items on screen",
            callback: () => RunManualCommand(EasyOrderKind.Stow, "easystow"));

        Context.RegisterConsoleCommand(
            commandName: "easyorders_reload",
            description: "Reload EasyOrders.ini without restarting the game",
            callback: ReloadConfig);
    }

    public override void OnGameLoaded()
    {
        Log.Info($"{Mod.Name} v{Mod.Version} ready.");
    }

    private static void ReloadConfig()
    {
        if (string.IsNullOrEmpty(_configPath))
            return;

        Config = EasyOrdersConfig.LoadOrCreate(_configPath, SharedLog);
        SharedLog?.Info(
            $"Config loaded ({EasyOrdersConfig.FileName}): " +
            $"Harvest={Config.EnableHarvest}, Salvage={Config.EnableSalvage}, Stow={Config.EnableStow}, Toasts={Config.ShowToasts}");
    }

    private static void RunManualCommand(EasyOrderKind kind, string commandName)
    {
        if (!Config.IsOrderEnabled(kind))
        {
            SharedLog?.Warning($"{commandName} skipped: {kind} is disabled in {EasyOrdersConfig.FileName}.");
            return;
        }

        int queued = VisibleOrderQueuer.QueueAllVisible(kind, Config.ShowToasts, out string? skipReason);
        if (skipReason != null)
            SharedLog?.Warning($"{commandName} skipped: {skipReason}");
        else
            SharedLog?.Info($"{commandName} queued {queued} {VisibleOrderQueuer.GetTargetLabel(kind, queued)}.");
    }
}
