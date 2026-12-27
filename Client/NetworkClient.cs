using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace LagCompensationClient;

internal sealed class NetworkClient : IDisposable
{
    private const int ServerPort = 9050;
    private readonly UdpClient player1;
    private readonly UdpClient player2;
    private readonly CancellationTokenSource stop = new();
    private readonly object snapshotLock = new();
    private readonly JsonSerializerOptions jsonOptions = new() { IncludeFields = true };
    private WorldSnapshot? latest;
    private uint sequence1;
    private uint sequence2;

    public NetworkClient(string serverAddress = "127.0.0.1")
    {
        var server = new IPEndPoint(IPAddress.Parse(serverAddress), ServerPort);
        player1 = new UdpClient(new IPEndPoint(IPAddress.Any, 9051));
        player2 = new UdpClient(new IPEndPoint(IPAddress.Any, 9052));
        player1.Connect(server);
        player2.Connect(server);
        _ = ReceiveLoop(player1, stop.Token);
        _ = ReceiveLoop(player2, stop.Token);
    }

    public WorldSnapshot? GetLatestSnapshot()
    {
        lock (snapshotLock) return latest;
    }

    public void FirePlayer1() => SendFire(1, player1, ++sequence1);
    public void FirePlayer2() => SendFire(2, player2, ++sequence2);

    private static void SendFire(byte playerId, UdpClient socket, uint sequence)
    {
        // Packet: player ID (1), sequence (4), input mask (1), client time (4).
        byte[] packet = new byte[10];
        packet[0] = playerId;
        BitConverter.TryWriteBytes(packet.AsSpan(1, 4), sequence);
        packet[5] = 1 << 4; // Bit 4 means fire.
        BitConverter.TryWriteBytes(packet.AsSpan(6, 4), unchecked((uint)Environment.TickCount));
        try { socket.Send(packet, packet.Length); }
        catch (SocketException) { /* The next input can retry after a temporary network error. */ }
        catch (ObjectDisposedException) { }
    }

    private async Task ReceiveLoop(UdpClient socket, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                UdpReceiveResult packet = await socket.ReceiveAsync(cancellationToken);
                WorldSnapshot? state = JsonSerializer.Deserialize<WorldSnapshot>(packet.Buffer, jsonOptions);
                if (state is null) continue;

                lock (snapshotLock)
                {
                    if (latest is null || state.sequenceID >= latest.sequenceID)
                        latest = state;
                }
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (JsonException) { /* Ignore malformed snapshots. */ }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        player1.Dispose();
        player2.Dispose();
        stop.Dispose();
    }
}

internal sealed class WorldSnapshot
{
    public uint sequenceID;
    public float p1X, p1Y, p2X, p2Y;
    public bool isColliding, withCalculations;
    public string message = "";
    public float hitX, hitY;
    public BulletSnapshot[] bullets = Array.Empty<BulletSnapshot>();
}

internal sealed class BulletSnapshot
{
    public int id, owner;
    public float x, y;
}
