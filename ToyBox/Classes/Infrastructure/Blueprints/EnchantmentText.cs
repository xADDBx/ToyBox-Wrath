using Kingmaker;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Designers.Mechanics.EquipmentEnchants;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.Enums.Damage;
using Kingmaker.RuleSystem;
using ModKit;
using System;
using System.Globalization;
using System.Linq;

namespace ToyBox {
    public static partial class BlueprintExtensions {
        internal static string? GetEnchantmentText(BlueprintItemEnchantment enchantment, bool description) {
            var native = description ? enchantment.Description : enchantment.Name;

            // This asset uses the name slot for its effect paragraph and has no native short title.
            if (enchantment.AssetGuid == "67bc5a6205dc3c2429bad2a038c61b95" &&
                enchantment.m_EnchantName?.GetActualKey() == "69c849bf-4a29-4963-973b-8186f2f3764e") {
                if (!description) native = null;
                else if (!HasUsableGameText(native)) native = enchantment.Name;
            }
            if (HasUsableGameText(native)) return native;

            var numbered = NumberedBonusText(enchantment, description);
            if (numbered != null) return numbered;
            var field = description ? "Description" : "Name";
            return LocalizationManager.GetBlueprintTranslation($"ToyBox.Enchantment.{field}.{enchantment.AssetGuid}", HasUsableGameText)
                ?? WeaponEnergyText(enchantment, description)
                ?? native;
        }

        private static string? NumberedBonusText(BlueprintItemEnchantment enchantment, bool description) {
            // These numbered series describe one fixed bonus. Named equipment and compound effects need their own text.
            if (enchantment.ComponentsArray is not { Length: 1 } components ||
                components[0] is not AddStatBonusEquipment bonus ||
                bonus.GetType() != typeof(AddStatBonusEquipment) || bonus.Disabled || bonus.Value <= 0) return null;

            var family = (bonus.Stat, bonus.Descriptor) switch {
                (StatType.Strength or StatType.Dexterity or StatType.Constitution or
                    StatType.Intelligence or StatType.Wisdom or StatType.Charisma, ModifierDescriptor.Enhancement) => bonus.Stat.ToString(),
                (StatType.SaveFortitude, ModifierDescriptor.Resistance) => "Fortitude",
                (StatType.SaveReflex, ModifierDescriptor.Resistance) => "Reflex",
                (StatType.SaveWill, ModifierDescriptor.Resistance) => "Will",
                (StatType.AC, ModifierDescriptor.Armor) => "ArmorBonus",
                (StatType.AC, ModifierDescriptor.Deflection) => "Deflection",
                (StatType.AC, ModifierDescriptor.Dodge) => "EnchantDodge",
                _ => null
            };
            if (family == null || enchantment.name != family + bonus.Value.ToString(CultureInfo.InvariantCulture)) return null;

            var texts = Game.Instance?.BlueprintRoot?.LocalizedTexts;
            // Both game helpers supply a generic label on a missing entry. Here the exact term matters.
            string? StatName() => texts?.Stats?.Entries?.FirstOrDefault(entry => entry != null && entry.Stat == bonus.Stat)?.Text?.ToString();
            string? ModifierName() => texts?.AbilityModifiers?.Entries?.FirstOrDefault(entry => entry != null && entry.Key == bonus.Descriptor)?.Name?.ToString();

            // Search and sorting can run off the UI thread. A missing translation must only read the dictionaries here.
            if (!description) {
                const string format = "{0} +{1}";
                var label = bonus.Stat == StatType.AC ? ModifierName() : StatName();
                return HasUsableGameText(label) ? format.FormatLocalized(label, bonus.Value) : null;
            }
            var stat = StatName();
            var modifier = ModifierName();
            if (!HasUsableGameText(stat) || !HasUsableGameText(modifier)) return null;
            // A wielder's features can change the final bonus after the enchantment is applied.
            const string descriptionFormat = "Base enchantment bonus to {0} is +{1} ({2}).";
            return descriptionFormat.FormatLocalized(stat, bonus.Value, modifier);
        }

        private static string? WeaponEnergyText(BlueprintItemEnchantment enchantment, bool description) {
            if (enchantment is not BlueprintWeaponEnchantment ||
                enchantment.ComponentsArray is not { Length: 1 } components ||
                components[0] is not WeaponEnergyDamageDice energy ||
                energy.GetType() != typeof(WeaponEnergyDamageDice) || energy.Disabled) return null;

            var dice = energy.EnergyDamageDice;
            if (dice.Rolls <= 0 || !Enum.IsDefined(typeof(DiceType), dice.Dice) ||
                !Enum.IsDefined(typeof(DamageEnergyType), energy.Element)) return null;

            // EnumStrings.GetText initializes a mutable cache. Read the exact game entry on search threads.
            var entries = Game.Instance?.BlueprintRoot?.LocalizedTexts?.DamageEnergy?.Entries;
            var element = entries?.FirstOrDefault(entry => entry != null && entry.Value == energy.Element)?.Text?.ToString();
            if (!HasUsableGameText(element)) {
                var key = energy.Element.ToString();
                var fallback = energy.Element switch {
                    DamageEnergyType.PositiveEnergy => "Positive energy",
                    DamageEnergyType.NegativeEnergy => "Negative energy",
                    _ => key
                };
                element = key.localize(fallback);
                if (element == key || !HasUsableGameText(element)) element = fallback;
            }

            var amount = dice.Dice == DiceType.One ? dice.Rolls.ToString(CultureInfo.InvariantCulture) : dice.ToString();
            const string title = "{0} damage {1}";
            const string effect = "The weapon deals {0} additional damage ({1}) on a successful hit.";
            return description ? effect.FormatLocalized(amount, element) : title.FormatLocalized(element, amount);
        }
    }
}
