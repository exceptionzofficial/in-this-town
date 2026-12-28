# In This Town

Real-life AR multiplayer laser-tag FPS built with **Unity 6 (`6000.3.28f1`)**, **Unity AR Foundation (ARKit + ARCore)**, **on-device Computer Vision**, **device IMU sensors**, and a **Node.js WebSocket multiplayer & leaderboard server**.

## Project Structure

- [InThisTownUnity](InThisTownUnity) — Unity 6 URP cross-platform AR project (`iOS` & `Android` + Desktop Editor practice simulator)
  - [Core](InThisTownUnity/Assets/Scripts/Core) — Weapons (`LOCUST`, `VIPER-V`, `WARDEN-9`), progression/damage math, on-device CV person detector (`VisionDetectionMath`), and network DTOs
  - [Runtime](InThisTownUnity/Assets/Scripts/Runtime) — AR Foundation / webcam camera manager, sensor aim controller, 3D weapon rigs, procedural audio, solo AR drones & floor ammo pickups, HUD, and main menu (`PLAY`, `ARMORY`, `STANDINGS`, `STORE`)
  - [Editor](InThisTownUnity/Assets/Scripts/Editor) — Scene & AR player-settings setup (`In This Town > Setup Scene & Build Settings`)
  - [Tests/EditMode](InThisTownUnity/Assets/Tests/EditMode) — NUnit unit tests for weapon catalog, damage/accuracy math, and CV silhouette detection
- [Server](Server) — Zero-dependency Node.js RFC-6455 WebSocket multiplayer room server & HTTP standings dashboard
  - [server.js](Server/server.js) — `HOST` / `JOIN` room codes, `FREE FOR ALL` / `TEAMS` / `SOLO`, server-side HP & tag tracking, ammo drop spawning, `RUN IT BACK` rematches, and `/leaderboard`

## Quick Start

### 1. Live Multiplayer & Leaderboard Server
- Default Production WebSocket: `wss://inthistownbackend.onrender.com/ws`
- Health Check (keep-alive monitor): `https://inthistownbackend.onrender.com/health`
- Live Standings Dashboard: `https://inthistownbackend.onrender.com/leaderboard`

To run locally instead:
```powershell
cd "D:\In This Town\Server"
node server.js
```
- Local WebSocket endpoint: `ws://localhost:8080/ws` (or your LAN IP e.g. `ws://192.168.1.50:8080/ws`)
- Local Standings Dashboard: `http://localhost:8080/leaderboard`

### 2. Open in Unity Hub (`6000.3.28f1`)
1. Sign into **Unity Hub** and activate a Unity license (Personal/Pro).
2. Add `D:\In This Town\InThisTownUnity` and open it with Unity `6000.3.28f1`.
3. Unity Package Manager will resolve `com.unity.feature.ar` (`AR Foundation`, `ARKit`, `ARCore`) and `com.unity.sentis`.
4. Press **Play** in the Editor (auto-bootstraps immediately; uses `SOLO` mode offline or connects to `Server/server.js` for `FREE FOR ALL` / `TEAMS`), or go to **In This Town > Setup Scene & Build Settings** and build for **Android** / **iOS**.

## Controls (Mobile & Desktop Editor)

- **Mobile (Android / iOS):** Move phone to aim via ARKit/ARCore/Gyroscope, tap/hold **FIRE**, toggle **AIM** (ADS), **RELOAD**, **SWAP**, **MED / SHIELD / FLASH**, or **LOCK COLOR** to lock onto an opponent's shirt color. Scan the floor to collect glowing AR ammo drops (`+1 MAGAZINE`).
- **Desktop Editor Testing:** Hold **Right Mouse Button** (or `Shift`) to look around, **WASD** to move, **Space / F** or on-screen **FIRE** to shoot, **V** or **AIM** for iron-sight zoom, **R** to reload, **Tab** to swap weapons.
