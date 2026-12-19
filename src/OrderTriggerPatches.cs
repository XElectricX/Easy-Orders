using System;
using System.Diagnostics;
using Brutal.ImGuiApi;
using HarmonyLib;
using Torpedia;
using Torpedia.InputSystem;
using Torpedia.Ui;

namespace EasyOrders;

/// <summary>
/// Harmony patches that detect BOTH:
///   1. Double-clicking the Harvest, Salvage, or Stow toolbar button (TopBarUi.OrderKey).
///   2. Double-pressing the Harvest, Salvage, or Stow keybind (ShipEditor.OnPressedButton*).
///
/// How the game normally handles these orders:
///   - TopBarUi.OrderKey(...) draws each toolbar button using ImGui.InvisibleButton (with doubleClicks = false)
///     and returns `true` when clicked, which causes TopBarUi.Draw -> TopBarUi.Act(TopBarKey.*) to call
///     the matching ShipEditor.OnPressedButton*() method.
///   - Pressing a keybind calls ShipEditor.OnPressedButton*() directly.
///
/// Instead of duplicating timing code three times, each order kind shares a single <see cref="OrderTracker"/>
/// instance with its own independent button and keybind timestamps.
/// When an order is disabled in EasyOrders.ini, its tracker does nothing and vanilla runs untouched.
/// </summary>
internal static class OrderTriggerPatches
{
    // Minimum and maximum allowed double-click/double-tap windows in seconds.
    // Prefers ImGui's configured MouseDoubleClickTime (default 0.30s) clamped into a comfortable range.
    private const double MinDoubleClickSeconds = 0.30;
    private const double MaxDoubleClickSeconds = 0.50;
    private const double DefaultDoubleClickSeconds = 0.35;

    // How long to ignore the trailing mouse-up click after a native ImGui double-click fires on mouse-down.
    private const double SwallowReleaseSeconds = 0.60;

    /// <summary>
    /// Stores independent click/key timestamps and identifiers for one supported order type.
    /// </summary>
    private sealed class OrderTracker
    {
        public EasyOrderKind Kind { get; }
        public EditorMode Mode { get; }
        public TopBarKey BarKey { get; }
        private readonly Func<Binding?> _hotkeyAccessor;

        public long LastButtonClickTicks;
        public long LastKeyPressTicks;
        public long SwallowReleaseUntilTicks;

        public OrderTracker(EasyOrderKind kind, EditorMode mode, TopBarKey barKey, Func<Binding?> hotkeyAccessor)
        {
            Kind = kind;
            Mode = mode;
            BarKey = barKey;
            _hotkeyAccessor = hotkeyAccessor;
        }

        public bool IsEnabled => EasyOrdersMod.Config.IsOrderEnabled(Kind);
        public bool MatchesHotkey(Binding? hotkey) => hotkey != null && ReferenceEquals(hotkey, _hotkeyAccessor());
    }

    private static readonly OrderTracker HarvestTracker = new(
        EasyOrderKind.Harvest, EditorMode.Harvest, TopBarKey.Harvest, () => Controls.HarvestCursor);

    private static readonly OrderTracker SalvageTracker = new(
        EasyOrderKind.Salvage, EditorMode.Salvage, TopBarKey.Salvage, () => Controls.SalvageCursor);

    private static readonly OrderTracker StowTracker = new(
        EasyOrderKind.Stow, EditorMode.Stow, TopBarKey.Stow, () => Controls.StowCursor);

    private static readonly OrderTracker[] AllTrackers =
    {
        HarvestTracker,
        SalvageTracker,
        StowTracker,
    };

    // Tracks which TopBarKey click is currently executing inside TopBarUi.Act(...) so keybind Prefixes
    // know not to mistake a toolbar button click for a keyboard keybind press.
    private static TopBarKey _activeTopBarKey = TopBarKey.None;

    private static OrderTracker? FindByHotkey(Binding? hotkey)
    {
        if (hotkey == null)
            return null;

        for (int i = 0; i < AllTrackers.Length; i++)
        {
            if (AllTrackers[i].MatchesHotkey(hotkey))
                return AllTrackers[i];
        }
        return null;
    }

    /// <summary>
    /// Detects double-clicking on the Harvest, Salvage, or Stow toolbar buttons right after ImGui draws them.
    /// Uses string-based type targeting because TopBarUi.OrderKey is private static.
    /// </summary>
    [HarmonyPatch("Torpedia.Ui.TopBarUi", "OrderKey")]
    internal static class TopBarOrderKeyPatch
    {
        private static void Postfix(Binding hotkey, ref bool __result)
        {
            OrderTracker? tracker = FindByHotkey(hotkey);
            if (tracker == null || !tracker.IsEnabled)
                return;

            long now = Stopwatch.GetTimestamp();

            // Path A: Native ImGui double-click (fires immediately on mouse-down of the second click).
            // AllowWhenBlockedByActiveItem is needed because InvisibleButton holds ActiveId during the click.
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) &&
                ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                tracker.LastButtonClickTicks = 0;
                tracker.SwallowReleaseUntilTicks = now + (long)(SwallowReleaseSeconds * Stopwatch.Frequency);
                __result = false;

                ShipEditor? editor = ShipEditor.Instance;
                if (editor != null)
                    HandleDoubleTrigger(tracker, editor, source: "button double-click (ImGui)");
                return;
            }

            if (!__result)
                return;

            // Suppress the matching mouse-up click after Path A already triggered on mouse-down.
            if (tracker.SwallowReleaseUntilTicks != 0)
            {
                long swallowUntil = tracker.SwallowReleaseUntilTicks;
                tracker.SwallowReleaseUntilTicks = 0;
                if (now <= swallowUntil)
                {
                    __result = false;
                    return;
                }
            }

            // Path B: Fallback click-timing window for slightly slower double-clicks (0.30s–0.50s)
            // or non-mouse button activations that don't set ImGui.IsMouseDoubleClicked.
            long windowTicks = (long)(GetDoubleClickWindowSeconds() * Stopwatch.Frequency);
            if (IsWithinWindow(now, tracker.LastButtonClickTicks, windowTicks))
            {
                tracker.LastButtonClickTicks = 0;
                __result = false;

                ShipEditor? editor = ShipEditor.Instance;
                if (editor != null)
                    HandleDoubleTrigger(tracker, editor, source: "button double-click");
                return;
            }

            tracker.LastButtonClickTicks = now;
        }
    }

    /// <summary>
    /// Tracks which TopBarUi button click is currently invoking ShipEditor.OnPressedButton*().
    /// </summary>
    [HarmonyPatch("Torpedia.Ui.TopBarUi", "Act")]
    internal static class TopBarActPatch
    {
        private static void Prefix(TopBarKey key)
        {
            _activeTopBarKey = key;
        }

        // A Finalizer always runs even if an exception occurs inside the original method,
        // guaranteeing _activeTopBarKey can never get stuck on an order key.
        private static void Finalizer()
        {
            _activeTopBarKey = TopBarKey.None;
        }
    }

    [HarmonyPatch(typeof(ShipEditor), nameof(ShipEditor.OnPressedButtonHarvest))]
    internal static class OnPressedButtonHarvestPatch
    {
        private static bool Prefix(ShipEditor __instance) => HandleKeybindPress(HarvestTracker, __instance);
    }

    [HarmonyPatch(typeof(ShipEditor), nameof(ShipEditor.OnPressedButtonSalvage))]
    internal static class OnPressedButtonSalvagePatch
    {
        private static bool Prefix(ShipEditor __instance) => HandleKeybindPress(SalvageTracker, __instance);
    }

    [HarmonyPatch(typeof(ShipEditor), nameof(ShipEditor.OnPressedButtonStow))]
    internal static class OnPressedButtonStowPatch
    {
        private static bool Prefix(ShipEditor __instance) => HandleKeybindPress(StowTracker, __instance);
    }

    /// <summary>
    /// Shared keybind Prefix handler. Returns `false` to skip vanilla ToggleDragMode when double-pressed,
    /// or `true` to let vanilla run normally.
    /// </summary>
    private static bool HandleKeybindPress(OrderTracker tracker, ShipEditor editor)
    {
        // Toolbar button clicks are already handled by TopBarOrderKeyPatch above.
        if (_activeTopBarKey == tracker.BarKey)
            return true;

        // If disabled in EasyOrders.ini, behave 100% like vanilla.
        if (!tracker.IsEnabled)
            return true;

        long now = Stopwatch.GetTimestamp();
        long windowTicks = (long)(GetDoubleClickWindowSeconds() * Stopwatch.Frequency);

        if (IsWithinWindow(now, tracker.LastKeyPressTicks, windowTicks))
        {
            // Reset timestamp so a rapid triple-press doesn't immediately trigger a second time.
            tracker.LastKeyPressTicks = 0;
            HandleDoubleTrigger(tracker, editor, source: "keybind double-press");
            return false;
        }

        tracker.LastKeyPressTicks = now;
        return true;
    }

    /// <summary>
    /// Exits the order's cursor mode cleanly and queues all visible, non-fog-of-war targets for that order.
    /// </summary>
    private static void HandleDoubleTrigger(OrderTracker tracker, ShipEditor editor, string source)
    {
        int queued = VisibleOrderQueuer.QueueAllVisible(
            tracker.Kind,
            EasyOrdersMod.Config.ShowToasts,
            out string? skipReason);

        // Return to the normal pointer cursor whether the player started with this order cursor OFF or ON.
        try
        {
            if (editor.EditorMode == tracker.Mode)
            {
                editor.EditorMode = EditorMode.None;
                editor.SetCursor();
            }
        }
        catch (Exception ex)
        {
            EasyOrdersMod.SharedLog?.Warning($"Failed resetting cursor after {tracker.Kind} {source}: {ex.Message}");
        }

        if (skipReason != null)
        {
            EasyOrdersMod.SharedLog?.Warning($"{tracker.Kind} skipped ({source}): {skipReason}");
        }
        else
        {
            string label = VisibleOrderQueuer.GetTargetLabel(tracker.Kind, queued);
            EasyOrdersMod.SharedLog?.Info($"{tracker.Kind} triggered by {source}: queued {queued} {label}.");
        }
    }

    private static bool IsWithinWindow(long nowTicks, long previousTicks, long windowTicks)
    {
        return previousTicks != 0 && (nowTicks - previousTicks) <= windowTicks;
    }

    private static double GetDoubleClickWindowSeconds()
    {
        try
        {
            float ioTime = ImGui.GetIO().MouseDoubleClickTime;
            if (ioTime > 0f)
                return Math.Clamp(ioTime, MinDoubleClickSeconds, MaxDoubleClickSeconds);
        }
        catch
        {
            // Fall back to default if ImGui context is unavailable (e.g. during headless tests).
        }

        return DefaultDoubleClickSeconds;
    }
}
