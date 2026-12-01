using HarmonyLib;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Items;
using Kingmaker.Blueprints.Root;
using Kingmaker.Blueprints.Root.Strings;
using Kingmaker.Controllers.Dialog;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.Designers.EventConditionActionSystem.Conditions;
using Kingmaker.DialogSystem;
using Kingmaker.DialogSystem.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.Enums;
using Kingmaker.Kingdom;
using Kingmaker.Kingdom.Actions;
using Kingmaker.Kingdom.Blueprints;
using Kingmaker.Kingdom.Tasks;
using Kingmaker.Kingdom.UI;
using Kingmaker.Localization;
using Kingmaker.PubSubSystem;
using Kingmaker.RandomEncounters;
using Kingmaker.Settings;
using Kingmaker.UI.Common;
using Kingmaker.UI.Dialog;
using Kingmaker.UI.GlobalMap;
using Kingmaker.UI.Kingdom;
using Kingmaker.UI.MVVM._PCView.Dialog.Dialog;
using Kingmaker.UI.MVVM._VM.Tooltip.Utils;
using Kingmaker.UI.Tooltip;
using Kingmaker.UnitLogic.Alignments;
using Kingmaker.Utility;
using ModKit;
using Owlcat.Runtime.UI.Tooltips;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ToyBox {
    internal static class PreviewManager {
        public static Settings Settings => Main.Settings;
        public static Player player => Game.Instance.Player;
        private static GameDialogsSettings DialogSettings => SettingsRoot.Game.Dialogs;

        public static KingdomStats.Changes CalculateEventResult(KingdomEvent kingdomEvent, EventResult.MarginType margin, AlignmentMaskType alignment, LeaderType leaderType) {
            var checkMargin = EventResult.MarginToInt(margin);
            var result = new KingdomStats.Changes();
            var m_TriggerChange = Traverse.Create(kingdomEvent).Field("m_TriggerChange").GetValue<KingdomStats.Changes>();
            var m_SuccessCount = Traverse.Create(kingdomEvent).Field("m_SuccessCount").GetValue<int>();
            var blueprintKingdomEvent = kingdomEvent.EventBlueprint as BlueprintKingdomEvent;
            if (blueprintKingdomEvent && blueprintKingdomEvent.UnapplyTriggerOnResolve && m_TriggerChange != null) {
                result.Accumulate(m_TriggerChange.Opposite(), 1);
            }
            var resolutions = kingdomEvent.EventBlueprint.Solutions.GetResolutions(leaderType);
            if (resolutions == null) resolutions = Array.Empty<EventResult>();
            foreach (var eventResult in resolutions) {
                var validConditions = eventResult.Condition == null; // || eventResult.Condition.Check(kingdomEvent.GetKingdomEventData());
                if (eventResult.MatchesMargin(checkMargin) && (alignment & eventResult.LeaderAlignment) != AlignmentMaskType.None && validConditions) {
                    result.Accumulate(eventResult.StatChanges, 1);
                    m_SuccessCount += eventResult.SuccessCount;
                }
            }
            if (checkMargin >= 0 && blueprintKingdomEvent != null) {
                result.Accumulate((KingdomStats.Type)leaderType, Game.Instance.BlueprintRoot.Kingdom.StatIncreaseOnEvent);
            }
            var willBeFinished = true;
            if (blueprintKingdomEvent != null && blueprintKingdomEvent.IsRecurrent) {
                willBeFinished = m_SuccessCount >= blueprintKingdomEvent.Solutions.GetSuccessCount(leaderType);
            }
            if (willBeFinished) {
                var eventFinalResults = kingdomEvent.EventBlueprint.GetComponent<EventFinalResults>();
                if (eventFinalResults != null && eventFinalResults.Results != null) {
                    foreach (var eventResult in eventFinalResults.Results) {
                        var validConditions = eventResult.Condition == null; // || eventResult.Condition.Check(kingdomEvent.EventBlueprint);
                        if (eventResult.MatchesMargin(checkMargin) && (alignment & eventResult.LeaderAlignment) != AlignmentMaskType.None && validConditions) {
                            result.Accumulate(eventResult.StatChanges, 1);
                        }
                    }
                }
            }
            return result;

        }

        private static string FormatResult(KingdomEvent kingdomEvent, EventResult.MarginType margin, AlignmentMaskType alignment, LeaderType leaderType) {
            var text = "";
            var statChanges = CalculateEventResult(kingdomEvent, margin, alignment, leaderType);
            var statChangesText = statChanges.ToStringWithPrefix(" ");
            text += string.Format("{0}:{1}",
                $"ToyBox.Crusade.Outcome.{margin}".localize(margin.ToString()),
                statChangesText == "" ? " No Change".localize() : statChangesText);
            //TODO: Solution for presenting actions
            text += "\n";
            return text;
        }

        private static List<Tuple<BlueprintCueBase, int, GameAction[], AlignmentShift>> CollateAnswerData(BlueprintAnswer answer, out bool isRecursive) {
            var cueResults = new List<Tuple<BlueprintCueBase, int, GameAction[], AlignmentShift>>();
            var toCheck = new Queue<Tuple<BlueprintCueBase, int>>();
            isRecursive = false;
            var visited = new HashSet<BlueprintAnswerBase> { };
            visited.Add(answer);
            if (answer.NextCue.Cues.Count > 0) {
                toCheck.Enqueue(new Tuple<BlueprintCueBase, int>(answer.NextCue.Cues[0], 1));
            }
            cueResults.Add(new Tuple<BlueprintCueBase, int, GameAction[], AlignmentShift>(
                                   null,
                                   0,
                                   answer.OnSelect.Actions,
                                   answer.AlignmentShift
                               ));
            while (toCheck.Count > 0) {
                var item = toCheck.Dequeue();
                var cueBase = item.Item1;
                var currentDepth = item.Item2;
                if (currentDepth > 20) break;
                if (cueBase is BlueprintCue cue) {
                    cueResults.Add(new Tuple<BlueprintCueBase, int, GameAction[], AlignmentShift>(
                                           cue,
                                           currentDepth,
                                           cue.OnShow.Actions.Concat(cue.OnStop.Actions).ToArray(),
                                           cue.AlignmentShift
                                       ));
                    if (cue.Answers.Count > 0) {
                        var subAnswer = cue.Answers[0].Get();
                        if (visited.Contains(subAnswer)) {
                            isRecursive = true;
                            break;
                        }
                        visited.Add(subAnswer);
                    }
                    if (cue.Continue.Cues.Count > 0) {
                        toCheck.Enqueue(new Tuple<BlueprintCueBase, int>(cue.Continue.Cues[0], currentDepth + 1));
                    }
                } else
                    if (cueBase is BlueprintBookPage page) {
                    cueResults.Add(new Tuple<BlueprintCueBase, int, GameAction[], AlignmentShift>(
                                           page,
                                           currentDepth,
                                           page.OnShow.Actions,
                                           null
                                       ));
                    if (page.Answers.Count > 0) {
                        var subAnswer = page.Answers[0].Get();
                        if (visited.Contains(subAnswer)) {
                            isRecursive = true;
                            break;
                        }
                        visited.Add(subAnswer);
                        if (page.Answers[0].Get() is BlueprintAnswersList) break;
                    }
                    if (page.Cues.Count > 0) {
                        foreach (var c in page.Cues)
                            if (c.Get().CanShow())
                                toCheck.Enqueue(new Tuple<BlueprintCueBase, int>(c, currentDepth + 1));
                    }
                } else
                        if (cueBase is BlueprintCheck check) {
                    cueResults.Add(new Tuple<BlueprintCueBase, int, GameAction[], AlignmentShift>(
                        check, currentDepth, Array.Empty<GameAction>(), null));
                    toCheck.Enqueue(new Tuple<BlueprintCueBase, int>(check.Success, currentDepth + 1));
                    toCheck.Enqueue(new Tuple<BlueprintCueBase, int>(check.Fail, currentDepth + 1));
                } else
                            if (cueBase is BlueprintCueSequence sequence) {
                    foreach (var c in sequence.Cues)
                        if (c.Get().CanShow())
                            toCheck.Enqueue(new Tuple<BlueprintCueBase, int>(c, currentDepth + 1));
                    if (sequence.Exit != null) {
                        var exit = sequence.Exit;
                        if (exit.Answers.Count > 0) {
                            var subAnswer = exit.Answers[0];
                            if (visited.Contains(subAnswer)) {
                                isRecursive = true;
                                break;
                            }
                            visited.Add(subAnswer);
                            if (exit.Continue.Cues.Count > 0) {
                                toCheck.Enqueue(new Tuple<BlueprintCueBase, int>(exit.Continue.Cues[0], currentDepth + 1));
                            }
                        }
                    }
                } else {
                    break;
                }
            }
            return cueResults;
        }

        public static string GetFixedAnswerString(BlueprintAnswer answer, string bind, int index) {
            var flag = Game.Instance.DialogController.Dialog.Type == DialogType.Book;
            string checkFormat = (!flag) ? UIDialog.Instance.AnswerStringWithCheckFormat : UIDialog.Instance.AnswerStringWithCheckBeFormat;
            var text = string.Empty;
            if (DialogSettings.ShowSkillcheckDC) {
                text = answer.SkillChecksDC.Aggregate(string.Empty,
                                                      (string current, SkillCheckDC skillCheck) => current
                                                                                                   + string.Format(checkFormat,
                                                                                                                   UIUtility.PackKeys(new object[] {
                                                                                                                       TooltipType.SkillcheckDC,
                                                                                                                       skillCheck.StatType
                                                                                                                   }),
                                                                                                                   LocalizedTexts.Instance.Stats.GetText(skillCheck.StatType),
                                                                                                                   skillCheck.ValueDC));
            }
            if (DialogSettings.ShowAlignmentRequirements && answer.AlignmentRequirement != AlignmentComponent.None) {
                text = string.Format(UIDialog.Instance.AlignmentRequirementFormat, UIUtility.GetAlignmentRequirementText(answer.AlignmentRequirement)) + text;
            }
            if (answer.HasShowCheck) {
                text = string.Format(UIDialog.Instance.AnswerShowCheckFormat, LocalizedTexts.Instance.Stats.GetText(answer.ShowCheck.Type), text);
            }
            if (DialogSettings.ShowAlignmentShiftsInAnswer && answer.AlignmentRequirement == AlignmentComponent.None && answer.AlignmentShift.Value > 0 && DialogSettings.ShowAlignmentShiftsInAnswer) {
                text = string.Format(UIDialog.Instance.AligmentShiftedFormat, UIUtility.GetAlignmentShiftDirectionText(answer.AlignmentShift.Direction)) + text;
            }
            var stringByBinding = UIKeyboardTexts.Instance.GetStringByBinding(Game.Instance.Keyboard.GetBindingByName(bind));
            return string.Format(UIDialog.Instance.AnswerDialogueFormat,
                                 (!stringByBinding.Empty()) ? stringByBinding : index.ToString(),
                                 text + ((!text.Empty()) ? " " : string.Empty) + answer.DisplayText);
        }


        public static string ResultsText(this BlueprintCue cue) {
            if (cue == null) return "";
            var actions = cue.OnShow.Actions.Concat(cue.OnStop.Actions).ToArray();
            var alignment = cue.AlignmentShift;
            var text = "";
            if (actions.Length > 0) {
                var result = PreviewUtilities.FormatActions(actions);
                if (result == "") result = "EmptyAction".localize();
                text += $" \n<size=75%>[{result}]</size>";
            }
            if (alignment != null && alignment.Value > 0) {
                text += " \n<size=75%>[AlignmentShift {0} by {1} - {2}]</size>"
                    .FormatLocalized(AlignmentDirectionCaption(alignment.Direction), alignment.Value, alignment.Description);
            }
            return text;
        }

        public static string ResultsText(this BlueprintAnswer answer) {
            var text = "";
            var answerData = CollateAnswerData(answer, out var isRecursive);
            if (isRecursive) {
                text += " <size=75%>[Repeats]</size>".localize();
            }
            var results = new List<string>();
            foreach (var data in answerData) {
                var cue = data.Item1;
                var depth = data.Item2;
                var actions = data.Item3;
                var alignment = data.Item4;
                var line = new List<string>();
                if (actions.Length > 0) {
                    line.AddRange(actions.SelectMany(action => PreviewUtilities.FormatActionAsList(action)
                                                                               .Select(actionText => actionText == "" ? "EmptyAction".localize() : actionText)));
                }
                if (alignment != null && alignment.Value > 0) {
                    line.Add("AlignmentShift({0}, {1}, {2})".FormatLocalized(
                        AlignmentDirectionCaption(alignment.Direction), alignment.Value, alignment.Description));
                }
                if (cue is BlueprintCheck check) {
                    var hidden = $"ToyBox.Preview.Hidden.{check.Hidden}".localize(check.Hidden.ToString());
                    var stat = Game.Instance?.BlueprintRoot?.LocalizedTexts?.Stats?.GetText(check.Type)?.ToString();
                    var statKey = check.Type.ToString();
                    // A future check can run after actions that change its condition-based modifiers.
                    var format = check.DCModifiers?.Any() == true
                        ? "Check({0}, base DC {1}, hidden {2})"
                        : "Check({0}, DC {1}, hidden {2})";
                    line.Add(format.FormatLocalized(
                        BlueprintExtensions.HasUsableGameText(stat) ? stat : statKey.localize(statKey), check.DC, hidden));
                }
                if (line.Count > 0) results.Add($"{depth}: {line.Join()}");
            }
            if (results.Count > 0) text += $" \v<size=75%>[{results.Join()}]</size>";
            return text;
        }

        private static string AlignmentDirectionCaption(AlignmentShiftDirection direction) {
            var key = direction.ToString();
            var alignment = Game.Instance?.BlueprintRoot?.LocalizedTexts?.UserInterfacesText?.Alignment;
            var text = alignment == null || !Enum.IsDefined(typeof(AlignmentShiftDirection), direction)
                ? null : UIUtility.GetAlignmentShiftDirectionText(direction)?.ToString();
            return BlueprintExtensions.HasUsableGameText(text) ? text : key.localize(key);
        }

        internal static string AlignmentMaskCaption(AlignmentMaskType mask) {
            return string.Join(", ", mask.ToString().Split(',').Select(part => {
                var key = part.Trim();
                return Enum.TryParse<AlignmentShiftDirection>(key, out var direction) &&
                       Enum.IsDefined(typeof(AlignmentShiftDirection), key)
                    ? AlignmentDirectionCaption(direction)
                    : key.localize(key);
            }));
        }

        [HarmonyPatch(typeof(UIConsts), nameof(UIConsts.GetAnswerString))]
        private static class UIConsts_GetAnswerString_Patch {
            
            // Dialog preview can make some text selections unable to be used, this is primarily (only?) seen in the Act 1 end
            // Where these answers bloat the screen. We've seen a ton of reports about this prior
            private static string[] AnswersToNotShowPreviews =
                [ 
                    "c40a489a789198d4691b71c96f7d49ae", "8290a5228f71de247b0d7ce520ab37cf", "91a0b72bdcd5809409760cb25ad7d8c3",
                    "5a764481cc299b545adaee85b07dd627", "918fc34e4155c54418644827bf1d6e98"
                ];
            
            private static void Postfix(ref string __result, BlueprintAnswer answer, string bind, int index) {
                try {
                    if (!Main.Enabled) return;
                    if (Main.Settings.previewAlignmentRestrictedDialog && !answer.IsAlignmentRequirementSatisfied) {
                        __result = GetFixedAnswerString(answer, bind, index);
                    }
                    if (!Main.Settings.previewDialogResults) return;
                    if (AnswersToNotShowPreviews.Contains(answer.AssetGuidThreadSafe)) return;
                    var text = answer.ResultsText();
                    if (Settings.previewDialogConditions) {
                        var conditions = PreviewUtilities.FormatConditionsAsList(answer);
                        var conditionsText = string.Join("\v", conditions);
                        if (!text.IsNullOrEmpty() && conditions.Any())
                            __result += $"<size=75%>\v[{conditionsText}]\v{text}</size>";
                        else if (!text.IsNullOrEmpty())
                            __result += $"<size=75%>{text}</size>";
                        else if (conditions.Any())
                            __result += $"\v<size=75%>[{conditionsText}]</size>";
                    } else if (!text.IsNullOrEmpty())
                        __result += $"<size=75%>{text}</size>";
                } catch (Exception ex) {
                    Mod.Error(ex);
                }
            }
        }

        [HarmonyPatch(typeof(DialogCurrentPart), nameof(DialogCurrentPart.Fill))]
        private static class DialogCurrentPart_Fill_Patch {
            private static void Postfix(DialogCurrentPart __instance) {
                try {
                    if (!Main.Enabled) return;
                    if (!Main.Settings.previewDialogResults) return;
                    var cue = Game.Instance.DialogController.CurrentCue;
                    var text = cue.ResultsText();
                    __instance.DialogPhrase.text += text;
                } catch (Exception ex) {
                    Mod.Error(ex);
                }
            }
        }

        [HarmonyPatch(typeof(KingdomUIEventWindow), nameof(KingdomUIEventWindow.SetHeader))]
        private static class KingdomUIEventWindow_SetHeader_Patch {
            private static void Postfix(KingdomUIEventWindow __instance, KingdomEventUIView kingdomEventView) {
                try {
                    if (!Main.Enabled) return;
                    if (!Main.Settings.previewEventResults) return;
                    if (kingdomEventView.Task == null || kingdomEventView.Task.Event == null) {
                        return; //Task is null on event results;
                    }
                    //Calculate results for current leader
                    var solutionText = Traverse.Create(__instance).Field("m_Description").GetValue<TextMeshProUGUI>();
                    solutionText.text += "\n";
                    var leader = kingdomEventView.Task.AssignedLeader;
                    if (leader == null) {
                        solutionText.text += "<size=75%>Select a leader to preview results</size>".localize();
                        return;
                    }
                    var blueprint = kingdomEventView.Blueprint;
                    var solutions = blueprint.Solutions;
                    var resolutions = solutions.GetResolutions(leader.Type);
                    solutionText.text += "<size=75%>";
                    //Calculate best result
                    var bestResult = 0;
                    KingdomStats.Changes bestEventResult = null;
                    LeaderType bestLeader = 0;
                    AlignmentMaskType bestAlignment = 0;
                    foreach (var solution in solutions.Entries) {
                        if (!solution.CanBeSolved) continue;
                        foreach (var alignmentMask in solution.Resolutions.Select(s => s.LeaderAlignment).Distinct()) {
                            var eventResult = CalculateEventResult(kingdomEventView.Task.Event, EventResult.MarginType.GreatSuccess, alignmentMask, solution.Leader);
                            var sum = 0;
                            for (var i = 0; i < 10; i++) sum += eventResult[(KingdomStats.Type)i];
                            if (sum > bestResult) {
                                bestResult = sum;
                                bestLeader = solution.Leader;
                                bestEventResult = eventResult;
                                bestAlignment = alignmentMask;
                            }
                        }
                    }

                    if (bestEventResult != null) {
                        solutionText.text += "<size=50%>\n<size=75%>";
                        var leaderName = $"ToyBox.Crusade.Leader.{bestLeader}".localize(bestLeader.ToString());
                        solutionText.text += "Best Result: Leader ".localize() + leaderName
                            + " - Alignment ".localize() + AlignmentMaskCaption(bestAlignment) + "\n";
#if false
                        if (bestLeader == leader.Type && (leaderAlignmentMask & bestAlignment) != AlignmentMaskType.None) {
                            solutionText.text += "<color=#308014>";
                        }
                        else {
                            solutionText.text += "<color=#808080>";
                        }
#else
                        solutionText.text += "<color=#808080>";
#endif
                        solutionText.text += FormatResult(kingdomEventView.Task.Event, EventResult.MarginType.GreatSuccess, bestAlignment, bestLeader);
                        solutionText.text += "</color>";
                    }
                    solutionText.text += "</size>";
                } catch (Exception ex) {
                    Mod.Error(ex);
                }
            }
        }

        [HarmonyPatch(typeof(GlobalMapRandomEncounterController), nameof(GlobalMapRandomEncounterController.OnRandomEncounterStarted))]
        private static class GlobalMapRandomEncounterController_OnRandomEncounterStarted_Patch {
            private static AccessTools.FieldRef<GlobalMapRandomEncounterController, TextMeshProUGUI> m_DescriptionRef;

            private static bool Prepare() {
                m_DescriptionRef = Accessors.CreateFieldRef<GlobalMapRandomEncounterController, TextMeshProUGUI>("m_Description");
                return true;
            }

            private static void Postfix(GlobalMapRandomEncounterController __instance, ref CombatRandomEncounterData encounter) {
                try {
                    if (!Main.Enabled) return;
                    if (Main.Settings.previewRandomEncounters) {
                        var blueprint = encounter.Blueprint;
                        var type = $"ToyBox.Encounter.Type.{blueprint.Type}".localize(blueprint.Type.ToString());
                        var text = "\n<size=70%>Name: {0}\nType: {1}\nAvoidance DC: {2}</size>"
                            .FormatLocalized(blueprint.Name, type, blueprint.AvoidDC);
                        m_DescriptionRef(__instance).text += text;
                    }
                } catch (Exception ex) {
                    Mod.Error(ex);
                }
            }
        }

        [HarmonyPatch(typeof(KingdomUIEventWindowFooterSolution), nameof(KingdomUIEventWindowFooterSolution.Initialize))]
        private static class KingdomUIEventWindowFooter_Initialize_Patch {
            private static bool Prefix(KingdomUIEventWindowFooterSolution __instance,
                                        EventSolution eventSolution,
                                        UnityAction<bool> onToggle,
                                        ToggleGroup toggleGroup,
                                        bool isOn = false) {

                bool showResults = Settings.previewDialogResults || Settings.previewEventResults;
                if (!showResults && !Settings.toggleIgnoreEventSolutionRestrictions) return true;
                bool showRestrictions = (Settings.toggleIgnoreEventSolutionRestrictions || Settings.previewDialogResults) && !Settings.toggleHideEventSolutionRestrictionsPreview;
                __instance.gameObject.SetActive(true);
                __instance.EventSolution = eventSolution;
                __instance.Toggle.group = toggleGroup;
                __instance.Toggle.onValueChanged.RemoveAllListeners();
                __instance.Toggle.onValueChanged.AddListener(onToggle);
                var extraText = "";
                var isAvail = eventSolution.IsAvail || Settings.toggleIgnoreEventSolutionRestrictions;
                var color = eventSolution.IsAvail ? "#005800><b>" : "#800000>";
                if (showResults || showRestrictions) {
                    if (eventSolution.m_AvailConditions.HasConditions && showRestrictions) {
                        if (Settings.toggleIgnoreEventSolutionRestrictions && !eventSolution.IsAvail)
                            extraText += "\n<color=#005800><b>[Overridden]:</b></color> ".localize();
                        else
                            extraText += $"\n";
                        extraText += $"<color={color}[{string.Join(", ", eventSolution.m_AvailConditions.Conditions.Select(c => c.GetCaption())).MergeSpaces(true)}]</b></color>";
                    }
                    if (eventSolution.m_SuccessEffects.Actions.Length > 0 && showResults)
                        extraText += $"\n[{string.Join(", ", eventSolution.m_SuccessEffects.Actions.Select(c => c.GetCaption())).MergeSpaces(true)}]";
                }
                if (isAvail) {
                    if (extraText.Length > 0)
                        __instance.m_TextLabel.text = $"{eventSolution.SolutionText}<size=75%>{extraText}</size>";
                    else
                        __instance.m_TextLabel.text = (string)eventSolution.SolutionText;
                } else if (eventSolution.UnavailingBehaviour == UnavailingBehaviour.ShowPlaceholder) {
                    if (extraText.Length > 0)
                        __instance.m_TextLabel.text = $"{eventSolution.UnavailingPlaceholder}<size=75%>{extraText}</size>";
                    else
                        __instance.m_TextLabel.text = (string)eventSolution.UnavailingPlaceholder;
                } else
                    __instance.gameObject.SetActive(false);
                __instance.Toggle.interactable = isAvail;
                __instance.Toggle.isOn = isOn;
                __instance.m_Disposable?.Dispose();
                __instance.m_Disposable = __instance.m_TextLabel.SetLinkTooltip();
                return false;
            }
        }
        public static string PreviewText(this EventSolution solution) {
            var result = "";
            result += solution.SolutionText.ToString(); // add main solution string
            if (solution.m_SuccessEffects.Actions.Length > 0
                && solution.m_SuccessEffects.Actions.FindOrDefault(act => act is AddItemToPlayer) is AddItemToPlayer addIntermediateItemAct) {
                var item = addIntermediateItemAct.ItemToGive;
                if (item != null) {
                    var pattern = @"<link=([^>]*)>";
                    var matches = Regex.Matches(result, pattern);
                    if (matches.Cast<Match>().FirstOrDefault()?
                        .Groups.Cast<Group>().FirstOrDefault()?
                        .Captures.Cast<Capture>().FirstOrDefault()?
                        .Value is string link) {
                        result += $" {link}[{item.Name.RarityInGame(item.Rarity())}]</link>".SizePercent(75);
                    } else
                        result += $" [{item.Name.RarityInGame(item.Rarity())}]".SizePercent(75);
                }
            }
            return result;
        }
        [HarmonyPatch(typeof(KingdomUIEventWindow), nameof(KingdomUIEventWindow.SetDescription))]
        private static class KingdomUIEventWindow_SetDescription_Patch {
            private static bool Prefix(KingdomUIEventWindow __instance, KingdomEventUIView kingdomEventView) {
                if (!Settings.previewDecreeResults && !Settings.previewRelicResults) return true;
                BlueprintKingdomEventBase blueprint = kingdomEventView.Blueprint;
                __instance.m_Description.text = blueprint.LocalizedDescription;
                __instance.m_Disposables.Add(__instance.m_Description.SetLinkTooltip(null, null, default(TooltipConfig)));
                string text = null;
                if (kingdomEventView.IsFinished) {
                    if (kingdomEventView.IsCrusadeEvent) {
                        text = __instance.m_Footer?.CurrentEventSolution?.ResultText;
                    } else {
                        text = kingdomEventView.Blueprint.DefaultResolutionDescription;
                    }
                }
                __instance.m_ResultDescription.text = text;
                __instance.m_ResultDescription.gameObject.SetActive(text != null);
                if (text != null) {
                    __instance.m_Disposables.Add(__instance.m_ResultDescription.SetLinkTooltip(null, null, default(TooltipConfig)));
                }
                BlueprintKingdomProject blueprintKingdomProject = blueprint as BlueprintKingdomProject;
                string mechanicalDescription = ((blueprintKingdomProject != null) ? blueprintKingdomProject.MechanicalDescription : null);
                if (Settings.previewDecreeResults) {
                    var eventResults = blueprintKingdomProject.Solutions.GetResolutions(blueprintKingdomProject.DefaultResolutionType);
                    if (eventResults != null) {
                        foreach (var result in eventResults) {
                            if (result.Actions?.Actions is { Length: > 0 } actions) {
                                var captions = string.Join("\n", actions.Select(c => c.GetCaption())).MergeSpaces(true);
                                mechanicalDescription += "\n<size=67%><b>Results Preview   </b>\n{0}</size>".FormatLocalized(captions);
                            }
                        }
                    }
                }
                // RelicInfo code borrowed (with permission from Rathtr) from https://www.nexusmods.com/pathfinderwrathoftherighteous/mods/200
                var projectType = kingdomEventView.ProjectBlueprint.ProjectType;
                if (Settings.previewRelicResults
                    && blueprint.ElementsArray.Find(elem => elem is KingdomActionStartEvent) is KingdomActionStartEvent e
                    && e.Event is BlueprintCrusadeEvent crusadeEvent) {
                    // this relic event starts another event on completion
                    var allRelicProjects =
                      from ev in Game.Instance.BlueprintRoot.Kingdom.KingdomProjectEvents
                      where ev.Get().ProjectType == KingdomProjectType.Relics
                      select ev.Get();

                    BlueprintCrusadeEvent subEvent = null;
                    foreach (var relicProject in allRelicProjects) {
                        if (relicProject.TriggerCondition.HasConditions &&
                            relicProject.TriggerCondition.Conditions.FirstOrDefault() is FlagUnlocked unlockedFlag) {
                            var conditionFlag = unlockedFlag.ConditionFlag;
                            if (blueprint.ElementsArray.Exists(elem
                                    => elem is KingdomActionStartEvent actE
                                       && actE.Event.ElementsArray.Exists(elem2
                                           => elem2 is UnlockFlag unlockFlag
                                           && unlockFlag.flag == conditionFlag
                                           )
                                       )
                                     && relicProject.ElementsArray.Find(elem => elem is KingdomActionStartEvent) is KingdomActionStartEvent subActionEvent
                                     && subActionEvent.Event is BlueprintCrusadeEvent subBp
                                     && subBp.EventSolutions.Length >= 1
                                     && (subEvent = subBp) != null) {
                                break;
                            }
                        }
                    }
                    var solStrings = "\n\n";
                    for (var i = 0; i < crusadeEvent.EventSolutions.Length; ++i) {
                        var sol = crusadeEvent.EventSolutions[i];
                        if (sol.IsAvail)
                            solStrings += sol.PreviewText();
                        if (subEvent != null) {
                            var finalSols = from subEventSol in subEvent.EventSolutions
                                            where subEventSol.m_AvailConditions.HasConditions && subEventSol.m_AvailConditions.Conditions[0] is FlagUnlocked flagUnlockCond && sol.m_SuccessEffects.Actions.ToList().Find(act => act is UnlockFlag) is UnlockFlag intermediateFlagUnlocked && intermediateFlagUnlocked.flag == flagUnlockCond.ConditionFlag
                                            select subEventSol;
                            if (finalSols.Count() > 1)
                                solStrings += " leads to\n".localize().SizePercent(75);
                            foreach (var endSolution in finalSols) {
                                solStrings += $"    {endSolution.PreviewText()}\n";
                            }
                        } else
                            solStrings += "\n";
                    }
                    __instance.m_Description.text += solStrings.SizePercent(87);
                }
                __instance.m_MechanicalDescription.text = mechanicalDescription;
                __instance.m_MechanicalDescription.gameObject.SetActive(mechanicalDescription != null);
                __instance.m_Disposables.Add(__instance.m_MechanicalDescription.SetLinkTooltip(null, null, default(TooltipConfig)));

                return false;
            }
        }

        /* What is this?
        [HarmonyPatch(typeof(KingdomUIEventWindow), nameof(KingdomUIEventWindow.OnClose))]
        private static class KingdomUIEventWindow_OnClose_Patch {
            private static void Prefix(KingdomUIEventWindow __instance) {
                __instance.m_MechanicalDescription.text = null;
            }
        }
        */

        [HarmonyPatch(typeof(DialogAnswerView))]
        private static class DialogAnswerViewPatch {
            [HarmonyPatch(nameof(DialogAnswerView.SetAnswer))]
            [HarmonyPrefix]
            private static bool SetAnswer(DialogAnswerView __instance, BlueprintAnswer answer) {
                if (!Settings.previewDialogResults && !Settings.toggleShowAnswersForEachConditionalResponse && !Settings.toggleMakePreviousAnswersMoreClear) return true;
                var type = Game.Instance.DialogController.Dialog.Type;
                var str = string.Format("DialogChoice{0}", (object)__instance.ViewModel.Index);
                var text = UIConsts.GetAnswerString(answer, str, __instance.ViewModel.Index);
                var isAvail = answer.CanSelect();
                if (answer.NextCue.Cues.Count == 1) {
                    var cue = answer.NextCue.Cues.Dereference<BlueprintCueBase>().FirstOrDefault();
                    var conditionText = PreviewUtilities.FormatConditions(cue.Conditions);
                    //var conditionText = $"{string.Join(", ", cue.Conditions.Conditions.Select(c => c.GetCaption()))}";
                    // the following is a kludge for toggleShowAnswersForEachConditionalResponse  to work around cases where there may be a next cue that doesn't get shown due it being already seen and the dialog being intended to fall through.  We assume that any singleton conditional nextCue (CueSelection) was generated by this feature.  We should look for edge cases to be sure.
                    isAvail = isAvail && (cue.CanShow()
                                          || !Settings.toggleShowAnswersForEachConditionalResponse
                                          || !answer.name.Contains("ToyBox")
                                          || conditionText.Length == 0
                                          );
                    Mod.Debug($"Fixing up available for ${answer.name} canShow: {cue.CanShow()} isAvail: {isAvail} - cue: {conditionText}");
                    var color = isAvail ? "#005800><b>" : "#800000>";
                    if (conditionText.Length > 0)
                        text += $"<size=75%><color={color}[{conditionText.MergeSpaces(true)}]</color></size>";
                }
                __instance.AnswerText.text = text;
                __instance.ViewModel.Enable.Value = answer.CanSelect() && isAvail;
                var color32 = isAvail ? DialogAnswerView.Colors.NormalAnswer : DialogAnswerView.Colors.DisabledAnswer;
                if (type == DialogType.Common
                    && answer.IsAlreadySelected()
                    && (Game.Instance.DialogController.NextCueWasShown(answer)
                        || !Game.Instance.DialogController.NextCueHasNewAnswers(answer)
                        )
                    ) {
                    color32 = DialogAnswerView.Colors.SelectedAnswer;
                    __instance.AnswerText.alpha = 0.45f;
                    if (Settings.toggleMakePreviousAnswersMoreClear)
                        __instance.AnswerText.text = text.SizePercent(83);
                } else
                    __instance.AnswerText.alpha = 1.0f;
                __instance.AnswerText.color = (Color)color32;
                __instance.AddDisposable(Game.Instance.Keyboard.Bind(str, new Action(__instance.Confirm)));
                if (__instance.ViewModel.Index != 1 || type != DialogType.Interchapter && type != DialogType.Epilogue)
                    return false;
                __instance.AddDisposable(Game.Instance.Keyboard.Bind("NextOrEnd", new Action(__instance.Confirm)));
                return false;
            }
        }
    }
}
