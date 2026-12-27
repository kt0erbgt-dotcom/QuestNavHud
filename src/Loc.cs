using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using BepInEx.Configuration;

namespace QuestNavHud
{
    /// <summary>
    /// Standard BepInEx ConfigurationManager attribute container (matched by type name and public fields).
    /// </summary>
    internal sealed class ConfigurationManagerAttributes
    {
        public int? Order;
    }

    /// <summary>
    /// Detects the EFT client language at startup (defaults to English; switches to Chinese
    /// automatically when Game.ini specifies a Chinese locale such as "ch" or "zh").
    /// Underlying config keys remain stable English so changing languages never loses saved settings.
    /// </summary>
    internal static class Loc
    {
        public static bool IsChinese { get; private set; }
        public static string DetectedLanguage { get; private set; } = "en";

        public static void DetectClientLanguage()
        {
            IsChinese = false;
            DetectedLanguage = "en";

            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(appData)) return;

                string gameIni = Path.Combine(appData, "Battlestate Games", "Escape from Tarkov", "Settings", "Game.ini");
                if (!File.Exists(gameIni)) return;

                using var doc = JsonDocument.Parse(File.ReadAllText(gameIni));
                if (doc.RootElement.TryGetProperty("Language", out var langProp))
                {
                    string lang = (langProp.GetString() ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(lang))
                    {
                        DetectedLanguage = lang;
                        string lower = lang.ToLowerInvariant();
                        IsChinese = lower == "ch" || lower.StartsWith("zh", StringComparison.Ordinal);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[QuestNavHud] Failed to detect client language, defaulting to English: {ex.Message}");
            }
        }

        public static string Pick(string en, string zh) => IsChinese ? zh : en;

        /// <summary>
        /// Binds a config entry with stable English cfg section/key while displaying localized
        /// category, name, description, and deterministic order in the F12 ConfigurationManager UI.
        /// </summary>
        public static ConfigEntry<T> BindLocalized<T>(
            ConfigFile config,
            string sectionEn, string sectionZh,
            string keyEn, string keyZh,
            T defaultValue,
            string descEn, string descZh,
            int order,
            AcceptableValueBase acceptableValues = null)
        {
            string displaySection = Pick(sectionEn, sectionZh);
            string displayKey = Pick(keyEn, keyZh);
            string displayDesc = Pick(descEn, descZh);

            var desc = new ConfigDescription(
                displayDesc,
                acceptableValues,
                new CategoryAttribute(displaySection),
                new DisplayNameAttribute(displayKey),
                new DescriptionAttribute(displayDesc),
                new ConfigurationManagerAttributes { Order = order });

            return config.Bind(sectionEn, keyEn, defaultValue, desc);
        }
    }
}
