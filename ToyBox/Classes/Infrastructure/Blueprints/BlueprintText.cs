// Copyright (c) ToyBox contributors - License: MIT
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Area;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Blueprints.Items;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Blueprints.Items.Armors;
using Kingmaker.Blueprints.Items.Shields;
using Kingmaker.Blueprints.Items.Weapons;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.Blueprints.Quests;
using Kingmaker.Globalmap.Blueprints;
using Kingmaker.Localization;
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
        internal static readonly Func<string, string> CyanTitle = name => name.Cyan().Bold();
        internal static readonly Func<string, string> OrangeTitle = name => name.Orange().Bold();
        private static bool CanCacheText => GameText.CurrentPack != null && ModKit.LocalizationManager.isEnabled;
        private static ConcurrentDictionary<SimpleBlueprint, BlueprintName> names = new();
        private static ConcurrentDictionary<(SimpleBlueprint blueprint, bool flavor), (string Source, string Value, bool Stable)> descriptions = new();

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
            internal readonly string Source, Display, Plain;
            internal readonly bool Stable, HasDisplay;
            private string search, searchInternal, titleInternal, sortInternal, cyan, orange;

            internal BlueprintName(SimpleBlueprint bp, string source, bool stable) {
                Source = source;
                Stable = stable;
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

            // These lazy strings are derived solely from this name; concurrent first readers get equivalent values.
            internal string Title(SimpleBlueprint bp, Func<string, string> format) {
                if (bp is BlueprintSpellbook && Display != bp.name) return titleInternal ??= $"{Display} - {bp.name}";
                // Our two static styles are pure. A caller-supplied delegate may depend on changing state.
                string styled;
                if (format == null) styled = Display;
                else if (ReferenceEquals(format, CyanTitle)) styled = cyan ??= format(Display);
                else if (ReferenceEquals(format, OrangeTitle)) styled = orange ??= format(Display);
                else styled = format(Display);
                if (!Settings.showDisplayAndInternalNames || Display == bp.name) return styled;
                if (format == null) return titleInternal ??= $"{Display} : {bp.name.Color(RGBA.darkgrey)}";
                return $"{styled} : {bp.name.Color(RGBA.darkgrey)}";
            }

            internal string Search(SimpleBlueprint bp, bool includeInternal) =>
                includeInternal && Plain != bp.name ? searchInternal ??= $"{Plain} {bp.name} {bp.AssetGuid}" :
                    search ??= $"{Plain} {bp.AssetGuid}";

            internal string Sort(SimpleBlueprint bp) {
                if (Plain == bp.name) return Plain;
                if (bp is BlueprintSpellbook) return Plain == Display ? Title(bp, null) : sortInternal ??= $"{Plain} - {bp.name}";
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

        private static BlueprintName GetName(SimpleBlueprint bp) {
            var cache = names;
            var ready = CanCacheText;
            cache.TryGetValue(bp, out var previous);
            if (ready && previous?.Stable == true) return previous;
            string source = null;
            bool stable = false;
            try {
                source = ReadNativeName(bp, out stable);
            } catch (Exception ex) {
                stable = false;
                Mod.Debug($"Error while getting name for {bp.name}: {ex}");
            }
            if (ready && previous != null && previous.Source == source && previous.Stable == stable) return previous;
            var name = new BlueprintName(bp, source, stable);
            if (ready) cache[bp] = name;
            return name;
        }

        // Only the fields we know to be direct reads may skip the native getter. Computed providers
        // still share the presentation of identical text, but resolve it in the caller's current context.
        private static bool StableProviderField(SimpleBlueprint bp, bool description) {
            if (bp.GetType().Assembly != typeof(SimpleBlueprint).Assembly) return false;
            LocalizedString field;
            switch (bp) {
                case BlueprintSpellbook book: field = book.Name; break;
                case BlueprintAbilityResource resource: field = description ? resource.LocalizedDescription : resource.LocalizedName; break;
                case BlueprintCharacterClass cls: field = description ? cls.LocalizedDescription : cls.LocalizedName; break;
                case BlueprintArchetype archetype: field = description ? archetype.LocalizedDescription : archetype.LocalizedName; break;
                case BlueprintUnitFact fact:
                    if (description && (fact is BlueprintAbility || fact is BlueprintFeature feature && feature.m_DescriptionModifiersCache?.Length != 0)) return false;
                    field = description ? fact.m_Description : fact.m_DisplayName;
                    break;
                case BlueprintItem item:
                    if (item is BlueprintItemWeapon or BlueprintItemShield or BlueprintItemArmor || !description && item is BlueprintItemEquipmentUsable) return false;
                    field = description ? item.m_DescriptionText : item.m_DisplayNameText;
                    break;
                default: return false;
            }
            return field?.ShouldProcess != true;
        }

        private static string FromField(LocalizedString source, ref bool stable) {
            var text = source?.ToString();
            stable &= source?.ShouldProcess != true;
            return text;
        }

        private static string ReadNativeName(SimpleBlueprint bp, out bool stable) {
            stable = true;
            if (bp is BlueprintItemEnchantment enchantment) return ReadEnchantment(enchantment, false, out stable);
            if (bp is IUIDataProvider provider) {
                var providerName = provider.Name;
                stable = StableProviderField(bp, false);
                if (bp is not BlueprintUnit || HasUsableGameText(providerName)) return providerName;
            }
            switch (bp) {
                case BlueprintArmorType armor: return FromField(armor.DefaultName, ref stable);
                case BlueprintUnit unit when unit.LocalizedName != null:
                    var name = unit.CharacterName;
                    stable &= unit.LocalizedName.String?.ShouldProcess != true;
                    return name;
                case BlueprintAreaEnterPoint entry: return FromField(entry.Tooltip(0), ref stable);
                case BlueprintArea area:
                    var title = FromField(area.AreaName, ref stable);
                    return HasUsableGameText(title) ? title : FromField(area.AreaLocalName, ref stable);
                case BlueprintGlobalMapPoint point:
                    var pointName = point.GetName(fake: false);
                    stable &= point.Name?.ShouldProcess != true;
                    return pointName;
                case BlueprintQuest quest: return FromField(quest.Title, ref stable);
                case BlueprintQuestObjective objective: return FromField(objective.Title, ref stable);
                default: return null;
            }
        }

        private static string ReadEnchantment(BlueprintItemEnchantment bp, bool description, out bool stable) {
            stable = true;
            if (GameText.CurrentPack == null) return "";
            var text = description ? bp.Description : bp.Name;
            // The native getter sets ShouldProcess, even when called from the search worker.
            stable = (description ? bp.m_Description : bp.m_EnchantName)?.ShouldProcess != true;
            if (bp.AssetGuid == KissOfVampire) {
                if (description && !HasUsableGameText(text)) text = bp.Name;
                else if (!description && !HasUsableGameText(bp.Description)) text = null;
                stable &= (description ? bp.m_EnchantName : bp.m_Description)?.ShouldProcess != true;
            }
            return text ?? "";
        }

        internal static string GetBlueprintDescription(SimpleBlueprint bp) => GetDetailText(bp, flavor: false);

        // Both fields return plain text. Some callers display or search only the description.
        private static string GetDetailText(SimpleBlueprint bp, bool flavor) {
            if (bp == null) return "";
            var cache = descriptions;
            var ready = CanCacheText;
            var key = (bp, flavor);
            bool hasPrevious = cache.TryGetValue(key, out var previous);
            if (ready && hasPrevious && previous.Stable) return previous.Value;
            // These two original items throw from their native description getters.
            if (!flavor && (bp.AssetGuid == BrokenGreatsword || bp.AssetGuid == ReforgedGreatsword)) return null;
            bool stable = true;
            string source;
            switch (bp) {
                case BlueprintItem item when flavor:
                    // Keep the game's current flavor value; an unchanged value reuses the validated fallback or miss.
                    source = item.FlavorText;
                    stable = false;
                    break;
                case BlueprintItemEnchantment enchantment: source = ReadEnchantment(enchantment, true, out stable); break;
                case BlueprintGlobalMapPoint point:
                    source = point.GetDescription(fake: false);
                    stable = point.Description?.ShouldProcess != true;
                    break;
                case BlueprintQuest quest: source = FromField(quest.Description, ref stable); break;
                case BlueprintQuestObjective objective: source = FromField(objective.Description, ref stable); break;
                case IUIDataProvider provider:
                    source = provider.Description;
                    stable = StableProviderField(bp, true);
                    break;
                default: source = null; break;
            }
            if (ready && hasPrevious && previous.Source == source && previous.Stable == stable) return previous.Value;
            var visible = VisibleGameText(source);
            var value = IsUsableVisibleText(visible) ? visible :
                VisibleGameText(GetSupplementalBlueprintText(bp, flavor ? "FlavorText" : "Description")) ?? (source == null ? null : "");
            if (ready) cache[key] = (source, value, stable);
            return value;
        }
    }
}
