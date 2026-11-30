// Copyright < 2021 > Narria (github user Cabarius) - License: MIT
// Special thanks to @SpaceHampster and @Velk17 from Pathfinder: Wrath of the Rightous Discord server for teaching me how to mod Unity games
using HarmonyLib;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.JsonSystem.BinaryFormat;
using Kingmaker.Blueprints.JsonSystem.Converters;
using Kingmaker.GameModes;
using Kingmaker.UI.Common;
using Kingmaker.UI.Models.Log;
using Kingmaker.UI.Models.Log.CombatLog_ThreadSystem;
using Kingmaker.UI.Models.Log.CombatLog_ThreadSystem.LogThreads.Common;
using ModKit;
using ModKit.DataViewer;
using Newtonsoft.Json;
using Owlcat.Runtime.Core.Logging;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using ToyBox.classes.Infrastructure;
using ToyBox.classes.MainUI;
using ToyBox.Multiclass;
using ToyBox.PatchTool;
using UniRx;
using UnityEngine;
using UnityModManagerNet;
using static Kingmaker.Blueprints.JsonSystem.BlueprintsCache;
using LocalizationManager = ModKit.LocalizationManager;

namespace ToyBox {
#if DEBUG
    [EnableReloading]
#endif
    internal static class Main {
        internal const string LinkToIncompatibilitiesFile = "https://raw.githubusercontent.com/xADDBx/ToyBox-Wrath/main/ToyBox/Incompatibilities.json";
        internal static Harmony HarmonyInstance;
        public static readonly LogChannel logger = LogChannelFactory.GetOrCreate("Respec");
        internal static string _modId;
        internal static UnityModManager.ModEntry ModEntry;
        public static Settings Settings;
        public static MulticlassMod multiclassMod;
        public static NamedAction[] tabs = {
                    new NamedAction("Bag of Tricks", BagOfTricks.OnGUI),
                    new NamedAction("Enhanced UI", EnhancedUI.OnGUI),
                    new NamedAction("Level Up", LevelUp.OnGUI),
                    new NamedAction("Party", PartyEditor.OnGUI),
                    new NamedAction("Loot", PhatLoot.OnGUI),
                    new NamedAction("Enchantment", EnchantmentEditor.OnGUI),
#if false
                    new NamedAction("Playground", () => Playground.OnGUI()),
#endif
                    new NamedAction("Search 'n Pick", SearchAndPick.OnGUI),
                    new NamedAction("Crusade", CrusadeEditor.OnGUI),
                    new NamedAction("Armies", ArmiesEditor.OnGUI),
                    new NamedAction("Events/Decrees", EventEditor.OnGUI),
#if DEBUG
                    new NamedAction("Gambits (AI)", BraaainzEditor.OnGUI),
#endif
                    new NamedAction("Etudes", EtudesEditor.OnGUI),
                    new NamedAction("Quests", QuestEditor.OnGUI),
                    new NamedAction("Dialog & NPCs", DialogAndNPCs.OnGUI),
                    new NamedAction("Saves", GameSavesBrowser.OnGUI),
                    new NamedAction("Achievements", AchievementsUnlocker.OnGUI),
                    new NamedAction("Patch Tool", PatchToolUIManager.OnGUI),
                    new NamedAction("Settings", SettingsUI.OnGUI)};
        private static int partyTabID = -1;
        public static bool Enabled;
        public static bool IsModGUIShown = false;
        public static bool freshlyLaunched = true;
        public static bool NeedsActionInit = true;
        private static bool _needsResetGameUI = false;
        private static bool _resetRequested = false;
        private static DateTime _resetRequestTime = DateTime.Now;
        public static bool resetExtraCameraAngles = false;
        public static void SetNeedsResetGameUI() {
            _resetRequested = true;
            _resetRequestTime = DateTime.Now;
            Mod.Debug($"resetRequested - {_resetRequestTime}");
        }
        public static bool IsInGame => Game.Instance.CurrentMode != GameModeType.None || Game.Instance?.LevelUpController?.Unit != null;
        private static Exception _caughtException = null;

        public static List<GameObject> Objects;
        private static void FindPatchesWithoutGuardClause() {
            return;
            foreach (var type in typeof(Main).Assembly.GetTypes()) {
                if (type.GetCustomAttributes<HarmonyPatch>().FirstOrDefault() != null) {
                    foreach (var method in type.GetMethods()) {
                        System.Attribute CustomAttribute = method.GetCustomAttributes<HarmonyPrefix>().FirstOrDefault();
                        CustomAttribute ??= method.GetCustomAttributes<HarmonyPostfix>().FirstOrDefault();
                        CustomAttribute ??= method.GetCustomAttributes<HarmonyFinalizer>().FirstOrDefault();
                        CustomAttribute ??= method.GetCustomAttributes<HarmonyTranspiler>().FirstOrDefault();
                        List<string> names = ["Prefix", "Postfix", "Transpiler", "Finalizer"];
                        if (CustomAttribute != null || names.Contains(method.Name)) {
                            var foundSettings = false;
                            foreach (var inst in PatchProcessor.GetCurrentInstructions(method)) {
                                if (inst.opcode == OpCodes.Ldfld 
                                    && ((inst.operand is FieldInfo field && field.DeclaringType == typeof(Settings))
                                    || inst.Calls(AccessTools.Method(typeof(MultipleClasses), nameof(MultipleClasses.IsAvailable))))) {
                                    foundSettings = true;
                                    break;
                                }
                            }
                            if (!foundSettings) {
                                Mod.Log($"Found unconditional patch method: {type.Name}.{method.Name}");
                            }
                        }
                    }
                }
            }
        }
        private static bool Load(UnityModManager.ModEntry modEntry) {
            try {
                Settings = UnityModManager.ModSettings.Load<Settings>(modEntry);

                if (Settings.toggleIntegrityCheck) {
                    modEntry.Logger.Log("Starting Integrity Check.");
                    if (IntegrityChecker.Check(modEntry.Logger)) {
                        modEntry.Logger.Log("Integrity Check succeeded.");
                    } else {
                        modEntry.Info.DisplayName = "ToyBox" + " Checksum verification failed!".localize().Yellow().Bold().SizePercent(80) + "\nMod files are likely corrupted...".localize().Yellow().Bold().SizePercent(50);
                        if (Settings.updateOnChecksumFail) {
                            if (Updater.Update(modEntry, true, true)) {
                                modEntry.Info.DisplayName = "ToyBox" + " Restart the game to finish the update!".localize().Green().Bold().SizePercent(80);
                                return false;
                            }
                        }
                        if (Settings.disableOnChecksumFail) {
                            modEntry.Info.DisplayName = "ToyBox" + " Checksum verification failed!".localize().Red().Bold().SizePercent(80);
                            return false;
                        }
                    }
                }

                if (Settings.toggleVersionCompatability) {
                    if (VersionChecker.IsGameVersionSupported(modEntry.Version, modEntry.Logger, LinkToIncompatibilitiesFile)) {
                        modEntry.Logger.Log("Compatability Check succeeded");
                    } else {
                        modEntry.Logger.Log("Fatal! The current Game Version has known incompatabilities with your current ToyBox version! Please Update.");
                        if (Settings.shouldTryUpdate) {
                            modEntry.Info.DisplayName = "ToyBox" + " Trying to update the mod...".localize().Red().Bold().SizePercent(80);
                            if (Updater.Update(modEntry, true)) {
                                modEntry.Info.DisplayName = "ToyBox" + " Restart the game to finish the update!".localize().Green().Bold().SizePercent(80);
                                return false;
                            }
                        }
                        modEntry.Info.DisplayName = "ToyBox" + " Update the mod manually!".localize().Red().Bold().SizePercent(100);
                        return false;
                    }
                }

                if (Settings.toggleAlwaysUpdate) {
                    modEntry.Logger.Log("Auto Updater enabled, trying to update...");
                    if (Updater.Update(modEntry)) {
                        modEntry.Info.DisplayName = "ToyBox" + " Restart the game to finish the update!".localize().Green().Bold().SizePercent(40);
                    }
                }
#if DEBUG
                modEntry.OnUnload = OnUnload;
#endif
                ModEntry = modEntry;
                _modId = modEntry.Info.Id;

                Mod.OnLoad(modEntry);
                UIHelpers.OnLoad();
                SettingsDefaults.InitializeDefaultDamageTypes();


                HarmonyInstance = new Harmony(modEntry.Info.Id);
                HarmonyInstance.PatchAll(Assembly.GetExecutingAssembly());

                LocalizationManager.Enable();

                FindPatchesWithoutGuardClause();

                modEntry.OnToggle = OnToggle;
                modEntry.OnShowGUI = OnShowGUI;
                modEntry.OnHideGUI = OnHideGUI;
                modEntry.OnGUI = OnGUI;
                modEntry.OnUpdate = OnUpdate;
                modEntry.OnSaveGUI = OnSaveGUI;
                Objects = new List<GameObject>();
                KeyBindings.OnLoad(modEntry);
                multiclassMod = new Multiclass.MulticlassMod();
                HumanFriendlyStats.EnsureFriendlyTypesContainAll();
                Mod.logLevel = Settings.loggingLevel;
                Mod.InGameTranscriptLogger = text => {
                    Mod.Log("CombatLog - " + text);
                    var message = new CombatLogMessage("ToyBox".Blue() + " - " + text, Color.black, PrefixIcon.RightArrow);
                    var messageLog = LogThreadService.Instance.m_Logs[LogChannelType.Common].FirstOrDefault(x => x is MessageLogThread);
                    var tacticalCombatLog = LogThreadService.Instance.m_Logs[LogChannelType.TacticalCombat].FirstOrDefault(x => x is MessageLogThread);
                    using (GameLogContext.Scope) {
                        messageLog?.AddMessage(message);
                        tacticalCombatLog?.AddMessage(message);
                    }
                };
            } catch (Exception e) {
                Mod.Error(e);
                HarmonyInstance.UnpatchAll(modEntry.Info.Id);
                return false;
            }
            return true;
        }
#if DEBUG
        private static bool OnUnload(UnityModManager.ModEntry modEntry) {
            foreach (var obj in Objects) {
                UnityEngine.Object.DestroyImmediate(obj);
            }
            BlueprintExtensions.ResetCollationCache();
            HarmonyInstance.UnpatchAll(_modId);
            EnhancedInventory.OnUnload();
            NeedsActionInit = true;
            return true;
        }
#endif
        private static bool OnToggle(UnityModManager.ModEntry modEntry, bool value) {
            Enabled = value;
            return true;
        }

        private static void ResetGUI(UnityModManager.ModEntry modEntry) {
            Settings = UnityModManager.ModSettings.Load<Settings>(modEntry);
            Settings.searchText = "";
            Settings.searchLimit = 100;
            Mod.ModKitSettings.browserSearchLimit = 25;
            ModKitSettings.Save();
            BagOfTricks.ResetGUI();
            EnhancedCamera.ResetGUI();
            LevelUp.ResetGUI();
            PartyEditor.ResetGUI();
            CrusadeEditor.ResetGUI();
            CharacterPicker.ResetGUI();
            SearchAndPick.ResetGUI();
            QuestEditor.ResetGUI();
            BlueprintExtensions.ResetCollationCache();
            _caughtException = null;
        }
        private static bool IsFirstOnGUI = true;
        private static bool IsDumpingBin = false;
        private static void Dump(List<SimpleBlueprint> bps) {
            return;
            using (FileStream fileStream = new FileStream("Wow.bbp", FileMode.Create, FileAccess.Write)) {
                using (BinaryWriter binaryWriter = new BinaryWriter(fileStream, Encoding.UTF8, true)) {
                    int blueprintCount = bps.Count;
                    long tocSize = 4 + (blueprintCount * 20);
                    fileStream.Seek(tocSize, SeekOrigin.Begin);

                    var primitiveSerializer = new PrimitiveSerializer(binaryWriter, UnityObjectConverter.AssetList, false);
                    var packSerializer = new ReflectionBasedSerializer(primitiveSerializer);

                    List<BlueprintCacheEntry> savedEntries = new List<BlueprintCacheEntry>(blueprintCount);
                    List<BlueprintGuid> savedGuids = new List<BlueprintGuid>(blueprintCount);

                    foreach (var bpR in bps) {
                        var bp = bpR;
                        BlueprintGuid guid = bp.AssetGuid;
                        uint currentOffset = (uint)fileStream.Position;
                        packSerializer.Blueprint(ref bp);

                        savedGuids.Add(guid);
                        savedEntries.Add(new BlueprintCacheEntry {
                            Offset = currentOffset,
                            Blueprint = bp
                        });
                    }

                    fileStream.Seek(0, SeekOrigin.Begin);
                    binaryWriter.Write(blueprintCount);
                    for (int i = 0; i < blueprintCount; i++) {
                        byte[] guidBytes = savedGuids[i].ToByteArray();
                        if (guidBytes.Length != 16) {
                            throw new Exception($"GUID TO BYTEARRAY is {guidBytes.Length}");
                        }
                        binaryWriter.Write(guidBytes, 0, 16);
                        binaryWriter.Write(savedEntries[i].Offset);
                    }
                }
            }
        }
        private static void OnGUI(UnityModManager.ModEntry modEntry) {
            if (IsFirstOnGUI) {
                IsFirstOnGUI = false;
                Glyphs.CheckGlyphSupport();
            }
            if (!Enabled) return;
            IsModGUIShown = true;

            if (Settings.hasSeenUpdatePage) {
                if (!IsInGame) {
                    Label("ToyBox has limited functionality from the main menu".localize().Yellow().Bold());
                }
                if (!IsWide) {
                    using (HorizontalScope()) {
                        ActionButton("Maximize Window".localize(), Actions.MaximizeModWindow);
                        Label(("Note ".Magenta().Bold() + "ToyBox was designed to offer the best user experience at widths of 1920 or higher. Please consider increasing your resolution up of at least 1920x1080 (ideally 4k) and go to Unity Mod Manager 'Settings' tab to change the mod window width to at least 1920.  Increasing the UI scale is nice too when running at 4k".Orange().Bold()).localize());
                    }
                }
                /*
                UI.ActionButton("Create BpBin file with modded bps", () => {
                    BlueprintLoader.Shared.GetBlueprints();
                    IsDumpingBin = true;
                });
                if (IsDumpingBin) {
                    var bps = BlueprintLoader.Shared.GetBlueprints();
                    if (bps is { Count: > 0 } notnull) {
                        IsDumpingBin = false;
                        Dump(bps);
                    }
                }
                */
                try {
                    var e = Event.current;
                    userHasHitReturn = e.keyCode == KeyCode.Return;
                    focusedControlName = GUI.GetNameOfFocusedControl();
                    if (_caughtException != null) {
                        Label("ERROR".localize().Red().Bold() + ": caught exception {0}".FormatLocalized(_caughtException));
                        ActionButton("Reset".localize().Orange().Bold(), () => { ResetGUI(modEntry); }, AutoWidth());
                        return;
                    }
#if false
                using (UI.HorizontalScope()) {
                    UI.Label("Suggestions or issues click ".green(), UI.AutoWidth());
                    UI.LinkButton("here", "https://github.com/cabarius/ToyBox/issues");
                    UI.Space(50);
                    UI.Label("Chat with the Authors, Narria et all on the ".green(), UI.AutoWidth());
                    UI.LinkButton("WoTR Discord", "https://discord.gg/wotr");
                }
#endif
                    TabBar(ref Settings.selectedTab,
                        () => {
                            if (BlueprintLoader.Shared.IsLoading) {
                                Label("Blueprints".Orange().Bold() + " loading: " + BlueprintLoader.Shared.progress.ToString("P2").Cyan().Bold());
                            } else Space(25);
                        },
                        (oldTab, newTab) => {
                            if (partyTabID == -1) {
                                for (int i = 0; i < tabs.Length; i++) {
                                    if (tabs[i].action == PartyEditor.OnGUI) {
                                        partyTabID = i;
                                        break;
                                    }
                                }
                            }
                            if (partyTabID != -1) {
                                if (oldTab == partyTabID) {
                                    PartyEditor.UnloadPortraits();
                                }
                            }
                        },
                        s => s.localize(),
                        tabs
                        );
                } catch (Exception e) {
                    Console.Write($"{e}");
                    _caughtException = e;
                    ReflectionSearch.Shared.Stop();
                }
            } else {
                Label("This mod will automatically conntect to the internet for various tasks. Here are the respective options (in the future found in the Settings tab).".localize().Green().Bold(), AutoWidth());
                SettingsUI.UpdateAndVerificationGUI();
                Label("");
                bool shouldChange = false;
                Button("I understand".localize().Green().Bold(), ref shouldChange);
                Settings.hasSeenUpdatePage = shouldChange;
            }
        }

        private static void OnSaveGUI(UnityModManager.ModEntry modEntry) {
            Settings.Save(modEntry);
            ModKitSettings.Save();
        }
        private static void OnShowGUI(UnityModManager.ModEntry modEntry) {
            IsModGUIShown = true;
            EnchantmentEditor.OnShowGUI();
            ArmiesEditor.OnShowGUI();
            EtudesEditor.OnShowGUI();
            Mod.OnShowGUI();
        }

        private static void OnHideGUI(UnityModManager.ModEntry modEntry) {
            IsModGUIShown = false;
            PartyEditor.UnloadPortraits();
        }
        private static IEnumerator ResetGUI() {
            _needsResetGameUI = false;
            Game.ResetUI();
            Mod.InGameTranscriptLogger?.Invoke("ResetUI");
            // TODO - Find out why the intiative tracker comes up when I do Game.ResetUI.  The following kludge makes it go away

            var canvas = Game.Instance?.UI?.Canvas?.transform;
            //Main.Log($"canvas: {canvas}");
            var hudLayout = canvas?.transform.Find("HUDLayout");
            //Main.Log($"hudLayout: {hudLayout}");
            var initiaveTracker = hudLayout.transform.Find("Console_InitiativeTrackerHorizontalPC");
            //Main.Log($"    initiaveTracker: {initiaveTracker}");
            initiaveTracker?.gameObject?.SetActive(false);
            yield return null;
        }
        private static void OnUpdate(UnityModManager.ModEntry modEntry, float z) {
            if (Game.Instance?.Player != null) {
                var corruption = Game.Instance.Player.Corruption;
                var corruptionDisabled = (bool)corruption.Disabled;
                if (corruptionDisabled != Settings.toggleDisableCorruption) {
                    if (Settings.toggleDisableCorruption)
                        corruption.Disabled.Retain();
                    else
                        corruption.Disabled.ReleaseAll();
                }
            }
            Mod.logLevel = Settings.loggingLevel;
            if (NeedsActionInit) {
                EnhancedCamera.OnLoad();
                BagOfTricks.OnLoad();
                PhatLoot.OnLoad();
                ArmiesEditor.OnLoad();
                EnhancedInventory.OnLoad();
                NeedsActionInit = false;
            }
            //if (resetExtraCameraAngles) {
            //    Game.Instance.UI.GetCameraRig().TickRotate(); // Kludge - TODO: do something better...
            //}
            if (_resetRequested) {
                var timeSinceRequest = DateTime.Now.Subtract(_resetRequestTime).TotalMilliseconds;
                //Main.Log($"timeSinceRequest - {timeSinceRequest}");
                if (timeSinceRequest > 1000) {
                    Mod.Debug($"resetExecuted - {timeSinceRequest}".Cyan());
                    _needsResetGameUI = true;
                    _resetRequested = false;
                }
            }
            if (_needsResetGameUI) {
#if true
                MainThreadDispatcher.StartCoroutine(ResetGUI());
#endif
            }
            var currentMode = Game.Instance.CurrentMode;
            if (IsModGUIShown || Event.current == null || !Event.current.isKey) return;
            KeyBindings.OnUpdate();
            if (IsInGame
                && Settings.toggleTeleportKeysEnabled
                && (currentMode == GameModeType.Default
                    || currentMode == GameModeType.Pause
                    || currentMode == GameModeType.GlobalMap
                    )
                ) {
                if (UIUtility.IsGlobalMap()) {
                    if (KeyBindings.IsActive("TeleportParty"))
                        Teleport.TeleportPartyOnGlobalMap();
                }
                if (KeyBindings.IsActive("TeleportMain"))
                    Teleport.TeleportUnit(Shodan.MainCharacter, Utils.PointerPosition());
                if (KeyBindings.IsActive("TeleportSelected"))
                    Teleport.TeleportSelected();
                if (KeyBindings.IsActive("TeleportParty"))
                    Teleport.TeleportParty();
            }
        }
    }
}