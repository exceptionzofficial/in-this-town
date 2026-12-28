using System;
using System.Collections.Generic;

namespace InThisTown.Core
{
    public enum GameMode
    {
        FreeForAll = 0,
        Teams = 1,
        Solo = 2
    }

    public enum WeaponRarity
    {
        Common = 0,
        Rare = 1,
        Epic = 2
    }

    public enum HitZone
    {
        None = 0,
        Limb = 1,
        Torso = 2,
        Head = 3
    }

    public enum TacticalType
    {
        Medkit = 0,
        Shield = 1,
        Flash = 2
    }

    [Serializable]
    public sealed class WeaponDefinition
    {
        public string Id;
        public string DisplayName;
        public WeaponRarity Rarity;
        public int DefaultLevel;
        public int BaseDamage;
        public float HeadshotMultiplier;
        public float FireRateRpm;
        public int MagazineSize;
        public int ReserveAmmoMax;
        public float ReloadSeconds;
        public bool IsAutomatic;
        public float AdsFov;
        public string Subtitle;

        public float FireIntervalSeconds => 60f / Math.Max(1f, FireRateRpm);
    }

    [Serializable]
    public sealed class WeaponLevelEntry
    {
        public string WeaponId;
        public int Level;
    }

    [Serializable]
    public sealed class PlayerProfileData
    {
        public const string DefaultServerWsUrl = "wss://inthistownbackend.onrender.com/ws";
        public const string DefaultServerHttpUrl = "https://inthistownbackend.onrender.com";

        public string Callsign = "PLAYER";
        public int TotalXp = 840;
        public int Coins = 466;
        public int LootDrops = 1;
        public string EquippedPrimaryId = "LOCUST";
        public string EquippedSecondaryId = "WARDEN_9";
        public string ServerUrl = DefaultServerWsUrl;
        public string HttpBaseUrl = DefaultServerHttpUrl;
        public List<WeaponLevelEntry> WeaponLevels = new List<WeaponLevelEntry>
        {
            new WeaponLevelEntry { WeaponId = "LOCUST", Level = 4 },
            new WeaponLevelEntry { WeaponId = "VIPER_V", Level = 1 },
            new WeaponLevelEntry { WeaponId = "WARDEN_9", Level = 1 }
        };

        public int GetWeaponLevel(string weaponId)
        {
            if (WeaponLevels == null) return 1;
            for (int i = 0; i < WeaponLevels.Count; i++)
            {
                if (string.Equals(WeaponLevels[i].WeaponId, weaponId, StringComparison.OrdinalIgnoreCase))
                {
                    return Math.Max(1, WeaponLevels[i].Level);
                }
            }
            return 1;
        }

        public void SetWeaponLevel(string weaponId, int level)
        {
            if (WeaponLevels == null) WeaponLevels = new List<WeaponLevelEntry>();
            int clamped = Math.Max(1, level);
            for (int i = 0; i < WeaponLevels.Count; i++)
            {
                if (string.Equals(WeaponLevels[i].WeaponId, weaponId, StringComparison.OrdinalIgnoreCase))
                {
                    WeaponLevels[i].Level = clamped;
                    return;
                }
            }
            WeaponLevels.Add(new WeaponLevelEntry { WeaponId = weaponId, Level = clamped });
        }
    }

    public static class WeaponCatalog
    {
        private static readonly WeaponDefinition[] AllWeapons =
        {
            new WeaponDefinition
            {
                Id = "LOCUST",
                DisplayName = "LOCUST",
                Rarity = WeaponRarity.Rare,
                DefaultLevel = 4,
                BaseDamage = 36,
                HeadshotMultiplier = 1.6f,
                FireRateRpm = 720f,
                MagazineSize = 50,
                ReserveAmmoMax = 100,
                ReloadSeconds = 1.65f,
                IsAutomatic = true,
                AdsFov = 46f,
                Subtitle = "50-Round Compact AR SMG"
            },
            new WeaponDefinition
            {
                Id = "VIPER_V",
                DisplayName = "VIPER-V",
                Rarity = WeaponRarity.Epic,
                DefaultLevel = 1,
                BaseDamage = 44,
                HeadshotMultiplier = 1.55f,
                FireRateRpm = 850f,
                MagazineSize = 30,
                ReserveAmmoMax = 99,
                ReloadSeconds = 1.45f,
                IsAutomatic = true,
                AdsFov = 47f,
                Subtitle = "High-RPM Tactical SMG"
            },
            new WeaponDefinition
            {
                Id = "WARDEN_9",
                DisplayName = "WARDEN-9",
                Rarity = WeaponRarity.Common,
                DefaultLevel = 1,
                BaseDamage = 72,
                HeadshotMultiplier = 2.0f,
                FireRateRpm = 320f,
                MagazineSize = 15,
                ReserveAmmoMax = 75,
                ReloadSeconds = 1.25f,
                IsAutomatic = false,
                AdsFov = 50f,
                Subtitle = "Precision Sidearm"
            }
        };

        public static IReadOnlyList<WeaponDefinition> All => AllWeapons;

        public static WeaponDefinition GetById(string weaponId)
        {
            if (!string.IsNullOrEmpty(weaponId))
            {
                for (int i = 0; i < AllWeapons.Length; i++)
                {
                    if (string.Equals(AllWeapons[i].Id, weaponId, StringComparison.OrdinalIgnoreCase))
                    {
                        return AllWeapons[i];
                    }
                }
            }
            return AllWeapons[0];
        }
    }

    public static class ProgressionMath
    {
        public const int MaxPlayerHp = 520;
        public const int XpPerLevel = 250;

        public static string ToWireMode(GameMode mode)
        {
            switch (mode)
            {
                case GameMode.Teams: return "TEAMS";
                case GameMode.Solo: return "SOLO";
                default: return "FREE FOR ALL";
            }
        }

        public static GameMode ParseWireMode(string wireMode)
        {
            if (string.Equals(wireMode, "TEAMS", StringComparison.OrdinalIgnoreCase)) return GameMode.Teams;
            if (string.Equals(wireMode, "SOLO", StringComparison.OrdinalIgnoreCase)) return GameMode.Solo;
            return GameMode.FreeForAll;
        }

        public static int ComputeWeaponDamage(WeaponDefinition weapon, int weaponLevel, HitZone zone)
        {
            if (weapon == null || zone == HitZone.None) return 0;
            float levelScale = 1f + Math.Max(0, weaponLevel - 1) * 0.08f;
            float zoneMult = 1f;
            if (zone == HitZone.Head) zoneMult = weapon.HeadshotMultiplier;
            else if (zone == HitZone.Limb) zoneMult = 0.75f;
            return Math.Max(1, (int)Math.Round(weapon.BaseDamage * levelScale * zoneMult));
        }

        public static int GetUpgradeCostCoins(int currentLevel)
        {
            return 120 + Math.Max(0, currentLevel - 1) * 90;
        }

        public static int ComputeAccuracyPercent(int shotsHit, int shotsFired)
        {
            if (shotsFired <= 0) return 0;
            int pct = (int)Math.Round((shotsHit * 100.0) / shotsFired);
            return Math.Max(0, Math.Min(100, pct));
        }

        public static int ComputeLevelFromXp(int totalXp)
        {
            if (totalXp < 0) return 1;
            return (totalXp / XpPerLevel) + 1;
        }

        public static float ComputeLevelProgress01(int totalXp)
        {
            if (totalXp < 0) return 0f;
            return (totalXp % XpPerLevel) / (float)XpPerLevel;
        }

        public static string FormatMatchClock(int totalSeconds)
        {
            int clamped = Math.Max(0, totalSeconds);
            int mins = clamped / 60;
            int secs = clamped % 60;
            return $"{mins:00}:{secs:00}";
        }
    }
}
