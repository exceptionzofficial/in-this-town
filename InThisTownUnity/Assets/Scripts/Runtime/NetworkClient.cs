using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using InThisTown.Core;

namespace InThisTown.Runtime
{
    /// <summary>
    /// Real-time WebSocket multiplayer client + HTTP leaderboard/API client for In This Town.
    /// Dispatches all socket events safely onto Unity's main thread.
    /// </summary>
    public sealed class NetworkClient : MonoBehaviour
    {
        private ClientWebSocket _ws;
        private CancellationTokenSource _cts;
        private volatile bool _intentionalDisconnect;
        private readonly ConcurrentQueue<string> _incomingQueue = new ConcurrentQueue<string>();

        public bool IsConnected => _ws != null && _ws.State == WebSocketState.Open;
        public int LocalPlayerId { get; private set; }
        public string CurrentRoomCode { get; private set; } = string.Empty;
        public bool IsHost { get; private set; }

        public event Action Connected;
        public event Action<string> Disconnected;
        public event Action<string> ConnectionLost;
        public event Action<RoomJoinedPayload> RoomJoined;
        public event Action<RoomStatePayload> RoomStateUpdated;
        public event Action<RoomPosesPayload> RoomPosesUpdated;
        public event Action<MatchStartedPayload> MatchStarted;
        public event Action<int> MatchTimerUpdated;
        public event Action<PlayerDamagedPayload> PlayerDamaged;
        public event Action<PlayerTaggedPayload> PlayerTagged;
        public event Action<AmmoPickedUpPayload> AmmoPickedUp;
        public event Action<string> TacticalFlashed;
        public event Action<MatchEndedPayload> MatchEnded;
        public event Action<string> ServerError;

        private void Update()
        {
            while (_incomingQueue.TryDequeue(out string json))
            {
                DispatchMessage(json);
            }
        }

        private void OnDestroy()
        {
            Disconnect();
        }

        public async Task<bool> ConnectAsync(string wsUrl)
        {
            Disconnect();
            _intentionalDisconnect = false;
            try
            {
                _cts = new CancellationTokenSource();
                _ws = new ClientWebSocket();
                await _ws.ConnectAsync(new Uri(wsUrl), _cts.Token);
                Connected?.Invoke();
                _ = ReceiveLoopAsync(_ws, _cts.Token);
                return true;
            }
            catch (Exception ex)
            {
                Disconnected?.Invoke(ex.Message);
                return false;
            }
        }

        public void Disconnect()
        {
            _intentionalDisconnect = true;
            try
            {
                _cts?.Cancel();
                _ws?.Dispose();
            }
            catch
            {
                // Ignore cleanup exceptions during shutdown
            }
            _ws = null;
            _cts = null;
            while (_incomingQueue.TryDequeue(out _)) { }
            CurrentRoomCode = string.Empty;
            IsHost = false;
            LocalPlayerId = 0;
        }

        public void HostRoom(string callsign, GameMode mode, string weaponId, int durationSec = 90)
        {
            SendObject(new HostRoomRequest
            {
                callsign = callsign,
                mode = ProgressionMath.ToWireMode(mode),
                weaponId = weaponId,
                matchDurationSec = durationSec
            });
        }

        public void JoinRoom(string roomCode, string callsign, string weaponId)
        {
            SendObject(new JoinRoomRequest
            {
                roomCode = roomCode,
                callsign = callsign,
                weaponId = weaponId
            });
        }

        public void SelectWeapon(string weaponId)
        {
            SendObject(new SelectWeaponRequest { weaponId = weaponId });
        }

        public void StartMatch()
        {
            SendObject(new SimpleTypeRequest { type = "start_match" });
        }

        public void RunItBack()
        {
            SendObject(new SimpleTypeRequest { type = "run_it_back" });
        }

        public void EndMatch()
        {
            SendObject(new SimpleTypeRequest { type = "end_match" });
        }

        public void SendHit(int targetId, string targetCallsign, int damage, string weaponId, bool isHeadshot)
        {
            SendObject(new ShootHitRequest
            {
                targetId = targetId,
                targetCallsign = targetCallsign,
                damage = damage,
                weaponId = weaponId,
                isHeadshot = isHeadshot
            });
        }

        public void SendPose(PlayerPoseRequest pose)
        {
            if (pose != null) SendObject(pose);
        }

        public void SendMiss()
        {
            SendObject(new SimpleTypeRequest { type = "player_miss" });
        }

        public void SendUseTactical(TacticalType tactical)
        {
            string id = tactical == TacticalType.Medkit ? "medkit" : tactical == TacticalType.Shield ? "shield" : "flash";
            SendObject(new UseTacticalRequest { tacticalId = id });
        }

        public void SendPickupAmmo(string dropId)
        {
            SendObject(new PickupAmmoRequest { dropId = dropId });
        }

        public void FetchLeaderboard(string httpBaseUrl, Action<List<LeaderboardEntry>, string> callback)
        {
            StartCoroutine(FetchLeaderboardRoutine(httpBaseUrl, callback));
        }

        public void SubmitLocalMatchResult(string httpBaseUrl, MatchResultPlayerPayload result)
        {
            StartCoroutine(PostLeaderboardRoutine(httpBaseUrl, result));
        }

        private IEnumerator FetchLeaderboardRoutine(string httpBaseUrl, Action<List<LeaderboardEntry>, string> callback)
        {
            string url = $"{httpBaseUrl.TrimEnd('/')}/api/leaderboard";
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = 15;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    var resp = JsonUtility.FromJson<LeaderboardResponse>(req.downloadHandler.text);
                    callback?.Invoke(resp != null ? resp.players : new List<LeaderboardEntry>(), null);
                }
                else
                {
                    callback?.Invoke(null, req.error);
                }
            }
        }

        private IEnumerator PostLeaderboardRoutine(string httpBaseUrl, MatchResultPlayerPayload result)
        {
            string url = $"{httpBaseUrl.TrimEnd('/')}/api/leaderboard";
            string json = JsonUtility.ToJson(result);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            using (var req = new UnityWebRequest(url, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(bytes);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 15;
                yield return req.SendWebRequest();
            }
        }

        private async void SendObject<T>(T payload)
        {
            if (!IsConnected || _cts == null) return;
            try
            {
                string json = JsonUtility.ToJson(payload);
                byte[] buffer = Encoding.UTF8.GetBytes(json);
                await _ws.SendAsync(new ArraySegment<byte>(buffer), WebSocketMessageType.Text, true, _cts.Token);
            }
            catch (Exception ex)
            {
                _incomingQueue.Enqueue(JsonUtility.ToJson(new ErrorPayload { type = "error", message = ex.Message }));
            }
        }

        private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
        {
            var buffer = new byte[16384];
            var msgBuilder = new StringBuilder();

            try
            {
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }

                    msgBuilder.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    if (result.EndOfMessage)
                    {
                        _incomingQueue.Enqueue(msgBuilder.ToString());
                        msgBuilder.Clear();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on disconnect
            }
            catch (Exception ex)
            {
                if (!_intentionalDisconnect)
                {
                    _incomingQueue.Enqueue(JsonUtility.ToJson(new ErrorPayload { type = "__connection_lost", message = ex.Message }));
                }
            }
            finally
            {
                if (!_intentionalDisconnect && !ct.IsCancellationRequested)
                {
                    _incomingQueue.Enqueue(JsonUtility.ToJson(new ErrorPayload { type = "__connection_lost", message = "Server closed connection." }));
                }
            }
        }

        private void DispatchMessage(string json)
        {
            WsBaseMessage baseMsg;
            try
            {
                baseMsg = JsonUtility.FromJson<WsBaseMessage>(json);
            }
            catch
            {
                return;
            }

            if (baseMsg == null || string.IsNullOrEmpty(baseMsg.type)) return;

            switch (baseMsg.type)
            {
                case "room_joined":
                    var joined = JsonUtility.FromJson<RoomJoinedPayload>(json);
                    LocalPlayerId = joined.playerId;
                    CurrentRoomCode = joined.roomCode;
                    IsHost = joined.isHost;
                    RoomJoined?.Invoke(joined);
                    break;

                case "room_state":
                    var state = JsonUtility.FromJson<RoomStatePayload>(json);
                    CurrentRoomCode = state.roomCode;
                    IsHost = state.hostId == LocalPlayerId;
                    RoomStateUpdated?.Invoke(state);
                    break;

                case "room_poses":
                    var poses = JsonUtility.FromJson<RoomPosesPayload>(json);
                    RoomPosesUpdated?.Invoke(poses);
                    break;

                case "match_started":
                    MatchStarted?.Invoke(JsonUtility.FromJson<MatchStartedPayload>(json));
                    break;

                case "match_timer":
                    var timer = JsonUtility.FromJson<MatchTimerPayload>(json);
                    MatchTimerUpdated?.Invoke(timer.remainingSec);
                    break;

                case "player_damaged":
                    PlayerDamaged?.Invoke(JsonUtility.FromJson<PlayerDamagedPayload>(json));
                    break;

                case "player_tagged":
                    PlayerTagged?.Invoke(JsonUtility.FromJson<PlayerTaggedPayload>(json));
                    break;

                case "ammo_picked_up":
                    AmmoPickedUp?.Invoke(JsonUtility.FromJson<AmmoPickedUpPayload>(json));
                    break;

                case "tactical_flash":
                    var flash = JsonUtility.FromJson<PlayerDamagedPayload>(json);
                    TacticalFlashed?.Invoke(flash != null ? flash.attackerCallsign : "OPPONENT");
                    break;

                case "match_ended":
                    MatchEnded?.Invoke(JsonUtility.FromJson<MatchEndedPayload>(json));
                    break;

                case "error":
                    var err = JsonUtility.FromJson<ErrorPayload>(json);
                    ServerError?.Invoke(err != null ? err.message : "Network error");
                    break;

                case "__connection_lost":
                    var lost = JsonUtility.FromJson<ErrorPayload>(json);
                    string reason = lost != null ? lost.message : "Disconnected from server.";
                    Disconnect();
                    ConnectionLost?.Invoke(reason);
                    break;
            }
        }
    }
}
