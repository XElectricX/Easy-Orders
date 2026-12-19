using System;
using System.Collections.Generic;
using Brutal.Numerics;
using Torpedia;
using Torpedia.Rendering;
using Torpedia.Ui;
using Torpedia.Util;

namespace EasyOrders;

/// <summary>
/// Finds every eligible target currently visible inside the camera viewport and NOT inside
/// the fog of war, and queues the corresponding Torpedia task — matching Torpedia's own
/// AreaOrder.QueueHarvest, AreaOrder.QueueSalvage, and AreaOrder.QueueStow rules byte-for-byte.
/// </summary>
public static class VisibleOrderQueuer
{
    // Matches Torpedia.AreaOrder.EdgeEpsilon so collider bounds at the exact edge behave consistently.
    private const float EdgeEpsilon = 0.001f;

    /// <summary>
    /// Queues all visible, non-fog-of-war targets for the requested <paramref name="kind"/>.
    /// </summary>
    public static int QueueAllVisible(EasyOrderKind kind, bool showToast, out string? skipReason)
    {
        // Guard against invoking outside active submarine gameplay (Main Menu, World Map, Grid Base Editor, etc.).
        if (!TryGetScreenWorldBounds(out floatRect screenBounds, out skipReason))
            return 0;

        int queuedCount = kind switch
        {
            EasyOrderKind.Harvest => QueueVisibleHarvest(screenBounds),
            EasyOrderKind.Salvage => QueueVisibleSalvage(screenBounds),
            EasyOrderKind.Stow => QueueVisibleStow(screenBounds),
            _ => 0,
        };

        if (showToast)
            ShowQueuedToast(kind, queuedCount);

        skipReason = null;
        return queuedCount;
    }

    public static string GetTargetLabel(EasyOrderKind kind, int count) => kind switch
    {
        EasyOrderKind.Harvest => count == 1 ? "harvestable target" : "harvestable targets",
        EasyOrderKind.Salvage => count == 1 ? "salvageable target" : "salvageable targets",
        EasyOrderKind.Stow => count == 1 ? "stowable item" : "stowable items",
        _ => count == 1 ? "target" : "targets",
    };

    /// <summary>
    /// Matches Torpedia.AreaOrder.QueueHarvest -> CoversHarvest(ResourceSource / Creature).
    /// </summary>
    private static int QueueVisibleHarvest(floatRect screenBounds)
    {
        int queuedCount = 0;

        // 1. Natural terrain harvestables (ore veins, kelp, tar seeps, resource nodes, etc.).
        List<ResourceSource>? features = TerrainManager.Features;
        if (features != null)
        {
            for (int i = 0; i < features.Count; i++)
            {
                ResourceSource? feature = features[i];
                if (feature is null || !CanHarvestFeature(feature, screenBounds))
                    continue;

                HarvestTask.Create(feature, null!);
                queuedCount++;
            }
        }

        // 2. Dead harvestable creature corpses.
        List<Creature>? corpses = Creature.Corpses;
        if (corpses != null)
        {
            for (int i = 0; i < corpses.Count; i++)
            {
                Creature? corpse = corpses[i];
                if (corpse is null || !CanHarvestCorpse(corpse, screenBounds))
                    continue;

                HarvestTask.Create(corpse, null!);
                queuedCount++;
            }
        }

        return queuedCount;
    }

    /// <summary>
    /// Matches Torpedia.AreaOrder.QueueSalvage -> CoversSalvage(Structure / Pile).
    /// Note: Structure.CanSalvage already requires IsWrecked == true, Task == null, !IsDestroyed,
    /// and excludes Blueprints, so intact player submarine structures are never targeted.
    /// </summary>
    private static int QueueVisibleSalvage(floatRect screenBounds)
    {
        int queuedCount = 0;

        // 1. Wrecked salvageable structures.
        if (Structures.DensePool != null)
        {
            using var structures = Structures.DensePool.AsPooledSpan();
            var span = structures.Collection;
            for (int i = 0; i < structures.Count; i++)
            {
                Structure? structure = span[i];
                if (structure is null || !CanSalvageStructure(structure, screenBounds))
                    continue;

                SalvageTask.Create(structure, null!);
                queuedCount++;
            }
        }

        // 2. Unstored salvageable Pile items.
        if (Items.DensePool != null)
        {
            using var items = Items.DensePool.AsPooledSpan();
            var span = items.Collection;
            for (int i = 0; i < items.Count; i++)
            {
                if (span[i] is not Pile pile || !CanSalvagePile(pile, screenBounds))
                    continue;

                SalvageTask.Create(pile, null!);
                queuedCount++;
            }
        }

        return queuedCount;
    }

    /// <summary>
    /// Matches Torpedia.AreaOrder.QueueStow -> CoversStow(Item).
    /// </summary>
    private static int QueueVisibleStow(floatRect screenBounds)
    {
        int queuedCount = 0;

        if (Items.DensePool != null)
        {
            using var items = Items.DensePool.AsPooledSpan();
            var span = items.Collection;
            for (int i = 0; i < items.Count; i++)
            {
                Item? item = span[i];
                if (item is null || !CanStowItem(item, screenBounds))
                    continue;

                StowTask.Create(item, null!, null!, null!);
                queuedCount++;
            }
        }

        return queuedCount;
    }

    private static bool CanHarvestFeature(ResourceSource feature, floatRect screenBounds)
    {
        return !feature.IsDestroying &&
               feature.Task == null &&
               !feature.IsInFogOfWar() &&
               IsColliderOrOriginVisible(feature, screenBounds);
    }

    private static bool CanHarvestCorpse(Creature corpse, floatRect screenBounds)
    {
        return !corpse.IsDestroying &&
               corpse.IsDead &&
               corpse.HarvestResourceDef != null &&
               corpse.Task == null &&
               !corpse.IsInFogOfWar() &&
               IsColliderOrOriginVisible(corpse, screenBounds);
    }

    private static bool CanSalvageStructure(Structure structure, floatRect screenBounds)
    {
        if (!structure.CanSalvage)
            return false;

        GridBase? parent = structure.Parent;
        if (parent is null || structure.IsInFogOfWar())
            return false;

        List<Grid2>? cells = structure.GridBounds?.CachedGrids;
        if (cells == null)
            return false;

        for (int i = 0; i < cells.Count; i++)
        {
            Grid2 cell = cells[i];
            LocalGridCoord coord = new LocalGridCoord(in cell);
            WorldPosition worldPos = parent.AsWorldPosition(in coord);
            if (ContainsPoint(screenBounds, worldPos))
                return true;
        }

        return false;
    }

    private static bool CanSalvagePile(Pile pile, floatRect screenBounds)
    {
        return pile.CanSalvage &&
               !IsLive(pile.StoredParent) &&
               !pile.IsInFogOfWar() &&
               ContainsPoint(screenBounds, pile.WorldPosition);
    }

    private static bool CanStowItem(Item item, floatRect screenBounds)
    {
        if (item is Pile)
            return false;

        if (!item.Stowable)
            return false;

        if (item.ItemDef == null || item.ItemDef.TooHeavyToCarry)
            return false;

        if (item.IsDestroying || item.Task != null)
            return false;

        if (IsLive(item.StoredParent))
            return false;

        if (item.IsInFogOfWar())
            return false;

        return ContainsPoint(screenBounds, item.WorldPosition);
    }

    // Mirrors Torpedia's GameBase implicit bool operator: true if non-null and not destroying.
    private static bool IsLive(GameBase? obj) => obj is not null && !obj.IsDestroying;

    /// <summary>
    /// Returns true if the active gameplay camera is ready and computes its exact world-space rectangle.
    /// </summary>
    private static bool TryGetScreenWorldBounds(out floatRect bounds, out string? skipReason)
    {
        bounds = default;

        if (GameManager.PlayerGridBase is null)
        {
            skipReason = "no active game world loaded";
            return false;
        }

        if (WorldMapScreen.ShowWorldMap)
        {
            skipReason = "world map is open";
            return false;
        }

        if (GameManager.ShowGridBaseEditor)
        {
            skipReason = "grid base editor is open";
            return false;
        }

        if (GameManager.GameState != GameState.Running && GameManager.GameState != GameState.Paused)
        {
            skipReason = $"game state is {GameManager.GameState}";
            return false;
        }

        Camera2D? camera = CameraController.MainCamera;
        if (camera == null)
        {
            skipReason = "main camera is unavailable";
            return false;
        }

        if (!CameraController.ScreenHasArea)
        {
            skipReason = "screen has zero area (minimized)";
            return false;
        }

        try
        {
            bounds = camera.GetScreenWorldBounds();
        }
        catch (Exception ex)
        {
            skipReason = $"failed reading camera bounds ({ex.Message})";
            return false;
        }

        skipReason = null;
        return true;
    }

    /// <summary>
    /// Checks whether any non-trigger collider on the entity overlaps the camera viewport rectangle
    /// (accounting for scale and rotation, matching Torpedia.AreaOrder.Touches).
    /// Falls back to checking the entity's WorldPosition point if no non-trigger collider overlapped.
    /// </summary>
    private static bool IsColliderOrOriginVisible(Thing thing, floatRect screenBounds)
    {
        WorldPosition worldPos = thing.WorldPosition;
        ReadOnlySpan<ColliderData> colliders = thing.Colliders;
        float2 scale = thing.Transform.LocalScale;
        float rotation = thing.Transform.Rotation;
        float absCos = Math.Abs(MathF.Cos(rotation));
        float absSin = Math.Abs(MathF.Sin(rotation));

        for (int i = 0; i < colliders.Length; i++)
        {
            ColliderData? col = colliders[i];
            if (col == null || col.IsTrigger)
                continue;

            float2 scaledCentre = new float2(col.Centre.X * scale.X, col.Centre.Y * scale.Y);
            float2 rotatedCentre = RocketMath.Rotate(scaledCentre, rotation);

            float scaledHalfX = Math.Abs(col.HalfExtents.X * scale.X);
            float scaledHalfY = Math.Abs(col.HalfExtents.Y * scale.Y);

            float extX = Math.Max(0f, absCos * scaledHalfX + absSin * scaledHalfY - EdgeEpsilon);
            float extY = Math.Max(0f, absSin * scaledHalfX + absCos * scaledHalfY - EdgeEpsilon);

            float minX = worldPos.X + rotatedCentre.X - extX;
            float maxX = worldPos.X + rotatedCentre.X + extX;
            float minY = worldPos.Y + rotatedCentre.Y - extY;
            float maxY = worldPos.Y + rotatedCentre.Y + extY;

            if (Overlaps(screenBounds, minX, minY, maxX, maxY))
                return true;
        }

        return ContainsPoint(screenBounds, worldPos);
    }

    private static bool ContainsPoint(floatRect rect, WorldPosition pos)
    {
        return pos.X >= rect.Min.X &&
               pos.X <= rect.Max.X &&
               pos.Y >= rect.Min.Y &&
               pos.Y <= rect.Max.Y;
    }

    private static bool Overlaps(floatRect rect, float minX, float minY, float maxX, float maxY)
    {
        return rect.Min.X <= maxX &&
               rect.Max.X >= minX &&
               rect.Min.Y <= maxY &&
               rect.Max.Y >= minY;
    }

    private static void ShowQueuedToast(EasyOrderKind kind, int queuedCount)
    {
        try
        {
            string label = GetTargetLabel(kind, queuedCount);
            string body = queuedCount == 0
                ? $"No visible {label} found."
                : $"Queued {queuedCount} {label}.";

            ToastLevel level = queuedCount > 0 ? ToastLevel.Success : ToastLevel.Info;
            Toasts.ShowText(level, $"Easy Orders ({kind})".AsSpan(), body.AsSpan(), ToastTime.For(2.5f), default);
        }
        catch (Exception ex)
        {
            EasyOrdersMod.SharedLog?.Debug($"Could not show toast notification: {ex.Message}");
        }
    }
}
