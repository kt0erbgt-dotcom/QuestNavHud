using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT;
using EFT.InventoryLogic;
using EFT.Quests;
using EFT.UI;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace QuestNavHud
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BasePlugin
    {
        public const string PluginGuid = "com.charon9584.questnavhud";
        public const string PluginName = "charon9584-QuestNavHud";
        public const string PluginVersion = "1.0.0";

        internal static new ManualLogSource Log;

        // 1. General
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> ShowBehindInventory;
        internal static ConfigEntry<bool> ShowInHideout;
        internal static ConfigEntry<bool> InvertArrow;

        // 2. Position & Size
        internal static ConfigEntry<float> HudScale;
        internal static ConfigEntry<float> RadarBoxSize;
        internal static ConfigEntry<float> QuestNameFontSize;
        internal static ConfigEntry<float> OffsetX;
        internal static ConfigEntry<float> OffsetY;

        // 3. Appearance
        internal static ConfigEntry<float> ActiveAlpha;
        internal static ConfigEntry<float> InactiveAlpha;
        internal static ConfigEntry<float> SquareFrameOpacity;
        internal static ConfigEntry<float> OuterRingOpacity;
        internal static ConfigEntry<float> InnerRingOpacity;
        internal static ConfigEntry<float> DiscBgOpacity;
        internal static ConfigEntry<Color> FrameColor;
        internal static ConfigEntry<Color> ArrowColor;
        internal static ConfigEntry<Color> TextColor;

        // 4. Display
        internal static ConfigEntry<bool> ShowTime;
        internal static ConfigEntry<bool> ShowDistance;
        internal static ConfigEntry<bool> ShowQuestName;

        // 5. Task List
        internal static ConfigEntry<float> DotSize;

        // 6. Diagnostics
        internal static ConfigEntry<bool> LogPerfStats;

        private Harmony _harmony;

        public override void Load()
        {
            Log = base.Log;

            Loc.DetectClientLanguage();
            BindConfigs();

            string cfgDir = Path.GetDirectoryName(Config.ConfigFilePath)
                ?? Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            NavState.Load(Path.Combine(cfgDir, PluginGuid + ".state.json"));
            TaskDotController.Init();

            try
            {
                if (!ClassInjector.IsTypeRegisteredInIl2Cpp<QuestNavHudBehaviour>())
                    ClassInjector.RegisterTypeInIl2Cpp<QuestNavHudBehaviour>();
            }
            catch (Exception ex)
            {
                Log.LogError($"[QuestNavHud] Failed to register QuestNavHudBehaviour in IL2CPP: {ex}");
                return;
            }

            _harmony = new Harmony(PluginGuid);
            ApplyPatches();

            Log.LogInfo(
                $"[QuestNavHud] v{PluginVersion} loaded (client language='{Loc.DetectedLanguage}', UI={(Loc.IsChinese ? "zh-CN" : "en")}).");
        }

        public override bool Unload()
        {
            try { _harmony?.UnpatchSelf(); } catch { }
            try { QuestNavHudBehaviour.Cleanup(); } catch { }
            try { TaskDotController.Shutdown(); } catch { }
            return true;
        }

        private void BindConfigs()
        {
            // 1. General
            const string s1En = "1. General", s1Zh = "1. 通用";
            Enabled = Loc.BindLocalized(Config, s1En, s1Zh,
                "Enable Navigation", "启用导航", true,
                "Master toggle. Disabling hides both the in-raid HUD and task list tracking dots.",
                "总开关。关闭后同时隐藏战局导航 HUD 与任务界面追踪圆点。", 100);
            ShowBehindInventory = Loc.BindLocalized(Config, s1En, s1Zh,
                "Show Behind Inventory", "背包界面后层显示", true,
                "Keep the HUD visible behind the Inventory/Tasks/Loot overlay when pressing TAB. Always hidden on ESC menu and post-raid screens.",
                "按 TAB 打开背包/任务/搜刮界面时在界面后层继续显示；按 ESC 菜单与结算界面始终隐藏。", 90);
            ShowInHideout = Loc.BindLocalized(Config, s1En, s1Zh,
                "Show In Hideout", "在藏身处显示", false,
                "Show the standby HUD while inside the Hideout.",
                "在藏身处内也显示半透明待机 HUD。", 80);
            InvertArrow = Loc.BindLocalized(Config, s1En, s1Zh,
                "Invert Arrow Direction", "反转箭头方向", false,
                "Flip the horizontal rotation direction of the compass arrow.",
                "如果箭头指向与你习惯的左右方向相反，可勾选反转。", 70);

            // 2. Position & Size
            const string s2En = "2. Position & Size", s2Zh = "2. 位置与尺寸";
            HudScale = Loc.BindLocalized(Config, s2En, s2Zh,
                "HUD Scale", "整体缩放", 1.0f,
                "Overall uniform scale multiplier for the HUD.",
                "整个导航 HUD 的等比缩放倍数。", 100,
                new AcceptableValueRange<float>(0.5f, 2.0f));
            RadarBoxSize = Loc.BindLocalized(Config, s2En, s2Zh,
                "Radar Box Size", "雷达框大小", 68f,
                "Pixel size of the radar indicator box (arrow and text layout scale proportionally).",
                "左侧方形线框与圆形雷达的像素尺寸（箭头和右侧文字自动联动适配）。", 90,
                new AcceptableValueRange<float>(48f, 120f));
            QuestNameFontSize = Loc.BindLocalized(Config, s2En, s2Zh,
                "Quest Name Font Size", "任务名字号", 17f,
                "Font size of the active quest name.",
                "右侧任务名称的字体大小。", 80,
                new AcceptableValueRange<float>(12f, 28f));
            OffsetX = Loc.BindLocalized(Config, s2En, s2Zh,
                "Offset X (From Right)", "距右边缘", 36f,
                "Horizontal distance from the right edge of the screen.",
                "HUD 距屏幕右边缘的水平偏移（像素）。", 70,
                new AcceptableValueRange<float>(0f, 800f));
            OffsetY = Loc.BindLocalized(Config, s2En, s2Zh,
                "Offset Y (From Bottom)", "距下边缘", 70f,
                "Vertical offset from the bottom edge (above the ammo check HUD by default).",
                "HUD 距屏幕下边缘的垂直偏移（默认 70，自动避开检视弹匣信息）。", 60,
                new AcceptableValueRange<float>(-60f, 600f));

            // 3. Appearance
            const string s3En = "3. Appearance", s3Zh = "3. 颜色与深浅";
            ActiveAlpha = Loc.BindLocalized(Config, s3En, s3Zh,
                "Active Opacity", "激活整体透明度", 1.0f,
                "Overall HUD opacity when actively navigating a target on the current map.",
                "激活且当前地图存在可导航目标时的整体透明度。", 100,
                new AcceptableValueRange<float>(0.2f, 1.0f));
            InactiveAlpha = Loc.BindLocalized(Config, s3En, s3Zh,
                "Standby Opacity", "待机半透明度", 0.25f,
                "Overall HUD opacity when idle, on another map, or tracking non-spatial objectives.",
                "未激活、非当前地图或追踪非地点/非专属任务道具时的整体半透明度。", 90,
                new AcceptableValueRange<float>(0.05f, 0.9f));
            SquareFrameOpacity = Loc.BindLocalized(Config, s3En, s3Zh,
                "Square Frame Opacity", "虚线框深浅", 0.36f,
                "Opacity of the outer dashed square frame (0 to hide).",
                "外层正方形虚线线框的不透明度（设为 0 可隐藏）。", 80,
                new AcceptableValueRange<float>(0.0f, 1.0f));
            OuterRingOpacity = Loc.BindLocalized(Config, s3En, s3Zh,
                "Outer Ring Opacity", "外圆线深浅", 0.38f,
                "Opacity of the outer radar circle line (0 to hide).",
                "外圆细线的不透明度（设为 0 可隐藏）。", 70,
                new AcceptableValueRange<float>(0.0f, 1.0f));
            InnerRingOpacity = Loc.BindLocalized(Config, s3En, s3Zh,
                "Inner Ring Opacity", "内圆线深浅", 0.28f,
                "Opacity of the inner circle line surrounding the arrow (0 to hide).",
                "包住箭头的内圆细线不透明度（设为 0 可隐藏）。", 60,
                new AcceptableValueRange<float>(0.0f, 1.0f));
            DiscBgOpacity = Loc.BindLocalized(Config, s3En, s3Zh,
                "Background Disc Opacity", "圆底背景深浅", 0.18f,
                "Opacity of the subtle dark fill behind the radar circle (0 for transparent).",
                "圆盘内部半透明暗色衬底的深浅（设为 0 为纯透明）。", 50,
                new AcceptableValueRange<float>(0.0f, 0.8f));
            FrameColor = Loc.BindLocalized(Config, s3En, s3Zh,
                "Frame Color", "边框色调", new Color(0.88f, 0.90f, 0.92f, 1.0f),
                "Tint color shared by the square frame and radar rings.",
                "外层虚线框与内外圆线的统一色调。", 40);
            ArrowColor = Loc.BindLocalized(Config, s3En, s3Zh,
                "Arrow Color", "箭头颜色", new Color(0.95f, 0.97f, 0.98f, 0.92f),
                "Color and opacity of the directional pointer arrow.",
                "中心导航箭头的颜色与透明度。", 30);
            TextColor = Loc.BindLocalized(Config, s3En, s3Zh,
                "Text Color", "文字颜色", new Color(0.94f, 0.96f, 0.98f, 0.95f),
                "Color and opacity of the distance, quest name, clock, and sun icon.",
                "右侧距离、任务名称、时间及日出图标的色调。", 20);

            // 4. Display
            const string s4En = "4. Display", s4Zh = "4. 显示开关";
            ShowTime = Loc.BindLocalized(Config, s4En, s4Zh,
                "Show Game Time", "显示时间", true,
                "Show the horizon sun icon and current in-raid clock.",
                "是否显示右侧下方的日出图标与战局内游戏时间。", 100);
            ShowDistance = Loc.BindLocalized(Config, s4En, s4Zh,
                "Show Distance", "显示距离", true,
                "Show distance in meters to the nearest incomplete objective.",
                "是否显示距离最近未完成目标的米数。", 90);
            ShowQuestName = Loc.BindLocalized(Config, s4En, s4Zh,
                "Show Quest Name", "显示任务名称", true,
                "Show the tracked quest name.",
                "是否显示当前导航的任务名称。", 80);

            // 5. Task List
            const string s5En = "5. Task List", s5Zh = "5. 任务列表";
            DotSize = Loc.BindLocalized(Config, s5En, s5Zh,
                "Tracking Dot Size", "圆点直径", 14f,
                "Diameter (px) of the black/green tracking dot on trader avatars in the Tasks screen.",
                "任务界面商人头像左上角黑/绿追踪圆点的直径（像素）。", 100,
                new AcceptableValueRange<float>(8f, 26f));

            // 6. Diagnostics
            const string s6En = "6. Diagnostics", s6Zh = "6. 诊断";
            LogPerfStats = Loc.BindLocalized(Config, s6En, s6Zh,
                "Log Performance Stats", "记录性能统计", false,
                "Log average HUD update time (ms/frame) every 10 seconds to BepInEx/LogOutput.log.",
                "开启后每 10 秒在 BepInEx/LogOutput.log 输出一次 HUD 平均单帧耗时（ms）。", 100);

            EventHandler refreshHud = (_, _) => QuestNavHudBehaviour.RefreshStyleAndLayoutFromConfig();
            Enabled.SettingChanged += (_, _) =>
            {
                QuestNavHudBehaviour.RefreshStyleAndLayoutFromConfig();
                TaskDotController.RefreshVisibility();
            };
            ShowBehindInventory.SettingChanged += refreshHud;
            HudScale.SettingChanged += refreshHud;
            RadarBoxSize.SettingChanged += refreshHud;
            QuestNameFontSize.SettingChanged += refreshHud;
            OffsetX.SettingChanged += refreshHud;
            OffsetY.SettingChanged += refreshHud;
            ActiveAlpha.SettingChanged += refreshHud;
            InactiveAlpha.SettingChanged += refreshHud;
            SquareFrameOpacity.SettingChanged += refreshHud;
            OuterRingOpacity.SettingChanged += refreshHud;
            InnerRingOpacity.SettingChanged += refreshHud;
            DiscBgOpacity.SettingChanged += refreshHud;
            FrameColor.SettingChanged += refreshHud;
            ArrowColor.SettingChanged += refreshHud;
            TextColor.SettingChanged += refreshHud;
            ShowTime.SettingChanged += refreshHud;
            ShowDistance.SettingChanged += refreshHud;
            ShowQuestName.SettingChanged += refreshHud;

            DotSize.SettingChanged += (_, _) => TaskDotController.RefreshSizes();
        }

        private void ApplyPatches()
        {
            var notesShow = AccessTools.Method(typeof(NotesTask), "Show", new[]
            {
                typeof(Quest),
                typeof(IEftSession),
                typeof(InventoryController),
                typeof(QuestController),
                typeof(NotesTaskDescriptionShort),
                typeof(FavoriteQuestManager),
                typeof(bool)
            });
            if (notesShow != null)
            {
                _harmony.Patch(notesShow, postfix: new HarmonyMethod(typeof(Plugin), nameof(OnNotesTaskShow)));
                Log.LogInfo("[QuestNavHud] Patched NotesTask.Show");
            }
            else
            {
                Log.LogError("[QuestNavHud] Could not find NotesTask.Show; tracking dots will not appear.");
            }

            var notesClose = AccessTools.Method(typeof(NotesTask), "Close", Type.EmptyTypes);
            if (notesClose != null)
            {
                _harmony.Patch(notesClose, postfix: new HarmonyMethod(typeof(Plugin), nameof(OnNotesTaskClose)));
                Log.LogInfo("[QuestNavHud] Patched NotesTask.Close");
            }

            var gameStarted = AccessTools.Method(typeof(GameWorld), "OnGameStarted", Type.EmptyTypes);
            if (gameStarted != null)
            {
                var postfix = new HarmonyMethod(typeof(Plugin), nameof(OnGameStarted))
                {
                    priority = Priority.Last
                };
                _harmony.Patch(gameStarted, postfix: postfix);
                Log.LogInfo("[QuestNavHud] Patched GameWorld.OnGameStarted (Priority.Last)");
            }
            else
            {
                Log.LogError("[QuestNavHud] Could not find GameWorld.OnGameStarted; raid HUD will not start.");
            }

            var gameDispose = AccessTools.Method(typeof(GameWorld), "Dispose", Type.EmptyTypes);
            if (gameDispose != null)
            {
                _harmony.Patch(gameDispose, postfix: new HarmonyMethod(typeof(Plugin), nameof(OnGameWorldDispose)));
                Log.LogInfo("[QuestNavHud] Patched GameWorld.Dispose");
            }
        }

        private static void OnNotesTaskShow(NotesTask __instance, Quest quest)
        {
            try { TaskDotController.AttachOrRefresh(__instance, quest); }
            catch (Exception ex) { Log.LogError($"[QuestNavHud] Error in NotesTask.Show postfix: {ex}"); }
        }

        private static void OnNotesTaskClose(NotesTask __instance)
        {
            try { TaskDotController.OnTaskClosed(__instance); }
            catch (Exception ex) { Log.LogError($"[QuestNavHud] Error in NotesTask.Close postfix: {ex}"); }
        }

        private static void OnGameStarted(GameWorld __instance)
        {
            try { QuestNavHudBehaviour.AttachToRaid(__instance); }
            catch (Exception ex) { Log.LogError($"[QuestNavHud] Error in GameWorld.OnGameStarted postfix: {ex}"); }
        }

        private static void OnGameWorldDispose()
        {
            try { QuestNavHudBehaviour.Cleanup(); }
            catch (Exception ex) { Log.LogError($"[QuestNavHud] Error in GameWorld.Dispose postfix: {ex}"); }
        }
    }
}
