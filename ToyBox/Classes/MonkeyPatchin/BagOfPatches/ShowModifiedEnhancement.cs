using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.Items;
using Kingmaker.UI.Common;
using Kingmaker.UI.MVVM._VM.Tooltip.Bricks;
using Kingmaker.UI.MVVM._VM.Tooltip.Templates;
using ModKit;
using Owlcat.Runtime.UI.Tooltips;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/* Adds an optional "Modified Enhancement: +x" line to an item's tooltip 
 * when it has been increased by Trickster Arcana 1, a spell, etc.
 * 
 * Currently if a Belt of Dexterity +4 has been increased to +5 by the 
 * Trickster feat, the title and description still say "+4"; so it
 * is impossible to tell from an unmodified Belt of Dexterity +4 without
 * equipping it and noticing the change in the stat.
 * 
 * The new line makes the modifications clear, while still preserving
 * some of the janky feel of the Trickster feat because the item's title
 * and description still reflect what a "non-Trickster" would see.
 * 
 * The code looks for enchantments that change the primary enhancement bonus
 * of an item, so should not be triggered by adding other enchantments.
 */

namespace ToyBox.Classes.MonkeyPatchin.BagOfPatches {

    [HarmonyPatch]
    public static class ShowModifiedEnhancement {
        private static readonly Regex EnhancementRegex =
            new Regex(@"^(?<enhancementType>\S*?[^0-9\s])(?<enhancementValue>[0-9]+)$");

        private const string TricksterArcanaTier1Guid =
            "c7bb946de7454df4380c489a8350ba38";

        private static readonly HashSet<string> WeaponEnhancementTypes =
            new HashSet<string>(StringComparer.Ordinal) { "Enhancement" };

        private static readonly HashSet<string> ArmorEnhancementTypes =
            new HashSet<string>(StringComparer.Ordinal) { "ArmorEnhancementBonus" };

        // Shields can have either
        private static readonly HashSet<string> ShieldEnhancementTypes =
            new HashSet<string>(StringComparer.Ordinal) { "ArmorEnhancementBonus", "ShieldEnhancementBonus" };

        private static HashSet<string>? TricksterEnhancementTypes;

        // Given BlueprintItemEnchantment, try to parse its .name like
        // "Dexterity2" into type "Dexterity" and value "2"
        private static bool TryParseEnhancement(
            BlueprintItemEnchantment? enchantment,
            out string enhancementType, out int enhancementValue) {

            var match = EnhancementRegex.Match(enchantment?.name ?? "");

            enhancementType = match.Groups["enhancementType"].Value;
            enhancementValue = 0;

            return match.Success &&
                int.TryParse(match.Groups["enhancementValue"].Value, out enhancementValue);
        }

        // Retrieve the types of enchantments that can be upgraded
        // by the Trickster Arcane 1 feat
        private static HashSet<string>? GetTricksterEnhancementTypes() {
            if (TricksterEnhancementTypes != null)
                return TricksterEnhancementTypes;

            var tricksterEnhancementRefs =
                ResourcesLibrary.TryGetBlueprint<BlueprintFeature>(TricksterArcanaTier1Guid)
                    ?.GetComponent<TricksterArcanaBetterEnhancements>()
                    ?.EnhancementEnchantments;

            if (tricksterEnhancementRefs is null)
                return null;

            var enhancementTypes = new HashSet<string>(StringComparer.Ordinal);

            foreach (var enhancementRef in tricksterEnhancementRefs) {
                if (TryParseEnhancement(enhancementRef?.Get(), out string enhancementType, out _))
                    enhancementTypes.Add(enhancementType);
            }

            TricksterEnhancementTypes = enhancementTypes;
            return enhancementTypes;
        }

        // Given a list of BlueprintItemEnchantment, return the highest value
        // for each type in a dictionary filtered by filterTypes
        private static Dictionary<string, int> GetHighestEnhancements(
            IEnumerable<BlueprintItemEnchantment?>? enchantments,
            HashSet<string>? filterTypes) {

            var result = new Dictionary<string, int>(StringComparer.Ordinal);

            if (enchantments is null)
                return result;

            foreach (var enchantment in enchantments) {
                if (!TryParseEnhancement(enchantment, out string enhancementType, out int enhancementValue))
                    continue;

                if (filterTypes is not null && !filterTypes.Contains(enhancementType))
                    continue;

                if (!result.TryGetValue(enhancementType, out int highestValue) || enhancementValue > highestValue)
                    result[enhancementType] = enhancementValue;
            }

            return result;
        }

        // Search for enhancements that might be displayed as "+X" in an item title,
        // and which are higher for the item than its original blueprint;
        // if any are found, return the highest; else 0
        private static int GetModifiedEnhancement(ItemEntity? item) {
            if (item?.Blueprint is not BlueprintItemEquipment itemBlueprint)
                return 0;

            HashSet<string>? filterTypes;

            // Find the enchantment types that may be displayed as "+X" in the
            // item's title.
            // For Weapons, Armor, and Shields we know the exact types;
            // For everything else, we're going to use the set of enchantments
            // that can be upgraded by the Trickster Arcane 1 feat
            switch (itemBlueprint.ItemType) {
                case ItemsFilter.ItemType.Weapon:
                    filterTypes = WeaponEnhancementTypes;
                    break;

                case ItemsFilter.ItemType.Shield:
                    filterTypes = ShieldEnhancementTypes;
                    break;

                case ItemsFilter.ItemType.Armor:
                    filterTypes = ArmorEnhancementTypes;
                    break;

                case ItemsFilter.ItemType.Ring:
                case ItemsFilter.ItemType.Belt:
                case ItemsFilter.ItemType.Feet:
                case ItemsFilter.ItemType.Gloves:
                case ItemsFilter.ItemType.Head:
                case ItemsFilter.ItemType.Neck:
                case ItemsFilter.ItemType.Shoulders:
                case ItemsFilter.ItemType.Wrist:
                case ItemsFilter.ItemType.Glasses:
                case ItemsFilter.ItemType.Shirt:
                    filterTypes = GetTricksterEnhancementTypes();
                    break;

                default:
                    return 0;
            }

            // Get the highest enhancement values of each type from the blueprint
            var blueprintEnhancements = GetHighestEnhancements(
                itemBlueprint.Enchantments, filterTypes);

            // Get the highest enhancement values of each type from the item
            var itemEnhancements = GetHighestEnhancements(
                item.Enchantments?.Select(enchantment => enchantment?.Blueprint), filterTypes);

            // Shields use the highest of ShieldEnhancementBonus and
            // ArmorEnhancementBonus ("Magical Vestment, Shield" applies the latter).
            // The Enhancements dictionaries will only have those 2 types since we
            // filtered for them, so compare the highest values overall.
            if (itemBlueprint.ItemType == ItemsFilter.ItemType.Shield) {
                int blueprintMax = blueprintEnhancements.Values.DefaultIfEmpty(0).Max();
                int itemMax = itemEnhancements.Values.DefaultIfEmpty(0).Max();

                return itemMax > blueprintMax ? itemMax : 0;
            }

            int highestModifiedValue = 0;

            foreach (var itemEnhancement in itemEnhancements) {
                blueprintEnhancements.TryGetValue(itemEnhancement.Key, out int blueprintEnhancementValue);

                // For a given enhancement type, is it higher for the item than for the blueprint?
                if (itemEnhancement.Value > blueprintEnhancementValue)
                    // then save it off if it is also higher than the highest so far.
                    // This means if Dexterity2 changed to Dexterity3 and Strength4 to Strength5,
                    // we are going to return 5, which is fine--we're still displaying that
                    // something changed even if the item didn't originally have "+4"
                    highestModifiedValue = Math.Max(highestModifiedValue, itemEnhancement.Value);
            }

            return highestModifiedValue;
        }

        [HarmonyPatch(typeof(TooltipTemplateItem), nameof(TooltipTemplateItem.GetBody))]
        [HarmonyPostfix]
        public static void ModifyTooltip(TooltipTemplateItem __instance, ref IEnumerable<ITooltipBrick> __result) {
            if (!Main.Settings.toggleShowModifiedEnhancement)
                return;

            var newEnhancement = GetModifiedEnhancement(__instance.m_Item);
            if (newEnhancement > 0) {
                var bricks = __result?.ToList();

                if (bricks is null)
                    return;

                if (bricks.Count > 0 && bricks[0] is not TooltipBrickSeparator)
                    bricks.Insert(0, new TooltipBrickSeparator(TooltipBrickElementType.Medium));

                bricks.Insert(0, new TooltipBrickText(
                    "Modified Enhancement: +".localize() + newEnhancement.ToString(),
                    TooltipTextType.Bold));

                bricks.Insert(0, new TooltipBrickSeparator(TooltipBrickElementType.Medium));

                __result = bricks;
            }
        }
    }
}
