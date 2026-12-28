using System;
using System.Collections.Generic;

namespace InThisTown.Core
{
    [Serializable]
    public sealed class WsBaseMessage
    {
        public string type;
    }

    [Serializable]
    public sealed class HostRoomRequest
    {
        public string type = "host_room";
        public string callsign;
        public string mode;
        public string weaponId;
        public int maxPlayers = 6;
        public int matchDurationSec = 90;
    }

    [Serializable]
    public sealed class JoinRoomRequest
    {
        public string type = "join_room";
        public string roomCode;
        public string callsign;
        public string weaponId;
    }

    [Serializable]
    public sealed class SimpleTypeRequest
    {
        public string type;
    }

    [Serializable]
    public sealed class SelectWeaponRequest
    {
        public string type = "select_weapon";
        public string weaponId;
    }

    [Serializable]
    public sealed class ShootHitRequest
    {
        public string type = "player_shoot_hit";
        public int targetId;
        public string targetCallsign;
        public int damage;
        public string weaponId;
        public bool isHeadshot;
    }

    [Serializable]
    public sealed class PlayerPoseRequest
    {
        public string type = "player_pose";
        public double lat;
        public double lon;
        public float accuracyMeters;
        public bool hasGps;
        public float headingDeg;
        public bool hasHeading;
        public bool hasOutfitColor;
        public int outfitR;
        public int outfitG;
        public int outfitB;
    }

    [Serializable]
    public sealed class NetPlayerPoseInfo
    {
        public int id;
        public string callsign;
        public string team;
        public bool alive;
        public double lat;
        public double lon;
        public float accuracyMeters;
        public bool hasGps;
        public float headingDeg;
        public bool hasHeading;
        public bool hasOutfitColor;
        public int outfitR;
        public int outfitG;
        public int outfitB;
    }

    [Serializable]
    public sealed class RoomPosesPayload
    {
        public string type;
        public List<NetPlayerPoseInfo> poses = new List<NetPlayerPoseInfo>();
    }

    [Serializable]
    public sealed class UseTacticalRequest
    {
        public string type = "use_tactical";
        public string tacticalId;
    }

    [Serializable]
    public sealed class PickupAmmoRequest
    {
        public string type = "pickup_ammo";
        public string dropId;
    }

    [Serializable]
    public sealed class RoomJoinedPayload
    {
        public string type;
        public string roomCode;
        public int playerId;
        public bool isHost;
    }

    [Serializable]
    public sealed class NetPlayerInfo
    {
        public int id;
        public string callsign;
        public string team;
        public string weaponId;
        public int hp;
        public int maxHp;
        public int shield;
        public int kills;
        public int deaths;
        public int damage;
        public int shotsFired;
        public int shotsHit;
        public int accuracy;
        public bool alive;
        public bool isHost;
    }

    [Serializable]
    public sealed class NetAmmoDropInfo
    {
        public string id;
        public float x;
        public float z;
        public bool active;
    }

    [Serializable]
    public sealed class RoomStatePayload
    {
        public string type;
        public string roomCode;
        public string mode;
        public string state;
        public int maxPlayers;
        public int matchDurationSec;
        public int remainingSec;
        public int hostId;
        public List<NetPlayerInfo> players = new List<NetPlayerInfo>();
        public List<NetAmmoDropInfo> ammoDrops = new List<NetAmmoDropInfo>();
    }

    [Serializable]
    public sealed class MatchStartedPayload
    {
        public string type;
        public string roomCode;
        public string mode;
        public int durationSec;
        public List<NetAmmoDropInfo> ammoDrops = new List<NetAmmoDropInfo>();
    }

    [Serializable]
    public sealed class MatchTimerPayload
    {
        public string type;
        public int remainingSec;
    }

    [Serializable]
    public sealed class PlayerDamagedPayload
    {
        public string type;
        public int attackerId;
        public string attackerCallsign;
        public int targetId;
        public string targetCallsign;
        public int damage;
        public bool isHeadshot;
        public int targetHp;
        public int targetShield;
    }

    [Serializable]
    public sealed class PlayerTaggedPayload
    {
        public string type;
        public int attackerId;
        public string attackerCallsign;
        public string attackerWeapon;
        public int targetId;
        public string targetCallsign;
        public int respawnSec;
    }

    [Serializable]
    public sealed class AmmoPickedUpPayload
    {
        public string type;
        public string dropId;
        public int playerId;
        public string playerCallsign;
    }

    [Serializable]
    public sealed class MatchResultPlayerPayload
    {
        public int id;
        public string callsign;
        public string team;
        public string weaponId;
        public int rank;
        public bool won;
        public int kills;
        public int deaths;
        public int damage;
        public int shotsFired;
        public int shotsHit;
        public int accuracy;
        public int xpEarned;
        public int coinsEarned;
        public int dropsEarned;
    }

    [Serializable]
    public sealed class MatchEndedPayload
    {
        public string type;
        public string roomCode;
        public string mode;
        public string reason;
        public int playerCount;
        public List<MatchResultPlayerPayload> results = new List<MatchResultPlayerPayload>();
    }

    [Serializable]
    public sealed class LeaderboardEntry
    {
        public string callsign;
        public int wins;
        public int matches;
        public int kills;
        public int deaths;
        public int damage;
        public int shotsFired;
        public int shotsHit;
        public int xp;
        public int level;
        public string favoriteWeapon;
    }

    [Serializable]
    public sealed class LeaderboardResponse
    {
        public List<LeaderboardEntry> players = new List<LeaderboardEntry>();
    }

    [Serializable]
    public sealed class ErrorPayload
    {
        public string type;
        public string message;
    }
}
