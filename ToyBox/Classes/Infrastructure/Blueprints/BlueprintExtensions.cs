// Copyright < 2021 > Narria (github user Cabarius) - License: MIT
using HarmonyLib;
using Kingmaker.AreaLogic.Etudes;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Area;
using Kingmaker.Blueprints.Classes;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Blueprints.Items;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Blueprints.Items.Armors;
using Kingmaker.Blueprints.Quests;
using Kingmaker.Globalmap.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UI;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.Utility;
using ModKit;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.CompilerServices;
using Kingmaker.Blueprints.Classes.Selection;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Craft;
using System.Linq.Expressions;
namespace ToyBox {

    public static partial class BlueprintExtensions {
        public static Settings Settings => Main.Settings;

        private static volatile ConditionalWeakTable<SimpleBlueprint, List<string>> _cachedCollationNames = new();
        private static readonly ConcurrentDictionary<BlueprintGuid, byte> BadList = new();
        public static void ResetCollationCache() => _cachedCollationNames = new();

        // Strip styling only. Angle brackets can also be literal text or a diagnostic such as <null>.
        private static readonly System.Text.RegularExpressions.Regex NameMarkup = new(
            @"</?(?:b|i|u|s|color|size|material|font|mark|link|align|style|sup|sub|alpha|cspace|mspace|nobr|voffset|smallcaps|uppercase|lowercase|allcaps)(?=[\s=/>])[^<>]*>|<#[a-fA-F0-9]{3,8}>",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        private static readonly System.Text.RegularExpressions.Regex NameBreak = new(
            @"<br\s*/?>", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        internal static string VisibleGameText(string text) {
            if (text == null || text.IndexOf('<') < 0) return text;
            return NameMarkup.Replace(NameBreak.Replace(text, " "), "");
        }

        internal static bool HasUsableGameText(string? text) {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var value = VisibleGameText(text).Trim();
            if (value.Length == 0) return false;
            return value != "<null>" && !value.StartsWith("[unknown key:", StringComparison.Ordinal);
        }

        public static string GetDisplayName(this SimpleBlueprint bp) {
            if (bp == null) return "n/a";
            try {
                if (bp is IUIDataProvider provider) {
                    var displayName = provider.Name;
                    if (HasUsableGameText(displayName)) return displayName;
                }
                string? name = bp switch {
                    BlueprintItemEnchantment enchantment => GetEnchantmentText(enchantment, description: false),
                    BlueprintArmorType armor => armor.DefaultName?.ToString(),
                    BlueprintUnit unit when unit.LocalizedName != null => unit.CharacterName,
                    BlueprintAreaEnterPoint entry => GetAreaEntryName(entry),
                    BlueprintArea area => area.AreaName?.ToString(),
                    BlueprintGlobalMapPoint point => point.GetName(fake: false),
                    BlueprintQuest quest => quest.Title?.ToString(),
                    BlueprintQuestObjective objective => objective.Title?.ToString(),
                    _ => null
                };
                if (!HasUsableGameText(name) && bp is BlueprintArea areaWithLocalName)
                    name = areaWithLocalName.AreaLocalName?.ToString();
                if (HasUsableGameText(name)) return name;
            } catch (Exception ex) {
                Mod.Debug($"Error while getting name for {bp.name}: {ex}");
            }
            return GetSupplementalBlueprintText(bp, description: false) ?? bp.name ?? "";
        }

        private static string GetAreaEntryName(BlueprintAreaEnterPoint entry) {
            var tooltip = entry.Tooltip(0)?.ToString();
            if (HasUsableGameText(tooltip)) return tooltip;
            var area = entry.m_Area?.Get();
            var place = area?.GetDisplayName();
            if (area != null && place == area.name)
                place = $"ToyBox.Search.Category.Area Entry.{area.name}".localize(area.name);
            return "Area entry ({0})".FormatLocalized(HasUsableGameText(place) ? place : entry.name ?? entry.AssetGuid.ToString());
        }

        internal static string? GetSupplementalBlueprintText(SimpleBlueprint bp, bool description) {
            var scope = bp switch {
                BlueprintAbilityResource => "Resource",
                BlueprintRace => description ? null : "Race",
                BlueprintBuff => "Buff",
                BlueprintFeature => "Feature",
                BlueprintAbility or BlueprintActivatableAbility => "Ability",
                BlueprintItem => "Item",
                _ => null
            };
            var field = description ? "Description" : "Name";
            return scope == null ? null : LocalizationManager.GetBlueprintTranslation(
                $"ToyBox.{scope}.{field}.{bp.AssetGuid}", HasUsableGameText);
        }
        internal static string? GetItemFlavorText(this BlueprintItem item) {
            var flavor = item.FlavorText;
            return HasUsableGameText(flavor) ? flavor : LocalizationManager.GetBlueprintTranslation(
                $"ToyBox.Item.FlavorText.{item.AssetGuid}", HasUsableGameText);
        }
        public static string GetDisplayName(this BlueprintSpellbook bp) {
            var name = bp.DisplayName;
            return HasUsableGameText(name) ? name : bp.name.Replace("Spellbook", "");
        }
        public static string GetTitle(SimpleBlueprint blueprint, Func<string, string> formatter = null) {
            var name = blueprint.GetDisplayName();
            if (blueprint is BlueprintSpellbook && name != blueprint.name) return $"{name} - {blueprint.name}";
            var title = formatter == null ? name : formatter(name);
            if (Settings.showDisplayAndInternalNames && blueprint != null && name != blueprint.name)
                title += $" : {blueprint.name.Color(RGBA.darkgrey)}";
            return title;
        }
        public static string GetSearchKey(SimpleBlueprint blueprint, bool forceDisplayInternalName = false) {
            if (blueprint == null) return "";
            var name = VisibleGameText(blueprint.GetDisplayName());
            if (name != blueprint.name && (forceDisplayInternalName || Settings.showDisplayAndInternalNames || blueprint is BlueprintSpellbook))
                name += $" {blueprint.name}";
            return $"{name} {blueprint.AssetGuid}";
        }
        public static string GetSortKey(SimpleBlueprint blueprint) {
            if (blueprint == null) return "";
            var name = VisibleGameText(blueprint.GetDisplayName());
            if (name == blueprint.name) return name;
            if (blueprint is BlueprintSpellbook) return $"{name} - {blueprint.name}";
            return Settings.showDisplayAndInternalNames ? name + blueprint.name : name;
        }
        private static readonly ConcurrentDictionary<Type, List<(Func<SimpleBlueprint, bool>, string)>> PropertyAccessors = new();
        private static readonly ConcurrentDictionary<Type, string> TypeNamesCache = new();
        public static void CacheTypeProperties(Type type) => PropertyAccessors[type] = CreateTypeProperties(type);
        private static List<(Func<SimpleBlueprint, bool>, string)> CreateTypeProperties(Type type) {
            var accessors = new List<(Func<SimpleBlueprint, bool>, string)>();
            foreach(var prop in type.GetProperties(AccessTools.allDeclared).Where(p => p.Name.StartsWith("Is") && p.PropertyType == typeof(bool))) {
                var mi = prop.GetGetMethod(true);
                if (mi == null) continue;
                if (mi.IsStatic) {
                    Func<bool> staticDelegate = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), mi);
                    accessors.Add((bp => staticDelegate(), prop.Name));
                } else {
                    var parameter = Expression.Parameter(typeof(SimpleBlueprint), "bp");
                    var propertyAccess = Expression.Property(Expression.Convert(parameter, type), prop);
                    var lambda = Expression.Lambda<Func<SimpleBlueprint, bool>>(propertyAccess, parameter);
                    Func<SimpleBlueprint, bool> compiled = lambda.Compile();
                    accessors.Add((compiled, prop.Name));
                }
            }

            return accessors;
        }
        public static IEnumerable<string> Attributes(this SimpleBlueprint bp) {
            if (BadList.ContainsKey(bp.AssetGuid)) return Enumerable.Empty<string>();
            var accessors = PropertyAccessors.GetOrAdd(bp.GetType(), CreateTypeProperties);

            List<string> modifiers = new List<string>();
            foreach (var accessor in accessors) {
                try {
                    if (accessor.Item1(bp)) {
                        modifiers.Add(accessor.Item2);
                    }
                } catch (Exception e) {
                    Mod.Warn($"Error accessing property on {bp.name}: {e.Message}");
                    BadList.TryAdd(bp.AssetGuid, 0);
                    break;
                }
            }
            return modifiers;
        }
        private static List<string> DefaultCollationNames(this SimpleBlueprint bp, string[] extras) {
            // Only cache the base attributes. Callers supply current-language or filter-specific groups.
            var names = _cachedCollationNames.GetValue(bp, blueprint => {
                var typeName = TypeNamesCache.GetOrAdd(blueprint.GetType(), t => t.Name.Replace("Blueprint", ""));
                var result = new HashSet<string> { typeName };
                foreach (var attribute in blueprint.Attributes()) result.Add(attribute.Orange());
                return result.ToList();
            });
            return [..names, ..extras];
        }
        public static List<string> CollationNames(this SimpleBlueprint bp, params string[] extras) => DefaultCollationNames(bp, extras);
        public static List<string> CollationNames(this BlueprintCharacterClass bp, params string[] extras) {
            var names = DefaultCollationNames(bp, extras);
            if (bp.IsArcaneCaster) names.Add("Arcane");
            if (bp.IsDivineCaster) names.Add("Divine");
            if (bp.IsMythic) names.Add("Mythic");
            return names;
        }
        public static List<string> CollationNames(this BlueprintSpellbook bp, params string[] extras) {
            var names = DefaultCollationNames(bp, extras);
            if (bp.CharacterClass.IsDivineCaster) names.Add("Divine");
            return names;
        }
        public static List<string> CollationNames(this BlueprintBuff bp, params string[] extras) {
            var names = DefaultCollationNames(bp, extras);
            if (bp.Harmful) names.Add("Harmful");
            if (bp.RemoveOnRest) names.Add("Rest Removes");
            if (bp.RemoveOnResurrect) names.Add("Res Removes");
            if (bp.Ranks > 0) names.Add($"{bp.Ranks} Ranks");

            return names;
        }
        public static List<string> CollationNames(this BlueprintIngredient bp, params string[] extras) {
            var names = DefaultCollationNames(bp, extras);
            if (bp.Destructible) names.Add("Destructible");
            if (bp.FlavorText != null) names.Add(bp.FlavorText);
            return names;
        }
        public static List<string> CollationNames(this BlueprintArea bp, params string[] extras) {
            var names = DefaultCollationNames(bp, extras);
            var typeName = bp.GetType().Name.Replace("Blueprint", "");
            if (typeName == "Area") names.Add($"Area CR{bp.CR}");
            return names;
        }
        public static List<string> CollationNames(this BlueprintEtude bp, params string[] extras) {
            var names = DefaultCollationNames(bp, extras);
            //foreach (var item in bp.ActivationCondition) {
            //    names.Add(item.name.yellow());
            //}
            //names.Add(bp.ValidationStatus.ToString().yellow());
            //if (bp.HasParent) names.Add($"P:".yellow() + bp.Parent.NameSafe());
            //foreach (var sibling in bp.StartsWith) {
            //    names.Add($"W:".yellow() + bp.Parent.NameSafe());
            //}
            //if (bp.HasLinkedAreaPart) names.Add($"area {bp.LinkedAreaPart.name}".yellow());
            //foreach (var condition in bp.ActivationCondition?.Conditions)
            //    names.Add(condition.GetCaption().yellow());
            return names;
        }
        public static string[] CaptionNames(this SimpleBlueprint bp) => bp.m_AllElements?.OfType<Condition>()?.Select(e => e.GetCaption() ?? "")?.ToArray() ?? new string[] { };
        public static List<String> CaptionCollationNames(this SimpleBlueprint bp) => bp.CollationNames(bp.CaptionNames());
        internal static string ConditionTypeCaption(this Condition condition) {
            var name = condition.GetType().Name;
            return $"ToyBox.Condition.Type.{name}".localize(name);
        }
        // Custom Attributes that Owlcat uses 
        public static IEnumerable<InfoBoxAttribute> GetInfoBoxes(this SimpleBlueprint bp) => bp.GetAttributes<InfoBoxAttribute>();
        public static string GetInfoBoxDescription(this SimpleBlueprint bp) => string.Join("\n", bp.GetInfoBoxes().Select(attr => attr.Text));

        public static int GetSelectableFeaturesCount(this BlueprintFeatureSelection selection, UnitDescriptor unit) {
            var count = 0;
            var component = selection.GetComponent<NoSelectionIfAlreadyHasFeature>();
            if (component == null)
                return count;
            if (component.AnyFeatureFromSelection) {
                count += selection.AllFeatures.Count(allFeature => !unit.Progression.Features.HasFact((BlueprintFact)allFeature));
            }
            count += component.Features.Count(feature => !unit.Progression.Features.HasFact((BlueprintFact)feature));
            return count;
        }

        // BlueprintFeatureSelection Helpers
        public class FeatureSelectionEntry {
            public BlueprintFeature feature = null;
            public int level = 0;
            public FeatureSelectionData data;
        }
        public static bool HasFeatureSelection(this UnitEntityData ch, BlueprintFeatureSelection bp, BlueprintFeature feature) {
            var progression = ch?.Descriptor?.Progression;
            if (progression == null) return false;
            if (!progression.Features.HasFact(bp)) return false;
            return progression.Selections.TryGetValue(bp, out var selection)
                   && selection.SelectionsByLevel.Values.Any(l => l.Any(f => f == feature));
        }
        public static List<BlueprintFeature> FeatureSelectionValues(this UnitEntityData ch, BlueprintFeatureSelection bp) => bp.AllFeatures.Where(f => ch.HasFeatureSelection(bp, f)).ToList();
        public static List<FeatureSelectionEntry> FeatureSelectionEntries(this UnitEntityData ch, BlueprintFeatureSelection bp)
            => (from pair in ch.Descriptor().Progression.Selections
                where pair.Key == bp
                from byLevelPair in pair.Value.SelectionsByLevel
                from feature in byLevelPair.Value
                select new FeatureSelectionEntry { feature = feature, level = byLevelPair.Key, data = pair.Value }).ToList();
        public static void AddFeatureSelection(this UnitEntityData ch, BlueprintFeatureSelection bp, BlueprintFeature feature, int level = 1) {
            var source = new FeatureSource();
            ch?.Progression?.AddSelection(bp, source, level, feature);
            var featureCollection = ch?.Progression?.Features;
            if (featureCollection == null) return;
            var fact = new Feature(feature, featureCollection.Owner, null);
            fact = featureCollection.Manager.Add<Feature>(fact);
            fact?.SetSource(source, level);
            // ch?.Progression?.Features.AddFeature(bp).SetSource(source, 1);
        }
        public static void RemoveFeatureSelection(this UnitEntityData ch, BlueprintFeatureSelection bp, FeatureSelectionData data, BlueprintFeature feature) {
            var progression = ch?.Descriptor?.Progression;
            if (progression == null) return;
            var fact = progression.Features.GetFact(feature);
            BlueprintFeatureSelection featureSelection = null;
            FeatureSelectionData featureSelectionData = null;
            var level = -1;
            foreach (var selection in progression.Selections) {
                foreach (var keyValuePair in selection.Value.SelectionsByLevel.Where(keyValuePair => keyValuePair.Value.HasItem<BlueprintFeature>(feature))) {
                    featureSelection = selection.Key;
                    featureSelectionData = selection.Value;
                    level = keyValuePair.Key;
                    break;
                }
                if (level >= 0)
                    break;
            }
            if (featureSelection != null) {
                featureSelectionData.RemoveSelection(level, feature);
            }
            if (fact == null) return;
            progression.Features.RemoveFact(fact);
        }
        // BlueprintParametrizedFeature Helpers
        public static bool HasParameterizedFeatureItem(this UnitEntityData ch, BlueprintParametrizedFeature bp, IFeatureSelectionItem item) {
            if (!bp.Items.Any()) return false;
            var existing = ch?.Descriptor?.Unit?.Facts?.Get<Feature>(i => i.Blueprint == bp && i.Param == item.Param);
            return existing != null;
        }
        public static List<IFeatureSelectionItem> ParameterizedFeatureItems(this UnitEntityData ch, BlueprintParametrizedFeature bp) => bp.Items.Where(f => ch.HasParameterizedFeatureItem(bp, f)).ToList();
        public static void AddParameterizedFeatureItem(this UnitEntityData ch, BlueprintParametrizedFeature bp, IFeatureSelectionItem item) => ch?.Descriptor?.AddFact<UnitFact>(bp, null, item.Param);
        public static void RemoveParameterizedFeatureItem(this UnitEntityData ch, BlueprintParametrizedFeature bp, IFeatureSelectionItem item) {
            var fact = ch.Descriptor()?.Unit?.Facts?.Get<Feature>(i => i.Blueprint == bp && i.Param == item.Param);
            ch?.Progression?.Features?.RemoveFact(fact);
        }
    }
}
