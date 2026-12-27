using System;
using System.Collections.Generic;
using System.Diagnostics;
using EFT;
using EFT.Interactive;
using EFT.Quests;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace QuestNavHud
{
    internal sealed class NavTarget
    {
        public Vector3 Position;
        public Condition Condition;
        public LootItem QuestLoot;
        public string Label;
    }

    /// <summary>
    /// Builds a one-time index of scene quest triggers, quest objects, and dedicated quest loot items
    /// when a raid starts (Priority.Last, after custom zone mods finish spawning).
    /// Zero scene scans occur during gameplay.
    /// </summary>
    internal sealed class RaidTargetCache
    {
        private readonly Dictionary<string, List<Vector3>> _zonePositions =
            new Dictionary<string, List<Vector3>>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, List<LootItem>> _questLootByTemplate =
            new Dictionary<string, List<LootItem>>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, List<QuestLocationObject>> _questObjectsByQuestId =
            new Dictionary<string, List<QuestLocationObject>>(StringComparer.OrdinalIgnoreCase);

        public string LocationId { get; private set; } = string.Empty;
        public int IndexedQuestLootCount { get; private set; }

        public void BuildOnce(GameWorld world)
        {
            Clear();
            if (world == null) return;

            var sw = Stopwatch.StartNew();
            LocationId = world.LocationId ?? string.Empty;

            IndexTriggers();
            IndexQuestLocationObjects();
            IndexQuestLoot(world);

            sw.Stop();
            Plugin.Log.LogInfo(
                $"[RaidTargetCache] Indexed map '{LocationId}' in {sw.ElapsedMilliseconds}ms: " +
                $"zones={_zonePositions.Count}, questItems={IndexedQuestLootCount}, questObjectGroups={_questObjectsByQuestId.Count}");
        }

        public void Clear()
        {
            _zonePositions.Clear();
            _questLootByTemplate.Clear();
            _questObjectsByQuestId.Clear();
            IndexedQuestLootCount = 0;
            LocationId = string.Empty;
        }

        /// <summary>
        /// Resolves all incomplete spatial objectives for the selected quest on the current map.
        /// Automatically excludes non-active quests, other maps, combat/kill objectives, and regular loot/handover conditions.
        /// </summary>
        public void ResolveQuestTargets(Quest quest, List<NavTarget> output)
        {
            output.Clear();
            if (quest == null || string.IsNullOrEmpty(LocationId)) return;
            if (quest.QuestStatus != EQuestStatus.Started) return;

            string questLoc = quest.Template != null ? quest.Template._LocationId_k__BackingField : null;
            if (!IsMapCompatible(questLoc, LocationId)) return;

            if (quest.Conditions == null) return;
            if (!quest.Conditions.TryGetValue(EQuestStatus.AvailableForFinish, out var conditions) || conditions == null)
                return;

            string questName = SafeQuestName(quest);

            int condCount = conditions.Count;
            for (int i = 0; i < condCount; i++)
            {
                var cond = conditions[i];
                if (cond == null || quest.IsConditionDone(cond)) continue;

                try
                {
                    if (!quest.CheckVisibilityStatus(cond)) continue;
                }
                catch { }

                // Skip item handover conditions
                if (cond.TryCast<ConditionHandoverItem>() != null)
                    continue;

                // Placement / beacon / zone interaction conditions (ConditionPlaceBeacon, ConditionLeaveItemAtLocation, etc.)
                var condZone = cond.TryCast<ConditionZone>();
                if (condZone != null)
                {
                    AddZoneTargets(condZone.zoneIds, cond, questName, output);
                    continue;
                }

                // Direct visit-place condition
                var condVisit = cond.TryCast<ConditionVisitPlace>();
                if (condVisit != null)
                {
                    AddZoneTarget(condVisit.target, cond, questName, output);
                    continue;
                }

                // Flare launch zone condition
                var condFlare = cond.TryCast<ConditionLaunchFlare>();
                if (condFlare != null)
                {
                    AddZoneTarget(condFlare.zoneID, cond, questName, output);
                    continue;
                }

                // Scene switch / trigger condition
                var condTrigger = cond.TryCast<ConditionLocationTrigger>();
                if (condTrigger != null)
                {
                    AddZoneTarget(condTrigger.target, cond, questName, output);
                    continue;
                }

                // Dedicated quest items only (regular loot has QuestItem == false and is not indexed)
                var condFind = cond.TryCast<ConditionFindItem>();
                if (condFind != null)
                {
                    AddQuestLootTargets(condFind, questName, output);
                    continue;
                }

                // Compound counter conditions (visit/exploration only; combat/kill counters excluded)
                var condCounter = cond.TryCast<ConditionCounterCreator>();
                if (condCounter != null)
                {
                    AddCounterCreatorTargets(condCounter, questName, output);
                }
            }

            AddQuestLocationObjects(quest, questName, output);
        }

        private void IndexTriggers()
        {
            try
            {
                var triggers = UnityEngine.Object.FindObjectsOfType<TriggerWithId>(true);
                if (triggers == null) return;

                for (int i = 0; i < triggers.Length; i++)
                {
                    var tr = triggers[i];
                    if (tr == null) continue;
                    string id = tr.Id;
                    if (string.IsNullOrEmpty(id)) continue;

                    if (!_zonePositions.TryGetValue(id, out var list))
                    {
                        list = new List<Vector3>(2);
                        _zonePositions[id] = list;
                    }
                    list.Add(GetTriggerCenter(tr));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[RaidTargetCache] Failed to index TriggerWithId: {ex.Message}");
            }
        }

        private void IndexQuestLocationObjects()
        {
            try
            {
                var scenes = LocationScene.LoadedScenes;
                if (scenes == null) return;

                for (int s = 0; s < scenes.Count; s++)
                {
                    var scene = scenes[s];
                    if (scene == null || scene.QuestObjects == null) continue;

                    var qObjs = scene.QuestObjects;
                    for (int i = 0; i < qObjs.Length; i++)
                    {
                        var qObj = qObjs[i];
                        if (qObj == null || string.IsNullOrEmpty(qObj.QuestTemplateId)) continue;

                        if (!_questObjectsByQuestId.TryGetValue(qObj.QuestTemplateId, out var list))
                        {
                            list = new List<QuestLocationObject>(2);
                            _questObjectsByQuestId[qObj.QuestTemplateId] = list;
                        }
                        list.Add(qObj);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[RaidTargetCache] Failed to index QuestLocationObject: {ex.Message}");
            }
        }

        private void IndexQuestLoot(GameWorld world)
        {
            try
            {
                var lootItems = world.LootItems;
                if (lootItems == null) return;

                int count = lootItems.Count;
                for (int i = 0; i < count; i++)
                {
                    var loot = lootItems.GetByIndex(i);
                    if (loot == null || loot.Item == null) continue;

                    var item = loot.Item;
                    bool isQuestItem = item.QuestItem || (item.Template != null && item.Template.QuestItem);
                    if (!isQuestItem) continue;

                    string tplId = !string.IsNullOrEmpty(loot.TemplateId) ? loot.TemplateId : item.TemplateId.ToString();
                    if (string.IsNullOrEmpty(tplId)) continue;

                    if (!_questLootByTemplate.TryGetValue(tplId, out var list))
                    {
                        list = new List<LootItem>(2);
                        _questLootByTemplate[tplId] = list;
                    }
                    list.Add(loot);
                    IndexedQuestLootCount++;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[RaidTargetCache] Failed to index quest loot items: {ex.Message}");
            }
        }

        private void AddCounterCreatorTargets(ConditionCounterCreator counter, string questName, List<NavTarget> output)
        {
            if (counter.type == QuestTemplate.EQuestType.Elimination)
                return;

            var subConds = counter.Conditions;
            if (subConds == null || subConds.Count == 0) return;

            int subCount = subConds.Count;
            for (int i = 0; i < subCount; i++)
            {
                var sub = subConds[i];
                if (sub == null) continue;

                // Exclude combat, kill, hit, shot, and health-effect objectives
                if (sub.TryCast<ConditionKills>() != null ||
                    sub.TryCast<ConditionHit>() != null ||
                    sub.TryCast<ConditionShots>() != null ||
                    sub.TryCast<ConditionHealthEffect>() != null ||
                    sub.TryCast<ConditionHealthBuff>() != null)
                {
                    return;
                }

                var locCond = sub.TryCast<ConditionLocation>();
                if (locCond != null && locCond.target != null && locCond.target.Length > 0)
                {
                    bool matched = false;
                    for (int m = 0; m < locCond.target.Length; m++)
                    {
                        if (IsMapCompatible(locCond.target[m], LocationId))
                        {
                            matched = true;
                            break;
                        }
                    }
                    if (!matched) return;
                }
            }

            for (int i = 0; i < subCount; i++)
            {
                var sub = subConds[i];
                if (sub == null) continue;

                var visit = sub.TryCast<ConditionVisitPlace>();
                if (visit != null) { AddZoneTarget(visit.target, counter, questName, output); continue; }

                var inZone = sub.TryCast<ConditionInZone>();
                if (inZone != null) { AddZoneTargets(inZone.zoneIds, counter, questName, output); continue; }

                var subZone = sub.TryCast<ConditionZone>();
                if (subZone != null) { AddZoneTargets(subZone.zoneIds, counter, questName, output); continue; }

                var subTrigger = sub.TryCast<ConditionLocationTrigger>();
                if (subTrigger != null) { AddZoneTarget(subTrigger.target, counter, questName, output); }
            }
        }

        private void AddQuestLootTargets(ConditionFindItem condFind, string questName, List<NavTarget> output)
        {
            var targets = condFind.target;
            if (targets == null) return;

            for (int i = 0; i < targets.Length; i++)
            {
                string tplId = targets[i];
                if (string.IsNullOrEmpty(tplId)) continue;
                if (!_questLootByTemplate.TryGetValue(tplId, out var lootList)) continue;

                for (int j = 0; j < lootList.Count; j++)
                {
                    var loot = lootList[j];
                    if (!IsLootStillAvailable(loot)) continue;

                    output.Add(new NavTarget
                    {
                        Position = loot.transform.position,
                        Condition = condFind,
                        QuestLoot = loot,
                        Label = questName
                    });
                }
            }
        }

        private void AddQuestLocationObjects(Quest quest, string questName, List<NavTarget> output)
        {
            if (string.IsNullOrEmpty(quest.Id)) return;
            if (!_questObjectsByQuestId.TryGetValue(quest.Id, out var objs)) return;

            for (int i = 0; i < objs.Count; i++)
            {
                var obj = objs[i];
                if (obj == null || obj.gameObject == null || !obj.gameObject.activeInHierarchy)
                    continue;

                Condition matchedCond = null;
                if (obj.TryGetConditionMongoId(out var condId))
                {
                    matchedCond = quest.GetCondition(condId);
                    if (matchedCond != null && quest.IsConditionDone(matchedCond))
                        continue;
                }

                Vector3 pos = obj.transform.position;
                if (!HasNearbyPoint(output, pos, 1.5f))
                {
                    output.Add(new NavTarget
                    {
                        Position = pos,
                        Condition = matchedCond,
                        QuestLoot = null,
                        Label = questName
                    });
                }
            }
        }

        private void AddZoneTargets(Il2CppStringArray zoneIds, Condition cond, string questName, List<NavTarget> output)
        {
            if (zoneIds == null) return;
            for (int i = 0; i < zoneIds.Length; i++)
                AddZoneTarget(zoneIds[i], cond, questName, output);
        }

        private void AddZoneTarget(string zoneId, Condition cond, string questName, List<NavTarget> output)
        {
            if (string.IsNullOrEmpty(zoneId)) return;
            if (!_zonePositions.TryGetValue(zoneId, out var positions)) return;

            for (int i = 0; i < positions.Count; i++)
            {
                Vector3 pos = positions[i];
                if (!HasNearbyPoint(output, pos, 1.0f))
                {
                    output.Add(new NavTarget
                    {
                        Position = pos,
                        Condition = cond,
                        QuestLoot = null,
                        Label = questName
                    });
                }
            }
        }

        public static bool IsLootStillAvailable(LootItem loot)
        {
            if (loot == null) return false;
            try
            {
                var go = loot.gameObject;
                return go != null && go.activeInHierarchy;
            }
            catch
            {
                return false;
            }
        }

        private static bool HasNearbyPoint(List<NavTarget> list, Vector3 pos, float radius)
        {
            float sq = radius * radius;
            for (int i = 0; i < list.Count; i++)
            {
                if ((list[i].Position - pos).sqrMagnitude <= sq)
                    return true;
            }
            return false;
        }

        private static Vector3 GetTriggerCenter(TriggerWithId trigger)
        {
            try
            {
                var col = trigger.GetComponent<Collider>();
                if (col != null)
                    return col.bounds.center;
            }
            catch { }
            return trigger.transform.position;
        }

        public static string SafeQuestName(Quest quest)
        {
            if (quest == null) return string.Empty;
            try
            {
                string name = quest.Name;
                if (!string.IsNullOrEmpty(name))
                    return name;
            }
            catch { }
            return quest.Id ?? string.Empty;
        }

        public static bool IsMapCompatible(string questLocationId, string currentLocationId)
        {
            if (string.IsNullOrEmpty(questLocationId)) return true;
            if (string.Equals(questLocationId, "any", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(currentLocationId)) return false;

            return string.Equals(
                NormalizeMapId(questLocationId),
                NormalizeMapId(currentLocationId),
                StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeMapId(string mapId)
        {
            if (string.IsNullOrEmpty(mapId)) return string.Empty;
            return mapId.Trim().ToLowerInvariant() switch
            {
                "factory4_night" or "factory_event" => "factory4_day",
                "sandbox_high" or "sandbox_start" => "sandbox",
                "laboratory_dark" or "laboratory_event" => "laboratory",
                "55f2d3fd4bdc2d5f408b4567" or "59fc81d786f774390775787e" or "6a8dd1325e15a5ea2e010820" => "factory4_day",
                "56f40101d2720b2a4d8b45d6" => "bigmap",
                "5704e3c2d2720bac5b8b4567" => "woods",
                "5704e554d2720bac5b8b456e" => "shoreline",
                "5714dbc024597771384a510d" => "interchange",
                "5b0fc42d86f7744a585f9105" or "6a294a5b5eb5f9a1700417b7" or "6a8dd0941fc6ba7a9505908f" => "laboratory",
                "5704e5fad2720bc05b8b4567" => "rezervbase",
                "5704e4dad2720bb55b8b4567" => "lighthouse",
                "5714dc692459777137212e12" => "tarkovstreets",
                "653e6760052c01c1c805532f" or "65b8d6f5cdde2479cb2a3125" or "68236e8153654e8c1200798a" => "sandbox",
                "6733700029c367a3d40b02af" => "labyrinth",
                "65cc8f81a9aac3e77d0cfd3e" => "terminal",
                "69af492a4819ea4ba10a69c5" => "icebreaker",
                _ => mapId.Trim().ToLowerInvariant()
            };
        }
    }
}
