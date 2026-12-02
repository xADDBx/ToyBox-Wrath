// Copyright (c) ToyBox contributors - License: MIT
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Area;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Blueprints.Items;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Blueprints.Items.Armors;
using Kingmaker.Blueprints.Quests;
using Kingmaker.Globalmap.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UI;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using ModKit;
using System;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using GameText = Kingmaker.Localization.LocalizationManager;

namespace ToyBox {
    public static partial class BlueprintExtensions {
        private static readonly BlueprintGuid KissOfVampire = BlueprintGuid.Parse("67bc5a6205dc3c2429bad2a038c61b95");
        private static readonly BlueprintGuid BrokenGreatsword = BlueprintGuid.Parse("b60252a8ae028ba498340199f48ead67");
        private static readonly BlueprintGuid ReforgedGreatsword = BlueprintGuid.Parse("fb379e61500421143b52c739823b4082");
        private static bool CanCacheText => GameText.CurrentPack != null && ModKit.LocalizationManager.isEnabled;
        private static ConcurrentDictionary<SimpleBlueprint, BlueprintName> names = new();
        private static ConcurrentDictionary<(SimpleBlueprint blueprint, bool flavor), string> descriptions = new();

        public static void ClearNameCaches() => names = new();

        // Strip known presentation tags only. Literal angle-bracket text and missing-key diagnostics survive.
        private static readonly Regex NameMarkup = new(
            @"<br\s*/?>|</?(?:b|i|u|s|color|size|material|font|mark|link|align|style|sup|sub|alpha|cspace|mspace|nobr|voffset|smallcaps|uppercase|lowercase|allcaps)(?=[\s=/>])[^<>]*>|<#[a-fA-F0-9]{3,8}>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string VisibleGameText(string text) => text == null || text.IndexOf('<') < 0 ? text :
            NameMarkup.Replace(text, m => m.Value.StartsWith("<br", StringComparison.OrdinalIgnoreCase) ? " " : "");

        internal static bool HasUsableGameText(string text) => IsUsableVisibleText(VisibleGameText(text));

        private static bool IsUsableVisibleText(string text) {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var trimmed = text.Trim();
            return trimmed != "<null>" && !trimmed.StartsWith("[unknown key:", StringComparison.Ordinal);
        }

        private sealed class BlueprintName {
            internal readonly string Display, Plain;
            internal readonly bool HasDisplay;
            private string search, searchInternal, sortInternal;

            internal BlueprintName(SimpleBlueprint bp, string source) {
                var plain = VisibleGameText(source);
                HasDisplay = IsUsableVisibleText(plain);
                if (!HasDisplay && GetSupplementalBlueprintText(bp, "Name") is string supplement) {
                    source = supplement;
                    plain = VisibleGameText(source);
                    HasDisplay = true;
                }
                Display = HasDisplay ? source : bp.name ?? "";
                Plain = HasDisplay ? plain : VisibleGameText(Display);
            }

            internal string Title(SimpleBlueprint bp, Func<string, string> format) {
                if (bp is BlueprintSpellbook && Display != bp.name) return $"{Display} - {bp.name}";
                var styled = format == null ? Display : format(Display);
                return Settings.showDisplayAndInternalNames && Display != bp.name
                    ? $"{styled} : {bp.name.Color(RGBA.darkgrey)}"
                    : styled;
            }

            // Concurrent first readers derive equivalent search and sort keys from the same name.
            internal string Search(SimpleBlueprint bp, bool includeInternal) =>
                includeInternal && Plain != bp.name ? searchInternal ??= $"{Plain} {bp.name} {bp.AssetGuid}" :
                    search ??= $"{Plain} {bp.AssetGuid}";

            internal string Sort(SimpleBlueprint bp) {
                if (Plain == bp.name) return Plain;
                if (bp is BlueprintSpellbook) return sortInternal ??= $"{Plain} - {bp.name}";
                return Settings.showDisplayAndInternalNames ? sortInternal ??= Plain + bp.name : Plain;
            }
        }

        public static string GetDisplayName(this SimpleBlueprint bp) => bp == null ? "n/a" : GetName(bp).Display;
        public static string GetDisplayName(this BlueprintSpellbook bp) {
            var name = GetName(bp);
            return name.HasDisplay ? name.Display : bp.name.Replace("Spellbook", "");
        }
        public static string GetTitle(SimpleBlueprint blueprint, Func<string, string> formatter = null) =>
            blueprint == null ? (formatter == null ? "n/a" : formatter("n/a")) : GetName(blueprint).Title(blueprint, formatter);
        public static string GetSortKey(SimpleBlueprint blueprint) => blueprint == null ? "" : GetName(blueprint).Sort(blueprint);
        public static string GetSearchKey(SimpleBlueprint blueprint, bool forceDisplayInternalName = false) => blueprint == null ? "" :
            GetName(blueprint).Search(blueprint, forceDisplayInternalName || Settings.showDisplayAndInternalNames || blueprint is BlueprintSpellbook);

        private static string? GetSupplementalBlueprintText(SimpleBlueprint bp, string field) {
            if (!CanCacheText) return null;
            var scope = bp switch {
                BlueprintItemEnchantment => "Enchantment",
                BlueprintAbilityResource => "Resource",
                BlueprintRace => field == "Name" ? "Race" : null,
                BlueprintBuff => "Buff",
                BlueprintFeature => "Feature",
                BlueprintAbility or BlueprintActivatableAbility => "Ability",
                BlueprintItem => "Item",
                _ => null
            };
            return scope == null ? null : ModKit.LocalizationManager.GetBlueprintTranslation(
                $"ToyBox.{scope}.{field}.{bp.AssetGuid}", HasUsableGameText);
        }
        internal static string? GetItemFlavorText(this BlueprintItem item) => GetDetailText(item, flavor: true);

        // Game templates are evaluated on the Unity thread. Check the native string before
        // stripping tags or selecting a fallback, so an unexpanded worker read cannot prime the cache.
        private static bool CanStoreText(string source) =>
            UnityThreadHolder.IsMainThread || source == null || source.IndexOf('{') < 0;

        private static BlueprintName GetName(SimpleBlueprint bp) {
            var cache = names;
            var ready = CanCacheText;
            if (ready && cache.TryGetValue(bp, out var previous)) return previous;
            string source;
            try {
                source = ReadNativeName(bp);
            } catch (Exception ex) {
                Mod.Debug($"Error while getting name for {bp.name}: {ex}");
                return new BlueprintName(bp, null);
            }

            var name = new BlueprintName(bp, source);
            if (ready && CanStoreText(source)) cache.TryAdd(bp, name);
            return name;
        }

        private static string ReadNativeName(SimpleBlueprint bp) {
            if (bp is BlueprintItemEnchantment enchantment) return ReadEnchantment(enchantment, description: false);
            if (bp is IUIDataProvider provider) {
                var name = provider.Name;
                if (bp is not BlueprintUnit || HasUsableGameText(name)) return name;
            }

            if (bp is BlueprintArea area) {
                string name = area.AreaName;
                return HasUsableGameText(name) ? name : area.AreaLocalName;
            }

            return bp switch {
                BlueprintArmorType armor => armor.DefaultName,
                BlueprintUnit unit when unit.LocalizedName != null => unit.CharacterName,
                BlueprintAreaEnterPoint entry => entry.Tooltip(0),
                BlueprintGlobalMapPoint point => point.GetName(fake: false),
                BlueprintQuest quest => quest.Title,
                BlueprintQuestObjective objective => objective.Title,
                _ => null
            };
        }

        private static string ReadEnchantment(BlueprintItemEnchantment bp, bool description) {
            if (GameText.CurrentPack == null) return "";
            var text = description ? bp.Description : bp.Name;
            if (bp.AssetGuid == KissOfVampire) {
                if (description && !HasUsableGameText(text)) text = bp.Name;
                else if (!description && !HasUsableGameText(bp.Description)) text = null;
            }
            return text ?? "";
        }

        private static string ReadNativeDescription(SimpleBlueprint bp) => bp switch {
            // Both legacy items have no description and point to a missing weapon type in Wrath.
            BlueprintItem item when item.AssetGuid == BrokenGreatsword || item.AssetGuid == ReforgedGreatsword => null,
            BlueprintItemEnchantment enchantment => ReadEnchantment(enchantment, description: true),
            BlueprintGlobalMapPoint point => point.GetDescription(fake: false),
            BlueprintQuest quest => quest.Description,
            BlueprintQuestObjective objective => objective.Description,
            IUIDataProvider provider => provider.Description,
            _ => null
        };

        internal static string GetBlueprintDescription(SimpleBlueprint bp) => GetDetailText(bp, flavor: false);

        // Both fields return plain text and are cached independently.
        private static string GetDetailText(SimpleBlueprint bp, bool flavor) {
            if (bp == null) return "";
            var cache = descriptions;
            var ready = CanCacheText;
            var key = (bp, flavor);
            if (ready && cache.TryGetValue(key, out var previous)) return previous;

            var source = flavor && bp is BlueprintItem item ? item.FlavorText : ReadNativeDescription(bp);
            var visible = VisibleGameText(source);
            var value = IsUsableVisibleText(visible) ? visible :
                VisibleGameText(GetSupplementalBlueprintText(bp, flavor ? "FlavorText" : "Description")) ?? (source == null ? null : "");
            if (ready && CanStoreText(source)) cache.TryAdd(key, value);
            return value;
        }
    }
}
