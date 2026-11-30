using HarmonyLib;
using Kingmaker.Blueprints.Items;
using Kingmaker.Items;
using Kingmaker.UI.Common;
using Kingmaker.UI.MVVM._PCView.Slots;
using ModKit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using UniRx;
using UnityEngine;
using static ToyBox.BlueprintExtensions;

namespace ToyBox.Inventory {
    [HarmonyPatch(typeof(ItemsFilterSearchPCView))]
    public static class ItemsFilterSearchPCViewPatch {
        public static Settings Settings => Main.Settings;
        public static readonly HashSet<ItemsFilterSearchPCView> KnownFilterViews = new();
        public static void ReloadFilterViews() {
            foreach (var filterView in KnownFilterViews) {
                filterView.ReloadFilterOptions();
            }
        }
        internal static void RefreshLocalizedLabels() {
            var labels = EnhancedInventory.FilterOptions();
            foreach (var view in KnownFilterViews) {
                if (view == null || view.m_Dropdown == null || view.m_Dropdown.options.Count != labels.Count ||
                    view.m_DropdownValues.Count != labels.Count) continue;
                for (int i = 0; i < labels.Count; i++) view.m_DropdownValues[i] = labels[i];
                EnhancedInventory.RefreshDropdownLabels(view.m_Dropdown, labels);
            }
        }
        private static void ReloadFilterOptions(this ItemsFilterSearchPCView filterView) {
            if (!Settings.toggleEnhancedInventory) return;
            filterView.m_DropdownValues.Clear();
            filterView.m_DropdownValues.AddRange(EnhancedInventory.FilterOptions());
            filterView.SetupDropdown();
        }
        [HarmonyPatch(nameof(ItemsFilterSearchPCView.Initialize), new Type[] { })]
        [HarmonyPostfix]
        public static void Initialize(ItemsFilterSearchPCView __instance) {
            if (!Settings.toggleEnhancedInventory) return;
            if (!KnownFilterViews.Contains(__instance))
                KnownFilterViews.Add(__instance);
            __instance.ReloadFilterOptions();
        }
        [HarmonyPatch(nameof(ItemsFilterSearchPCView.SetActive), new Type[] { typeof(bool) })]
        [HarmonyPrefix]
        public static bool SetActive(ItemsFilterSearchPCView __instance, bool value) {
            if (!Settings.toggleEnhancedInventory || !Settings.toggleDontClearSearchWhenLoseFocus) return true;
            __instance.gameObject.SetActive(value);
            __instance.m_Dropdown.Hide();
            if (!value)
                return false;
            __instance.m_InputField.Select();
            return false;
        }
    }
}