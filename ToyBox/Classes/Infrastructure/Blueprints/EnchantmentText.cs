using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Localization;
using System.Runtime.CompilerServices;

namespace ToyBox {
    public static partial class BlueprintExtensions {
        private static readonly BlueprintGuid KissOfVampire = BlueprintGuid.Parse("67bc5a6205dc3c2429bad2a038c61b95");
        private static volatile ConditionalWeakTable<BlueprintItemEnchantment, EnchantmentText> _enchantmentText = new();

        private sealed class EnchantmentText {
            // Null means unread. An empty string is a cached missing field.
            public volatile string Name;
            public volatile string Description;
        }

        internal static void InvalidateEnchantmentText(SimpleBlueprint bp) {
            if (bp is BlueprintItemEnchantment enchantment) _enchantmentText.Remove(enchantment);
        }

        internal static string GetEnchantmentText(BlueprintItemEnchantment enchantment, bool description) {
            if (LocalizationManager.CurrentPack == null) return "";
            var entry = _enchantmentText.GetOrCreateValue(enchantment);
            var cached = description ? entry.Description : entry.Name;
            if (cached != null) return cached;

            var text = description ? enchantment.Description : enchantment.Name;
            // LocalizedString marks templates during the getter. The engine processes them on the game thread.
            var source = description ? enchantment.m_Description : enchantment.m_EnchantName;
            bool needsProcessing = source?.ShouldProcess == true;
            // This asset stores its effect paragraph in the name slot. A corrected description takes precedence.
            if (enchantment.AssetGuid == KissOfVampire) {
                if (description && !HasUsableGameText(text)) text = enchantment.Name;
                else if (!description && !HasUsableGameText(enchantment.Description)) text = null;
                var other = description ? enchantment.m_EnchantName : enchantment.m_Description;
                needsProcessing |= other?.ShouldProcess == true;
            }
            var value = HasUsableGameText(text) ? text : "";
            if (description) {
                value = VisibleGameText(value);
                if (!needsProcessing) entry.Description = value;
            } else if (!needsProcessing) {
                entry.Name = value;
            }
            return value;
        }
    }
}
