# Real-time Lag Compensation POC

A two-player, server-authoritative Unity 2D shooting demo.

## Requirements
- .NET 8 SDK
- Unity 6 (2D URP project; the scripts use built-in UnityEngine APIs)
- Windows is recommended for the console SPACE toggle.

## Run the server
```bash
cd Server
dotnet run
```
The server listens on UDP 9050 at 60 Hz. Press SPACE in the server console to toggle rewind.

## Unity setup
1. Copy `Unity/Assets/Scripts/NetworkClient.cs` and `POCSceneSetup.cs` into your Unity project's Assets/Scripts folder.
2. Create an empty GameObject in an otherwise empty scene and attach `POCSceneSetup`.
3. Press Play. The setup script creates the camera, arena, turrets, aim lines, labels, and networking client.
4. Keep the Unity game window focused. F fires Player 1, J fires Player 2, and Space fires both.
5. The one Unity instance binds Player 1 to local UDP 9051 and Player 2 to local UDP 9052. Configure Clumsy to delay UDP packets sourced from local port 9052 by 150 ms; leave port 9051 untouched.

## Demonstration
- With no injected delay, both shots arrive together and collide in either mode.
- With 150 ms delay on source port 9052, WITH CALCULATIONS rewinds Player 2's shot using its client tick timestamp and checks it against the 60-tick authoritative history. A historical collision reports FORBIDDEN.
- WITHOUT CALCULATIONS spawns Player 2's shot at packet arrival. Each shot expires at the shared apex, so the late shot misses the earlier shot.

## Protocol
Exactly 10 bytes: Client ID (1), sequence (4, little-endian), input mask (1; bit 4 = fire), client milliseconds (4, little-endian). The server registers the first endpoint seen for each player ID and rejects duplicate IDs from other endpoints.

## Timing and security notes
This is a controlled local-machine proof of concept. Both Unity sockets and the server use the same host's monotonic millisecond tick source (`Environment.TickCount`), so timestamps are directly comparable. For remote machines, add a server time-sync handshake and estimate each client's clock offset; never trust arbitrary client timestamps without validation. UDP snapshots are unauthenticated and this demo is not production anti-cheat networking.
