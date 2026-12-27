using System;
using System.IO;
using System.Text.Json;

namespace QuestNavHud
{
    /// <summary>
    /// Stores the player's currently tracked quest ID and notifies UI/HUD listeners on change.
    /// Persisted under BepInEx/config as JSON.
    /// </summary>
    internal static class NavState
    {
        private static string _statePath;
        private static string _activeQuestId = string.Empty;

        public static string ActiveQuestId => _activeQuestId;

        public static event Action<string> ActiveQuestChanged;

        public static void Load(string statePath)
        {
            _statePath = statePath;
            _activeQuestId = string.Empty;
            try
            {
                if (!string.IsNullOrEmpty(_statePath) && File.Exists(_statePath))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(_statePath));
                    if (doc.RootElement.TryGetProperty("activeQuestId", out var prop))
                        _activeQuestId = prop.GetString() ?? string.Empty;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[NavState] Failed to load saved quest state: {ex.Message}");
            }
        }

        public static bool IsActive(string questId)
        {
            return !string.IsNullOrEmpty(questId) &&
                   string.Equals(_activeQuestId, questId, StringComparison.Ordinal);
        }

        public static bool Toggle(string questId)
        {
            if (string.IsNullOrEmpty(questId))
                return false;

            Set(IsActive(questId) ? string.Empty : questId);
            return IsActive(questId);
        }

        public static void Set(string questId)
        {
            string normalized = questId ?? string.Empty;
            if (string.Equals(_activeQuestId, normalized, StringComparison.Ordinal))
                return;

            _activeQuestId = normalized;
            Save();

            try
            {
                ActiveQuestChanged?.Invoke(_activeQuestId);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError($"[NavState] Error in ActiveQuestChanged listener: {ex}");
            }
        }

        private static void Save()
        {
            if (string.IsNullOrEmpty(_statePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(_statePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string json = JsonSerializer.Serialize(
                    new { activeQuestId = _activeQuestId },
                    new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_statePath, json);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[NavState] Failed to save quest state: {ex.Message}");
            }
        }
    }
}
