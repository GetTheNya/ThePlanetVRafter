using System;
using System.Collections.Generic;
using SpaceCraft;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using HarmonyLib;

namespace ThePlanetVRafter.UI
{
    public readonly struct IngredientCount
    {
        public readonly Group Group;
        public readonly int Required;
        public readonly int Owned;
        public bool IsSatisfied => Owned >= Required;

        public IngredientCount(Group group, int required, int owned)
        {
            Group = group;
            Required = required;
            Owned = owned;
        }
    }

    /// <summary>
    /// Persistent store and domain helper for the 2-level VR Build Wheel:
    /// - Inner ring: pinned favorites (max 6, never overwritten by MRU)
    /// - Outer ring: recently constructed MRU items (max 6 visible, raw history kept up to 12)
    /// </summary>
    public static class VRBuildWheelStore
    {
        public const int MaxPinnedSlots = 6;
        public const int MaxMruSlots = 6;
        private const int MaxStoredMru = 12;

        private static bool s_Loaded;
        private static readonly List<string> s_PinnedIds = new List<string>(MaxPinnedSlots);
        private static readonly List<string> s_RecentIds = new List<string>(MaxStoredMru);
        private static readonly Dictionary<Group, int> s_RequiredCounts = new Dictionary<Group, int>(8);

        private static JsonableGameState? GetCurrentGameSettings() =>
            Managers.GetManager<GameSettingsHandler>()?.GetCurrentGameSettings();

        private static readonly AccessTools.FieldRef<PlayerBuilder, ConstructibleGhost>? s_BuilderGhostRef = BindGhostRef();

        private static AccessTools.FieldRef<PlayerBuilder, ConstructibleGhost>? BindGhostRef()
        {
            try { return AccessTools.FieldRefAccess<PlayerBuilder, ConstructibleGhost>("_ghost"); }
            catch { return null; }
        }

        private static void EnsureLoaded()
        {
            if (s_Loaded)
                return;

            s_Loaded = true;
            ParseIds(VRConfig.BuildWheelPinnedIds?.Value, s_PinnedIds, MaxPinnedSlots);
            ParseIds(VRConfig.BuildWheelRecentIds?.Value, s_RecentIds, MaxStoredMru);
        }

        private static void ParseIds(string? raw, List<string> target, int maxCount)
        {
            target.Clear();
            if (string.IsNullOrWhiteSpace(raw))
                return;

            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length && target.Count < maxCount; i++)
            {
                string id = parts[i].Trim();
                if (id.Length > 0 && !ContainsOrdinal(target, id))
                {
                    target.Add(id);
                }
            }
        }

        private static bool ContainsOrdinal(List<string> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], id, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static void SavePinned()
        {
            if (VRConfig.BuildWheelPinnedIds != null)
            {
                VRConfig.BuildWheelPinnedIds.Value = string.Join(",", s_PinnedIds);
            }
        }

        private static void SaveRecent()
        {
            if (VRConfig.BuildWheelRecentIds != null)
            {
                VRConfig.BuildWheelRecentIds.Value = string.Join(",", s_RecentIds);
            }
        }

        public static bool IsPinned(string? groupId)
        {
            if (string.IsNullOrEmpty(groupId))
                return false;

            EnsureLoaded();
            return ContainsOrdinal(s_PinnedIds, groupId!);
        }

        public static bool TryTogglePin(string? groupId, out bool isNowPinned, out bool isFull)
        {
            isNowPinned = false;
            isFull = false;

            if (string.IsNullOrEmpty(groupId))
                return false;

            EnsureLoaded();
            string id = groupId!;

            for (int i = 0; i < s_PinnedIds.Count; i++)
            {
                if (string.Equals(s_PinnedIds[i], id, StringComparison.Ordinal))
                {
                    s_PinnedIds.RemoveAt(i);
                    SavePinned();
                    isNowPinned = false;
                    return true;
                }
            }

            if (s_PinnedIds.Count >= MaxPinnedSlots)
            {
                isNowPinned = false;
                isFull = true;
                return false;
            }

            s_PinnedIds.Add(id);
            SavePinned();
            isNowPinned = true;
            return true;
        }

        public static void RecordBuilt(string? groupId)
        {
            if (string.IsNullOrEmpty(groupId))
                return;

            EnsureLoaded();
            string id = groupId!;

            if (s_RecentIds.Count > 0 && string.Equals(s_RecentIds[0], id, StringComparison.Ordinal))
                return;

            for (int i = s_RecentIds.Count - 1; i >= 0; i--)
            {
                if (string.Equals(s_RecentIds[i], id, StringComparison.Ordinal))
                {
                    s_RecentIds.RemoveAt(i);
                }
            }

            s_RecentIds.Insert(0, id);
            if (s_RecentIds.Count > MaxStoredMru)
            {
                s_RecentIds.RemoveRange(MaxStoredMru, s_RecentIds.Count - MaxStoredMru);
            }

            SaveRecent();
        }

        public static void FillVisiblePinned(List<GroupConstructible> buffer)
        {
            EnsureLoaded();
            buffer.Clear();

            bool everythingUnlocked = GetEverythingUnlocked();
            for (int i = 0; i < s_PinnedIds.Count && buffer.Count < MaxPinnedSlots; i++)
            {
                var gc = ResolveAvailableConstructible(s_PinnedIds[i], everythingUnlocked);
                if (gc != null)
                {
                    buffer.Add(gc);
                }
            }
        }

        public static void FillVisibleRecent(List<GroupConstructible> buffer)
        {
            EnsureLoaded();
            buffer.Clear();

            bool everythingUnlocked = GetEverythingUnlocked();
            for (int i = 0; i < s_RecentIds.Count && buffer.Count < MaxMruSlots; i++)
            {
                string id = s_RecentIds[i];
                // Keep pinned favorites exclusive to the inner ring without losing raw MRU history
                if (ContainsOrdinal(s_PinnedIds, id))
                    continue;

                var gc = ResolveAvailableConstructible(id, everythingUnlocked);
                if (gc != null)
                {
                    buffer.Add(gc);
                }
            }
        }

        public static bool HasBuildChipOrFreeCraft(PlayerMainController? player, out bool freeCraft)
        {
            freeCraft = false;
            var settings = GetCurrentGameSettings();
            if (settings != null && settings.GetFreeCraft())
            {
                freeCraft = true;
                return true;
            }

            var multitool = player != null ? player.GetMultitool() : null;
            return multitool != null && multitool.HasEnabledState(DataConfig.MultiToolState.Build);
        }

        public static void SnapshotInventoryCounts(PlayerMainController? player, Dictionary<Group, int> target)
        {
            target.Clear();
            var ownedObjects = player?.GetPlayerBackpack()?.GetInventory()?.GetInsideWorldObjects();
            if (ownedObjects == null)
                return;

            for (int i = 0; i < ownedObjects.Count; i++)
            {
                var wo = ownedObjects[i];
                if (wo == null) continue;
                var g = wo.GetGroup();
                if (g == null) continue;
                target.TryGetValue(g, out int count);
                target[g] = count + 1;
            }
        }

        public static bool CanConstructFromSnapshot(GroupConstructible? group, bool freeCraft, Dictionary<Group, int> ownedCounts)
        {
            if (group == null)
                return false;

            if (freeCraft)
                return true;

            var ingredients = group.GetRecipe()?.GetIngredientsGroupInRecipe();
            if (ingredients == null)
                return false;

            s_RequiredCounts.Clear();
            for (int i = 0; i < ingredients.Count; i++)
            {
                var ing = ingredients[i];
                if (ing == null) continue;
                s_RequiredCounts.TryGetValue(ing, out int needed);
                needed++;
                s_RequiredCounts[ing] = needed;

                ownedCounts.TryGetValue(ing, out int have);
                if (have < needed)
                    return false;
            }

            return true;
        }

        public static bool CanConstruct(PlayerMainController? player, GroupConstructible? group, out bool freeCraft)
        {
            freeCraft = false;
            if (player == null || group == null)
                return false;

            var settings = GetCurrentGameSettings();
            if (settings != null && settings.GetFreeCraft())
            {
                freeCraft = true;
                return true;
            }

            var recipe = group.GetRecipe();
            if (recipe == null)
                return false;

            var ingredients = recipe.GetIngredientsGroupInRecipe();
            var inventory = player.GetPlayerBackpack()?.GetInventory();
            return inventory != null && inventory.ContainsItems(ingredients);
        }

        public static bool TryStartBuilding(GroupConstructible? group)
        {
            var player = VRGameContext.GetActivePlayer();
            if (player == null || group == null)
                return false;

            if (!HasBuildChipOrFreeCraft(player, out _))
            {
                Managers.GetManager<BaseHudHandler>()?.DisplayCursorText("UI_warn_no_constr_chip", 2f, "", "", false);
                return false;
            }

            if (!CanConstruct(player, group, out _))
                return false;

            var builder = player.GetPlayerBuilder();
            if (builder == null)
                return false;

            // Vanilla SetNewGhost refuses to replace an active ghost, so cancel it only after verifying resources
            if (builder.GetIsGhostExisting())
            {
                builder.InputOnCancelAction();
                if (s_BuilderGhostRef != null)
                {
                    s_BuilderGhostRef(builder) = null!;
                }
            }

            var multitool = player.GetMultitool();
            if (multitool != null)
            {
                multitool.SetState(DataConfig.MultiToolState.Null);
                multitool.SetState(DataConfig.MultiToolState.Build);
            }

            return builder.SetNewGhost(group, null);
        }

        public static void FillIngredientCounts(
            GroupConstructible? group,
            Dictionary<Group, int> ownedCounts,
            List<IngredientCount> buffer)
        {
            buffer.Clear();
            if (group == null)
                return;

            var ingredients = group.GetRecipe()?.GetIngredientsGroupInRecipe();
            if (ingredients == null || ingredients.Count == 0)
                return;

            for (int i = 0; i < ingredients.Count; i++)
            {
                Group ing = ingredients[i];
                if (ing == null)
                    continue;

                bool alreadyAdded = false;
                for (int j = 0; j < buffer.Count; j++)
                {
                    if (buffer[j].Group == ing)
                    {
                        var existing = buffer[j];
                        buffer[j] = new IngredientCount(ing, existing.Required + 1, existing.Owned);
                        alreadyAdded = true;
                        break;
                    }
                }

                if (alreadyAdded)
                    continue;

                ownedCounts.TryGetValue(ing, out int owned);
                buffer.Add(new IngredientCount(ing, 1, owned));
            }
        }

        public static string GetDisplayName(GroupConstructible? group)
        {
            if (group == null)
                return string.Empty;

            string name = Readable.GetGroupName(group);
            return string.IsNullOrWhiteSpace(name) ? group.id : name;
        }

        private static bool GetEverythingUnlocked()
        {
            var settings = GetCurrentGameSettings();
            return settings != null && settings.GetEverythingUnlocked();
        }

        private static GroupConstructible? ResolveAvailableConstructible(string id, bool everythingUnlocked)
        {
            var gc = GroupsHandler.GetGroupViaId(id) as GroupConstructible;
            if (gc == null)
                return null;

            var unlocking = gc.GetUnlockingInfos();
            if (unlocking == null)
                return null;

            bool unlocked = unlocking.GetIsUnlocked(true) || everythingUnlocked || gc.GetIsGloballyUnlocked();
            if (!unlocked || !unlocking.GetIsAvailableOnCurrentPlanet())
                return null;

            return gc;
        }
    }
}