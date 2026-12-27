using System;
using System.Collections.Generic;
using EFT.Quests;
using EFT.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace QuestNavHud
{
    /// <summary>
    /// Manages the tracking toggle dot placed in the top-left corner of each trader avatar
    /// on the Tasks screen (NotesTask). Fully event-driven via NotesTask.Show / Close.
    ///   - Black dot: inactive (HUD standby)
    ///   - Green dot: active (HUD navigating this quest)
    /// </summary>
    internal static class TaskDotController
    {
        private const string DotObjectName = "QuestNavHud_Dot";

        private sealed class DotEntry
        {
            public NotesTask Task;
            public string QuestId;
            public GameObject Root;
            public Image FillImage;
            public Image RingImage;
            public RectTransform VisualRect;
        }

        private static readonly Dictionary<IntPtr, DotEntry> Entries = new Dictionary<IntPtr, DotEntry>();
        private static readonly List<IntPtr> PruneBuffer = new List<IntPtr>(16);

        private static readonly Color InactiveFill = new Color(0.05f, 0.05f, 0.05f, 0.88f);
        private static readonly Color InactiveRing = new Color(0.75f, 0.78f, 0.80f, 0.65f);
        private static readonly Color ActiveFill = new Color(0.18f, 0.88f, 0.36f, 0.96f);
        private static readonly Color ActiveRing = new Color(0.72f, 1.00f, 0.78f, 0.92f);

        private static bool _subscribed;

        public static void Init()
        {
            if (_subscribed) return;
            _subscribed = true;
            NavState.ActiveQuestChanged += OnActiveQuestChanged;
        }

        public static void Shutdown()
        {
            if (_subscribed)
            {
                _subscribed = false;
                NavState.ActiveQuestChanged -= OnActiveQuestChanged;
            }
            ClearAll();
        }

        public static void AttachOrRefresh(NotesTask task, Quest quest)
        {
            if (task == null || quest == null) return;

            try
            {
                if (task._taskLabel != null)
                    NavSprites.CaptureFontFrom(task._taskLabel);
            }
            catch { }

            string questId = quest.Id;
            if (string.IsNullOrEmpty(questId)) return;

            IntPtr key = task.Pointer;
            if (key == IntPtr.Zero) return;

            PruneDead();

            if (Entries.TryGetValue(key, out var existing))
            {
                if (existing.Root != null && existing.FillImage != null)
                {
                    existing.QuestId = questId;
                    existing.Root.SetActive(Plugin.Enabled.Value);
                    ApplySize(existing);
                    ApplyVisual(existing, NavState.IsActive(questId));
                    existing.Root.transform.SetAsLastSibling();
                    return;
                }
                Entries.Remove(key);
            }

            if (!Plugin.Enabled.Value) return;

            RectTransform host = ResolveHost(task);
            if (host == null) return;

            // Remove any orphaned dot on a pooled NotesTask instance before creating a fresh one
            Transform existingChild = host.Find(DotObjectName);
            if (existingChild != null)
                UnityEngine.Object.Destroy(existingChild.gameObject);

            var entry = CreateDot(task, host, questId);
            if (entry == null) return;

            Entries[key] = entry;
            ApplyVisual(entry, NavState.IsActive(questId));
        }

        public static void OnTaskClosed(NotesTask task)
        {
            // NotesTask instances may be pooled and reused; prune only destroyed objects.
            PruneDead();
        }

        public static void RefreshSizes()
        {
            PruneDead();
            foreach (var kv in Entries)
                ApplySize(kv.Value);
        }

        public static void RefreshVisibility()
        {
            PruneDead();
            bool visible = Plugin.Enabled.Value;
            foreach (var kv in Entries)
            {
                if (kv.Value.Root != null && kv.Value.Root.activeSelf != visible)
                    kv.Value.Root.SetActive(visible);
            }
        }

        private static RectTransform ResolveHost(NotesTask task)
        {
            try
            {
                var avatar = task._traderAvatar;
                if (avatar != null && avatar.rectTransform != null)
                    return avatar.rectTransform;
            }
            catch { }

            try
            {
                return task.transform.TryCast<RectTransform>();
            }
            catch
            {
                return null;
            }
        }

        private static DotEntry CreateDot(NotesTask task, RectTransform host, string questId)
        {
            float visualSize = Mathf.Clamp(Plugin.DotSize.Value, 8f, 26f);
            float hitSize = Mathf.Max(visualSize + 6f, 20f);

            var rootGo = new GameObject(DotObjectName);
            var rootRt = rootGo.AddComponent<RectTransform>();
            rootRt.SetParent(host, false);

            var layoutElem = rootGo.AddComponent<LayoutElement>();
            layoutElem.ignoreLayout = true;

            rootRt.anchorMin = new Vector2(0f, 1f);
            rootRt.anchorMax = new Vector2(0f, 1f);
            rootRt.pivot = new Vector2(0f, 1f);
            rootRt.anchoredPosition = new Vector2(2f, -2f);
            rootRt.sizeDelta = new Vector2(hitSize, hitSize);
            rootRt.localScale = Vector3.one;
            rootRt.SetAsLastSibling();

            // Transparent hit area larger than the dot for comfortable clicking without leaking clicks to NotesTask
            var hitImg = rootGo.AddComponent<Image>();
            hitImg.color = new Color(0f, 0f, 0f, 0.001f);
            hitImg.raycastTarget = true;

            var visualGo = new GameObject("Visual");
            var visualRt = visualGo.AddComponent<RectTransform>();
            visualRt.SetParent(rootRt, false);
            visualRt.anchorMin = new Vector2(0.5f, 0.5f);
            visualRt.anchorMax = new Vector2(0.5f, 0.5f);
            visualRt.pivot = new Vector2(0.5f, 0.5f);
            visualRt.anchoredPosition = Vector2.zero;
            visualRt.sizeDelta = new Vector2(visualSize, visualSize);

            var fillGo = new GameObject("Fill");
            var fillRt = fillGo.AddComponent<RectTransform>();
            fillRt.SetParent(visualRt, false);
            StretchFull(fillRt);
            var fillImg = fillGo.AddComponent<Image>();
            fillImg.sprite = NavSprites.DotSolid;
            fillImg.raycastTarget = false;

            var ringGo = new GameObject("Ring");
            var ringRt = ringGo.AddComponent<RectTransform>();
            ringRt.SetParent(visualRt, false);
            StretchFull(ringRt);
            var ringImg = ringGo.AddComponent<Image>();
            ringImg.sprite = NavSprites.DotRing;
            ringImg.raycastTarget = false;

            var entry = new DotEntry
            {
                Task = task,
                QuestId = questId,
                Root = rootGo,
                FillImage = fillImg,
                RingImage = ringImg,
                VisualRect = visualRt
            };

            var btn = rootGo.AddComponent<Button>();
            btn.targetGraphic = hitImg;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener((UnityAction)(() => OnDotClicked(entry)));

            return entry;
        }

        private static void OnDotClicked(DotEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.QuestId)) return;
            try
            {
                bool nowActive = NavState.Toggle(entry.QuestId);
                Plugin.Log.LogInfo($"[QuestNavHud] Quest tracking {(nowActive ? "enabled" : "disabled")}: {entry.QuestId}");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[QuestNavHud] Failed to toggle quest tracking: {ex}");
            }
        }

        private static void OnActiveQuestChanged(string activeQuestId)
        {
            PruneDead();
            foreach (var kv in Entries)
            {
                var entry = kv.Value;
                bool active = !string.IsNullOrEmpty(activeQuestId) &&
                              string.Equals(entry.QuestId, activeQuestId, StringComparison.Ordinal);
                ApplyVisual(entry, active);
            }
        }

        private static void ApplySize(DotEntry entry)
        {
            if (entry == null || entry.Root == null || entry.VisualRect == null) return;
            float visualSize = Mathf.Clamp(Plugin.DotSize.Value, 8f, 26f);
            float hitSize = Mathf.Max(visualSize + 6f, 20f);
            var rootRt = entry.Root.transform.TryCast<RectTransform>();
            if (rootRt != null) rootRt.sizeDelta = new Vector2(hitSize, hitSize);
            entry.VisualRect.sizeDelta = new Vector2(visualSize, visualSize);
        }

        private static void ApplyVisual(DotEntry entry, bool active)
        {
            if (entry == null || entry.FillImage == null || entry.RingImage == null) return;
            entry.FillImage.color = active ? ActiveFill : InactiveFill;
            entry.RingImage.color = active ? ActiveRing : InactiveRing;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void PruneDead()
        {
            PruneBuffer.Clear();
            foreach (var kv in Entries)
            {
                if (kv.Value.Root == null || kv.Value.Task == null)
                    PruneBuffer.Add(kv.Key);
            }
            for (int i = 0; i < PruneBuffer.Count; i++)
                Entries.Remove(PruneBuffer[i]);
        }

        private static void ClearAll()
        {
            foreach (var kv in Entries)
            {
                try
                {
                    if (kv.Value.Root != null)
                        UnityEngine.Object.Destroy(kv.Value.Root);
                }
                catch { }
            }
            Entries.Clear();
        }
    }
}
