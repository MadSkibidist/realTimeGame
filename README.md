# Real-time Lag Compensation POC — WinForms

A two-player, server-authoritative shooting demo built with **C# .NET 8 and Windows Forms**. Unity is not required.

## Requirements

- Windows 10/11
- .NET 8 SDK
- Clumsy (optional, for injecting packet delay)

## Run the server

Open PowerShell in the repository folder:

```powershell
cd Server
dotnet run
```

The server listens on UDP port 9050 and simulates at 60 ticks per second. Keep this console window open. Press **SPACE in the server console** to switch between WITH CALCULATIONS and WITHOUT CALCULATIONS.

## Run the WinForms game

Open a second PowerShell window in the repository folder:

```powershell
cd Client
dotnet run
```

The WinForms window draws the arena, two turrets, bullets, collision marker, and current server mode.

- **F** fires Player 1 (UDP source port 9051).
- **J** fires Player 2 (UDP source port 9052).
- **SPACE** fires both players.
- Keep the game window focused while playing.

The client uses two local UDP sockets so Clumsy can delay Player 2 without affecting Player 1.

## Lag demonstration

1. Start the server.
2. Start the WinForms client.
3. Press SPACE in the game window with no injected delay. The shots should collide in either mode.
4. Configure Clumsy to add **150 ms delay** to outgoing UDP packets with source port **9052** only.
5. Press SPACE again.
6. In WITH CALCULATIONS mode, the server rewinds Player 2's shot using its client timestamp and checks the shot against the 60-tick authoritative history. A historical collision is reported as **FORBIDDEN**.
7. In WITHOUT CALCULATIONS mode, the late shot is spawned when it arrives; the earlier projectile has already reached the apex and expired, so the late shot misses.

## Packet format

Each client input is exactly 10 bytes:

| Field | Bytes | Meaning |
|---|---:|---|
| Player ID | 1 | 1 or 2 |
| Sequence | 4 | Little-endian packet sequence |
| Input mask | 1 | Bit 4 means fire |
| Client time | 4 | Little-endian Environment.TickCount milliseconds |

The server registers the first endpoint seen for each player ID and rejects another endpoint attempting to use that ID.

## Scope and limitations

This is a controlled local-machine proof of concept. Client and server timestamps are comparable because they run on the same Windows host and use the same monotonic tick source. For remote clients, add a time-sync handshake and estimate clock offset. Validate client timestamps; never trust arbitrary timestamps in a production game. UDP snapshots are unauthenticated, and this is not production anti-cheat networking.

The project files have not been executed in a Windows build environment as part of this change. Build and test locally with the commands above.
