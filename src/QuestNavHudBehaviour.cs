using System;
using System.Collections.Generic;
using System.Diagnostics;
using EFT;
using EFT.Quests;
using EFT.UI;
using EFT.UI.Screens;
using Il2CppInterop.Runtime.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuestNavHud
{
    /// <summary>
    /// Native-layered in-raid quest navigation HUD mounted inside CommonUI.
    ///   - Renders at the BattleUI layer (behind Inventory / Tasks / Loot screens, hidden on ESC / menus / post-raid).
    ///   - Zero scene polling and zero per-frame allocations on the hot path.
    ///   - Real-time F12 configuration updates for layout, scale, opacity, colors, and visibility toggles.
    /// </summary>
    internal sealed class QuestNavHudBehaviour : MonoBehaviour
    {
        public QuestNavHudBehaviour(IntPtr ptr) : base(ptr) { }

        private const float BaseBottomOffset = 50f;
        private const float ScreenCheckInterval = 0.08f;
        private const float DistanceCheckInterval = 0.15f;
        private const float TargetVerifyInterval = 1.0f;
        private const float ClockCheckInterval = 1.0f;

        private const int MaxCachedMeters = 2000;
        private static readonly string[] MeterStrings = BuildMeterCache();

        private static GameWorld _world;
        private static Player _player;
        private static RaidTargetCache _cache;
        private static Quest _trackedQuest;
        private static readonly List<NavTarget> ActiveTargets = new List<NavTarget>(8);

        // UI references
        private static GameObject _rootGo;
        private static CanvasGroup _canvasGroup;
        private static RectTransform _widgetRect;
        private static RectTransform _radarRect;
        private static Image _bgDiscImg;
        private static Image _squareImg;
        private static Image _outerRingImg;
        private static Image _innerRingImg;
        private static RectTransform _arrowRect;
        private static GameObject _arrowGo;
        private static Image _arrowImg;
        private static TextMeshProUGUI _distText;
        private static TextMeshProUGUI _nameText;
        private static RectTransform _sunRect;
        private static Image _sunImg;
        private static TextMeshProUGUI _timeText;

        // Dirty-check caches
        private static bool _needsResolve = true;
        private static bool _isWorking;
        private static bool _screenAllowsHud = true;
        private static float _appliedAlpha = -1f;
        private static float _lastArrowAngle = float.NaN;
        private static int _lastDistMeters = int.MinValue;
        private static string _lastNameStr;
        private static int _lastHour = -1;
        private static int _lastMinute = -1;
        private static int _nearestIndex = -1;

        private static float _nextScreenCheck;
        private static float _nextDistCheck;
        private static float _nextVerifyCheck;
        private static float _nextClockCheck;
        private static Camera _cachedCam;

        private static long _perfTicksAccum;
        private static int _perfFrameCount;
        private static float _nextPerfLog;

        [HideFromIl2Cpp]
        public static void AttachToRaid(GameWorld world)
        {
            Cleanup();
            if (world == null || !Plugin.Enabled.Value) return;

            string loc = world.LocationId ?? string.Empty;
            if (!Plugin.ShowInHideout.Value &&
                string.Equals(loc, "hideout", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _world = world;
            _player = world.MainPlayer;
            _cache = new RaidTargetCache();
            _cache.BuildOnce(world);

            CreateRootInNativeHierarchy();
            BuildUiHierarchy(_rootGo.transform);
            ApplyStyleAndLayout();

            _rootGo.AddComponent<QuestNavHudBehaviour>();
            _needsResolve = true;
            _isWorking = false;
            _screenAllowsHud = true;
            _appliedAlpha = -1f;
            _lastArrowAngle = float.NaN;
            _lastDistMeters = int.MinValue;
            _lastNameStr = null;
            _lastHour = -1;
            _lastMinute = -1;
            _nearestIndex = -1;
            _cachedCam = null;
            _nextScreenCheck = 0f;
            _nextDistCheck = 0f;
            _nextVerifyCheck = 0f;
            _nextClockCheck = 0f;
            _perfTicksAccum = 0;
            _perfFrameCount = 0;
            _nextPerfLog = Time.unscaledTime + 10f;

            NavState.ActiveQuestChanged -= OnActiveQuestChanged;
            NavState.ActiveQuestChanged += OnActiveQuestChanged;

            ResolveNow();
            EvaluateScreenVisibility();
            ApplyStandbyOrActiveVisual();
        }

        [HideFromIl2Cpp]
        public static void Cleanup()
        {
            NavState.ActiveQuestChanged -= OnActiveQuestChanged;

            if (_rootGo != null)
            {
                try { UnityEngine.Object.Destroy(_rootGo); } catch { }
            }

            _rootGo = null;
            _world = null;
            _player = null;
            _trackedQuest = null;
            _cache?.Clear();
            _cache = null;
            ActiveTargets.Clear();

            _canvasGroup = null;
            _widgetRect = null;
            _radarRect = null;
            _bgDiscImg = null;
            _squareImg = null;
            _outerRingImg = null;
            _innerRingImg = null;
            _arrowRect = null;
            _arrowGo = null;
            _arrowImg = null;
            _distText = null;
            _nameText = null;
            _sunRect = null;
            _sunImg = null;
            _timeText = null;
            _cachedCam = null;
        }

        [HideFromIl2Cpp]
        public static void RefreshStyleAndLayoutFromConfig()
        {
            if (_widgetRect == null) return;
            ApplyStyleAndLayout();
            EvaluateScreenVisibility();
            _appliedAlpha = -1f;
            ApplyStandbyOrActiveVisual();
        }

        [HideFromIl2Cpp]
        public static void SyncFont(TMP_FontAsset font)
        {
            if (font == null) return;
            try
            {
                if (_distText != null && _distText.font != font) _distText.font = font;
                if (_nameText != null && _nameText.font != font) _nameText.font = font;
                if (_timeText != null && _timeText.font != font) _timeText.font = font;
            }
            catch { }
        }

        [HideFromIl2Cpp]
        private static void OnActiveQuestChanged(string _)
        {
            _needsResolve = true;
            _nextVerifyCheck = 0f;
        }

        private void Update()
        {
            if (!Plugin.Enabled.Value)
            {
                SetCanvasAlpha(0f);
                return;
            }

            bool logPerf = Plugin.LogPerfStats.Value;
            long t0 = logPerf ? Stopwatch.GetTimestamp() : 0;

            try
            {
                TickInternal();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[QuestNavHud] Runtime error in HUD update, disabling for this raid: {ex}");
                Cleanup();
                return;
            }

            if (logPerf)
            {
                _perfTicksAccum += Stopwatch.GetTimestamp() - t0;
                _perfFrameCount++;
                float now = Time.unscaledTime;
                if (now >= _nextPerfLog && _perfFrameCount > 0)
                {
                    double avgMs = (_perfTicksAccum * 1000.0 / Stopwatch.Frequency) / _perfFrameCount;
                    Plugin.Log.LogInfo(
                        $"[QuestNavHud][Perf] 10s avg: {avgMs:F4} ms/frame ({_perfFrameCount} frames), active={_isWorking}, visible={_screenAllowsHud}, targets={ActiveTargets.Count}");
                    _perfTicksAccum = 0;
                    _perfFrameCount = 0;
                    _nextPerfLog = now + 10f;
                }
            }
        }

        [HideFromIl2Cpp]
        private static void CreateRootInNativeHierarchy()
        {
            _rootGo = new GameObject("QuestNavHud_Root");
            var rootRt = _rootGo.AddComponent<RectTransform>();

            bool attachedNative = false;
            try
            {
                var commonUi = CommonUI.Instance;
                var battleUi = commonUi != null ? commonUi.EftBattleUIScreen : null;
                if (battleUi != null && battleUi.transform != null && battleUi.transform.parent != null)
                {
                    Transform hostParent = battleUi.transform.parent;
                    rootRt.SetParent(hostParent, false);
                    rootRt.anchorMin = Vector2.zero;
                    rootRt.anchorMax = Vector2.one;
                    rootRt.offsetMin = Vector2.zero;
                    rootRt.offsetMax = Vector2.zero;
                    rootRt.localScale = Vector3.one;

                    int targetIndex = battleUi.transform.GetSiblingIndex() + 1;
                    var invUi = commonUi.InventoryScreen;
                    if (invUi != null && invUi.transform != null && invUi.transform.parent == hostParent)
                        targetIndex = Mathf.Min(targetIndex, invUi.transform.GetSiblingIndex());

                    var menuUi = commonUi.MenuScreen;
                    if (menuUi != null && menuUi.transform != null && menuUi.transform.parent == hostParent)
                        targetIndex = Mathf.Min(targetIndex, menuUi.transform.GetSiblingIndex());

                    rootRt.SetSiblingIndex(Mathf.Max(0, targetIndex));
                    attachedNative = true;

                    Plugin.Log.LogInfo($"[QuestNavHud] Mounted inside native UI '{hostParent.name}' at siblingIndex={rootRt.GetSiblingIndex()}");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[QuestNavHud] Failed to mount inside CommonUI, falling back to low-order Canvas: {ex.Message}");
            }

            if (!attachedNative)
            {
                var canvas = _rootGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 0;

                var scaler = _rootGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }

            _canvasGroup = _rootGo.AddComponent<CanvasGroup>();
            _canvasGroup.interactable = false;
            _canvasGroup.blocksRaycasts = false;
        }

        [HideFromIl2Cpp]
        private static void TickInternal()
        {
            if (_world == null)
            {
                Cleanup();
                return;
            }
            if (_player == null)
            {
                _player = _world.MainPlayer;
                if (_player == null)
                {
                    SetCanvasAlpha(0f);
                    return;
                }
            }

            float now = Time.unscaledTime;

            if (now >= _nextScreenCheck)
            {
                _nextScreenCheck = now + ScreenCheckInterval;
                bool prevAllow = _screenAllowsHud;
                EvaluateScreenVisibility();
                if (_screenAllowsHud != prevAllow)
                    ApplyStandbyOrActiveVisual();
            }

            if (_needsResolve)
            {
                _needsResolve = false;
                ResolveNow();
                ApplyStandbyOrActiveVisual();
                _nextVerifyCheck = now + TargetVerifyInterval;
                _nextDistCheck = 0f;
            }

            if (!_screenAllowsHud)
                return;

            if (Plugin.ShowTime.Value && now >= _nextClockCheck)
            {
                _nextClockCheck = now + ClockCheckInterval;
                UpdateClock();
            }

            if (_isWorking && now >= _nextVerifyCheck)
            {
                _nextVerifyCheck = now + TargetVerifyInterval;
                if (CheckTrackedTargetsDirty())
                {
                    ResolveNow();
                    ApplyStandbyOrActiveVisual();
                    _nextDistCheck = 0f;
                }
            }

            if (!_isWorking || ActiveTargets.Count == 0)
                return;

            Vector3 pPos = _player.Position;

            if (now >= _nextDistCheck || _nearestIndex < 0 || _nearestIndex >= ActiveTargets.Count)
            {
                _nextDistCheck = now + DistanceCheckInterval;
                UpdateNearestAndDistance(pPos);
            }

            if (_nearestIndex >= 0 && _nearestIndex < ActiveTargets.Count)
            {
                UpdateArrowRotation(pPos, ActiveTargets[_nearestIndex].Position);
            }
        }

        [HideFromIl2Cpp]
        private static void EvaluateScreenVisibility()
        {
            if (!Plugin.Enabled.Value)
            {
                _screenAllowsHud = false;
                return;
            }

            try
            {
                var commonUi = CommonUI.Instance;
                if (commonUi != null)
                {
                    if (commonUi.MenuScreen != null && commonUi.MenuScreen.gameObject.activeInHierarchy)
                    {
                        _screenAllowsHud = false;
                        return;
                    }
                    if (commonUi.SettingsScreen != null && commonUi.SettingsScreen.gameObject.activeInHierarchy)
                    {
                        _screenAllowsHud = false;
                        return;
                    }
                }

                var sm = EftScreenManager.Instance;
                if (sm != null)
                {
                    if (sm.CheckCurrentScreen(EEftScreenType.BattleUI))
                    {
                        _screenAllowsHud = true;
                        return;
                    }
                    if (sm.CheckCurrentScreen(EEftScreenType.Inventory))
                    {
                        _screenAllowsHud = Plugin.ShowBehindInventory.Value;
                        return;
                    }
                    if (sm.CheckCurrentScreen(EEftScreenType.Hideout))
                    {
                        _screenAllowsHud = Plugin.ShowInHideout.Value;
                        return;
                    }

                    _screenAllowsHud = false;
                    return;
                }
            }
            catch { }

            _screenAllowsHud = true;
        }

        [HideFromIl2Cpp]
        private static void ResolveNow()
        {
            ActiveTargets.Clear();
            _trackedQuest = null;
            _nearestIndex = -1;
            _isWorking = false;

            string activeId = NavState.ActiveQuestId;
            if (string.IsNullOrEmpty(activeId) || _cache == null || _player == null)
                return;

            var qc = _player.QuestController;
            if (qc == null || qc.ConditionalBook == null)
                return;

            Quest quest = qc.ConditionalBook.GetConditional(activeId);
            if (quest == null)
                return;

            _trackedQuest = quest;
            _cache.ResolveQuestTargets(quest, ActiveTargets);
            _isWorking = ActiveTargets.Count > 0;

            Plugin.Log.LogInfo(
                $"[QuestNavHud] Resolved '{RaidTargetCache.SafeQuestName(quest)}' ({activeId}): " +
                (_isWorking ? $"{ActiveTargets.Count} target(s) on map -> active" : "no spatial targets on current map -> standby"));
        }

        [HideFromIl2Cpp]
        private static bool CheckTrackedTargetsDirty()
        {
            if (_trackedQuest == null || _trackedQuest.QuestStatus != EQuestStatus.Started)
                return true;

            for (int i = 0; i < ActiveTargets.Count; i++)
            {
                var t = ActiveTargets[i];
                if (t.Condition != null && _trackedQuest.IsConditionDone(t.Condition))
                    return true;
                if (t.QuestLoot != null && !RaidTargetCache.IsLootStillAvailable(t.QuestLoot))
                    return true;
            }
            return false;
        }

        [HideFromIl2Cpp]
        private static void ApplyStandbyOrActiveVisual()
        {
            if (_canvasGroup == null) return;

            if (!Plugin.Enabled.Value || !_screenAllowsHud)
            {
                SetCanvasAlpha(0f);
                return;
            }

            float targetAlpha = _isWorking
                ? Mathf.Clamp(Plugin.ActiveAlpha.Value, 0.2f, 1.0f)
                : Mathf.Clamp(Plugin.InactiveAlpha.Value, 0.05f, 0.9f);
            SetCanvasAlpha(targetAlpha);

            if (!_isWorking)
            {
                if (_distText != null && _lastDistMeters != -1)
                {
                    _distText.text = string.Empty;
                    _lastDistMeters = -1;
                }
                if (_nameText != null && _lastNameStr != string.Empty)
                {
                    _nameText.text = string.Empty;
                    _lastNameStr = string.Empty;
                }
                if (_arrowRect != null && !float.IsNaN(_lastArrowAngle))
                {
                    _arrowRect.localEulerAngles = Vector3.zero;
                    _lastArrowAngle = float.NaN;
                }
                if (_arrowGo != null && _arrowGo.activeSelf)
                    _arrowGo.SetActive(false);
            }
            else
            {
                if (_arrowGo != null && !_arrowGo.activeSelf)
                    _arrowGo.SetActive(true);

                if (_nameText != null)
                {
                    string label = (Plugin.ShowQuestName.Value && ActiveTargets.Count > 0)
                        ? ActiveTargets[0].Label
                        : string.Empty;
                    if (!string.Equals(_lastNameStr, label, StringComparison.Ordinal))
                    {
                        _nameText.text = label;
                        _lastNameStr = label;
                    }
                }
            }

            if (_distText != null && _distText.gameObject.activeSelf != Plugin.ShowDistance.Value)
                _distText.gameObject.SetActive(Plugin.ShowDistance.Value);
            if (_nameText != null && _nameText.gameObject.activeSelf != Plugin.ShowQuestName.Value)
                _nameText.gameObject.SetActive(Plugin.ShowQuestName.Value);

            bool showTime = Plugin.ShowTime.Value;
            if (_sunRect != null && _sunRect.gameObject.activeSelf != showTime)
                _sunRect.gameObject.SetActive(showTime);
            if (_timeText != null && _timeText.gameObject.activeSelf != showTime)
                _timeText.gameObject.SetActive(showTime);
            if (showTime)
                UpdateClock();
        }

        [HideFromIl2Cpp]
        private static void SetCanvasAlpha(float alpha)
        {
            if (_canvasGroup == null) return;
            if (Mathf.Abs(_appliedAlpha - alpha) > 0.001f)
            {
                _canvasGroup.alpha = alpha;
                _appliedAlpha = alpha;
            }
        }

        [HideFromIl2Cpp]
        private static void UpdateNearestAndDistance(Vector3 pPos)
        {
            int bestIdx = -1;
            float bestSq = float.MaxValue;

            for (int i = 0; i < ActiveTargets.Count; i++)
            {
                Vector3 d = ActiveTargets[i].Position - pPos;
                float sq = d.x * d.x + d.y * d.y + d.z * d.z;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    bestIdx = i;
                }
            }

            _nearestIndex = bestIdx;
            if (bestIdx < 0 || _distText == null || !Plugin.ShowDistance.Value) return;

            int meters = Mathf.RoundToInt(Mathf.Sqrt(bestSq));
            if (meters == _lastDistMeters) return;

            _lastDistMeters = meters;
            _distText.text = (meters >= 0 && meters <= MaxCachedMeters)
                ? MeterStrings[meters]
                : (meters + "m");
        }

        [HideFromIl2Cpp]
        private static void UpdateArrowRotation(Vector3 pPos, Vector3 tPos)
        {
            if (_arrowRect == null) return;

            Vector3 fwd = GetPlayerForward();
            float fx = fwd.x;
            float fz = fwd.z;
            if (fx * fx + fz * fz < 0.0001f) return;

            float dx = tPos.x - pPos.x;
            float dz = tPos.z - pPos.z;
            float localForward = dx * fx + dz * fz;
            float localRight = dx * fz - dz * fx;

            float bearingDeg = Mathf.Atan2(localRight, localForward) * Mathf.Rad2Deg;
            float zAngle = Plugin.InvertArrow.Value ? bearingDeg : -bearingDeg;

            if (float.IsNaN(_lastArrowAngle) || Mathf.Abs(Mathf.DeltaAngle(_lastArrowAngle, zAngle)) > 0.25f)
            {
                _lastArrowAngle = zAngle;
                _arrowRect.localEulerAngles = new Vector3(0f, 0f, zAngle);
            }
        }

        [HideFromIl2Cpp]
        private static Vector3 GetPlayerForward()
        {
            if (_cachedCam == null)
                _cachedCam = Camera.main;
            if (_cachedCam != null)
                return _cachedCam.transform.forward;
            if (_player != null)
                return _player.LookDirection;
            return Vector3.forward;
        }

        [HideFromIl2Cpp]
        private static void UpdateClock()
        {
            if (_timeText == null || _world == null) return;
            try
            {
                var gdt = _world.GameDateTime;
                if (gdt == null) return;
                var dt = gdt.Calculate();
                int h = dt.Hour;
                int m = dt.Minute;
                if (h == _lastHour && m == _lastMinute) return;

                _lastHour = h;
                _lastMinute = m;
                _timeText.text = $"{h:D2}:{m:D2}";
            }
            catch { }
        }

        [HideFromIl2Cpp]
        private static void BuildUiHierarchy(Transform parentTransform)
        {
            _widgetRect = CreateRect("Widget", parentTransform);
            _widgetRect.anchorMin = new Vector2(1f, 0f);
            _widgetRect.anchorMax = new Vector2(1f, 0f);
            _widgetRect.pivot = new Vector2(1f, 0f);

            _radarRect = CreateRect("RadarBox", _widgetRect);
            _radarRect.anchorMin = new Vector2(0f, 1f);
            _radarRect.anchorMax = new Vector2(0f, 1f);
            _radarRect.pivot = new Vector2(0f, 1f);

            _bgDiscImg = CreateStretchLayer("BgDisc", _radarRect, NavSprites.RadarBgDisc);
            _innerRingImg = CreateStretchLayer("InnerRing", _radarRect, NavSprites.RadarInnerRing);
            _outerRingImg = CreateStretchLayer("OuterRing", _radarRect, NavSprites.RadarOuterRing);
            _squareImg = CreateStretchLayer("SquareFrame", _radarRect, NavSprites.RadarSquare);

            _arrowRect = CreateRect("NavArrow", _radarRect);
            _arrowGo = _arrowRect.gameObject;
            _arrowRect.anchorMin = new Vector2(0.5f, 0.5f);
            _arrowRect.anchorMax = new Vector2(0.5f, 0.5f);
            _arrowRect.pivot = new Vector2(0.5f, 0.5f);
            _arrowRect.anchoredPosition = Vector2.zero;
            _arrowImg = _arrowGo.AddComponent<Image>();
            _arrowImg.sprite = NavSprites.NavArrow;
            _arrowImg.raycastTarget = false;

            _distText = CreateTmp("DistanceText", _widgetRect, FontStyles.Normal);
            _nameText = CreateTmp("QuestNameText", _widgetRect, FontStyles.Bold);

            _sunRect = CreateRect("SunHorizonIcon", _widgetRect);
            _sunRect.anchorMin = new Vector2(0f, 1f);
            _sunRect.anchorMax = new Vector2(0f, 1f);
            _sunRect.pivot = new Vector2(0f, 1f);
            _sunImg = _sunRect.gameObject.AddComponent<Image>();
            _sunImg.sprite = NavSprites.SunHorizon;
            _sunImg.raycastTarget = false;

            _timeText = CreateTmp("TimeText", _widgetRect, FontStyles.Normal);
        }

        [HideFromIl2Cpp]
        private static void ApplyStyleAndLayout()
        {
            if (_widgetRect == null || _radarRect == null) return;

            float scale = Mathf.Clamp(Plugin.HudScale.Value, 0.5f, 2.0f);
            float boxSize = Mathf.Clamp(Plugin.RadarBoxSize.Value, 48f, 120f);
            float ratio = boxSize / 68f;
            float nameFontSize = Mathf.Clamp(Plugin.QuestNameFontSize.Value, 12f, 28f);

            float textX = boxSize + Mathf.Round(11f * ratio);
            float textW = Mathf.Max(160f, 185f * ratio);

            _widgetRect.sizeDelta = new Vector2(textX + textW, boxSize + 4f);
            _widgetRect.anchoredPosition = new Vector2(-Plugin.OffsetX.Value, Plugin.OffsetY.Value + BaseBottomOffset);
            _widgetRect.localScale = new Vector3(scale, scale, 1f);

            _radarRect.anchoredPosition = new Vector2(0f, -2f);
            _radarRect.sizeDelta = new Vector2(boxSize, boxSize);

            float arrowSize = boxSize * (24f / 68f);
            if (_arrowRect != null)
                _arrowRect.sizeDelta = new Vector2(arrowSize, arrowSize);

            float distFontSize = Mathf.Clamp(13.5f * ratio, 10f, 24f);
            float timeFontSize = Mathf.Clamp(15f * ratio, 11f, 26f);
            float sunW = 21f * ratio;
            float sunH = 14.5f * ratio;

            if (_distText != null)
            {
                var rt = _distText.rectTransform;
                rt.anchoredPosition = new Vector2(textX, -2f * ratio);
                rt.sizeDelta = new Vector2(textW, 19f * ratio);
                _distText.fontSize = distFontSize;
            }

            if (_nameText != null)
            {
                var rt = _nameText.rectTransform;
                rt.anchoredPosition = new Vector2(textX, -20f * ratio);
                rt.sizeDelta = new Vector2(textW, Mathf.Max(nameFontSize + 7f, 24f * ratio));
                _nameText.fontSize = nameFontSize;
            }

            float timeRowTop = -(boxSize - 18f * ratio);
            if (_sunRect != null)
            {
                _sunRect.anchoredPosition = new Vector2(textX, timeRowTop - 2f * ratio);
                _sunRect.sizeDelta = new Vector2(sunW, sunH);
            }

            if (_timeText != null)
            {
                var rt = _timeText.rectTransform;
                rt.anchoredPosition = new Vector2(textX + sunW + 5f * ratio, timeRowTop);
                rt.sizeDelta = new Vector2(textW - sunW - 6f * ratio, 20f * ratio);
                _timeText.fontSize = timeFontSize;
            }

            Color fc = Plugin.FrameColor.Value;
            if (_bgDiscImg != null)
                _bgDiscImg.color = new Color(0.04f, 0.05f, 0.06f, Mathf.Clamp01(Plugin.DiscBgOpacity.Value));
            if (_squareImg != null)
                _squareImg.color = new Color(fc.r, fc.g, fc.b, Mathf.Clamp01(Plugin.SquareFrameOpacity.Value));
            if (_outerRingImg != null)
                _outerRingImg.color = new Color(fc.r, fc.g, fc.b, Mathf.Clamp01(Plugin.OuterRingOpacity.Value));
            if (_innerRingImg != null)
                _innerRingImg.color = new Color(fc.r, fc.g, fc.b, Mathf.Clamp01(Plugin.InnerRingOpacity.Value));

            if (_arrowImg != null)
                _arrowImg.color = Plugin.ArrowColor.Value;

            Color tc = Plugin.TextColor.Value;
            if (_distText != null)
                _distText.color = new Color(tc.r, tc.g, tc.b, tc.a * 0.88f);
            if (_nameText != null)
                _nameText.color = tc;
            if (_sunImg != null)
                _sunImg.color = new Color(tc.r, tc.g, tc.b, tc.a * 0.85f);
            if (_timeText != null)
                _timeText.color = new Color(tc.r, tc.g, tc.b, tc.a * 0.90f);
        }

        [HideFromIl2Cpp]
        private static Image CreateStretchLayer(string name, RectTransform parent, Sprite sprite)
        {
            var rt = CreateRect(name, parent);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            return img;
        }

        [HideFromIl2Cpp]
        private static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name);
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            return rt;
        }

        [HideFromIl2Cpp]
        private static TextMeshProUGUI CreateTmp(string name, Transform parent, FontStyles style)
        {
            var rt = CreateRect(name, parent);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);

            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            var font = NavSprites.GetFont();
            if (font != null) tmp.font = font;
            tmp.fontStyle = style;
            tmp.alignment = TextAlignmentOptions.Left;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;
            tmp.text = string.Empty;
            return tmp;
        }

        [HideFromIl2Cpp]
        private static string[] BuildMeterCache()
        {
            var arr = new string[MaxCachedMeters + 1];
            for (int i = 0; i <= MaxCachedMeters; i++)
                arr[i] = i + "m";
            return arr;
        }
    }
}
