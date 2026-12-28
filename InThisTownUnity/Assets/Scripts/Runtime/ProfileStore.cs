using System;
using UnityEngine;
using InThisTown.Core;

namespace InThisTown.Runtime
{
    /// <summary>
    /// Persists player profile, weapon upgrades, currency, and loot drops locally via PlayerPrefs.
    /// </summary>
    public static class ProfileStore
    {
        private const string ProfilePrefsKey = "InThisTown.PlayerProfile.v1";

        public static PlayerProfileData Load()
        {
            if (PlayerPrefs.HasKey(ProfilePrefsKey))
            {
                string raw = PlayerPrefs.GetString(ProfilePrefsKey, string.Empty);
                if (!string.IsNullOrEmpty(raw))
                {
                    try
                    {
                        var parsed = JsonUtility.FromJson<PlayerProfileData>(raw);
                        if (parsed != null)
                        {
                            if (string.IsNullOrEmpty(parsed.Callsign)) parsed.Callsign = "PLAYER";
                            if (string.IsNullOrEmpty(parsed.EquippedPrimaryId)) parsed.EquippedPrimaryId = "LOCUST";
                            if (string.IsNullOrEmpty(parsed.EquippedSecondaryId)) parsed.EquippedSecondaryId = "WARDEN_9";
                            if (string.IsNullOrEmpty(parsed.ServerUrl) ||
                                string.Equals(parsed.ServerUrl, "ws://127.0.0.1:8080/ws", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(parsed.ServerUrl, "ws://localhost:8080/ws", StringComparison.OrdinalIgnoreCase))
                            {
                                parsed.ServerUrl = PlayerProfileData.DefaultServerWsUrl;
                                parsed.HttpBaseUrl = PlayerProfileData.DefaultServerHttpUrl;
                            }
                            if (string.IsNullOrEmpty(parsed.HttpBaseUrl) ||
                                string.Equals(parsed.HttpBaseUrl, "http://127.0.0.1:8080", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(parsed.HttpBaseUrl, "http://localhost:8080", StringComparison.OrdinalIgnoreCase))
                            {
                                parsed.HttpBaseUrl = PlayerProfileData.DefaultServerHttpUrl;
                            }
                            return parsed;
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[InThisTown] Failed to deserialize profile, resetting defaults: {ex.Message}");
                    }
                }
            }

            var fresh = new PlayerProfileData();
            Save(fresh);
            return fresh;
        }

        public static void Save(PlayerProfileData profile)
        {
            if (profile == null) return;
            string json = JsonUtility.ToJson(profile);
            PlayerPrefs.SetString(ProfilePrefsKey, json);
            PlayerPrefs.Save();
        }
    }
}
