using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LagCompensationServer;

public sealed class BulletSnapshot
{
    public int id;
    public int owner;
    public float x;
    public float y;
}

public sealed class WorldSnapshot
{
    public int sequenceID;
    public float p1X;
    public float p1Y;
    public float p2X;
    public float p2Y;
    public bool isColliding;
    public bool withCalculations;
    public string message = "WAITING FOR PLAYERS";
    public float hitX;
    public float hitY;
    public BulletSnapshot[] bullets = Array.Empty<BulletSnapshot>();
}

internal sealed class Bullet
{
    public int Id;
    public int Owner;
    public float X;
    public float Y;
    public bool Active = true;

    public BulletSnapshot ToSnapshot() => new() { id = Id, owner = Owner, x = X, y = Y };
}

internal sealed class Server
{
    private const int Port = 9050;
    private const int TickRate = 60;
    private const float TickSeconds = 1f / TickRate;
    private const float BulletSpeed = 10f;
    private const float CollisionRadius = 0.28f;
    private const int HistoryLength = 60;
    private const byte FireMask = 1 << 4;

    private readonly UdpClient _udp = new(Port);
    private readonly object _gate = new();
    private readonly Dictionary<byte, IPEndPoint> _clients = new();
    private readonly Dictionary<byte, uint> _lastSequences = new();
    private readonly List<Bullet> _bullets = new();
    private readonly List<BulletSnapshot>[] _history = new List<BulletSnapshot>[HistoryLength];
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = null,
        IncludeFields = true
    };

    private volatile bool _withCalculations = true;
    private volatile bool _running = true;
    private int _tick;
    private int _nextBulletId = 1;
    private int _snapshotSequence;
    private int _collisionUntilTick;
    private bool _isColliding;
    private float _hitX;
    private float _hitY;

    public async Task RunAsync()
    {
        Console.Title = "Lag Compensation UDP Server";
        Console.WriteLine($"[SERVER] UDP listening on 0.0.0.0:{Port}");
        Console.WriteLine("[SERVER] SPACE toggles With/Without Calculations. Ctrl+C exits.");
        for (int i = 0; i < HistoryLength; i++)
            _history[i] = new List<BulletSnapshot>();

        _ = Task.Run(ReceiveLoopAsync);
        _ = Task.Run(InputLoop);

        var clock = Stopwatch.StartNew();
        long nextFrame = 0;

        while (_running)
        {
            nextFrame += Stopwatch.Frequency / TickRate;
            lock (_gate)
            {
                SimulateTick();
                SaveHistory();
                _tick++;
            }

            await BroadcastSnapshotAsync();
            long remaining = nextFrame - clock.ElapsedTicks;
            if (remaining > 0)
                await Task.Delay(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency));
            else if (remaining < -Stopwatch.Frequency)
                nextFrame = clock.ElapsedTicks;
        }

        _udp.Dispose();
    }

    private async Task ReceiveLoopAsync()
    {
        while (_running)
        {
            try
            {
                UdpReceiveResult packet = await _udp.ReceiveAsync();
                if (packet.Buffer.Length != 10)
                    continue;

                byte clientId = packet.Buffer[0];
                if (clientId is not (1 or 2))
                    continue;

                uint sequence = BitConverter.ToUInt32(packet.Buffer, 1);
                byte inputMask = packet.Buffer[5];
                uint clientTimestamp = BitConverter.ToUInt32(packet.Buffer, 6);

                lock (_gate)
                {
                    if (!_clients.ContainsKey(clientId))
                    {
                        _clients[clientId] = packet.RemoteEndPoint;
                        Console.WriteLine($"[CLIENT CONNECTED] Player {clientId} from {packet.RemoteEndPoint}");
                    }
                    else
                    {
                        _clients[clientId] = packet.RemoteEndPoint;
                    }

                    if (_lastSequences.TryGetValue(clientId, out uint previous) &&
                        unchecked((int)(sequence - previous)) <= 0)
                        continue;

                    _lastSequences[clientId] = sequence;

                    if ((inputMask & FireMask) != 0)
                        RegisterShot(clientId, clientTimestamp);
                }
            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) when (!_running) { break; }
            catch (Exception ex)
            {
                Console.WriteLine($"[UDP RECEIVE ERROR] {ex.Message}");
            }
        }
    }

    private void RegisterShot(byte owner, uint clientTimestamp)
    {
        int startTick = _tick;
        if (_withCalculations)
        {
            // This proof of concept assumes the server and Unity client run on the
            // same machine, so both use the same OS millisecond tick clock.
            // The signed subtraction is wrap-safe for delays shorter than ~24 days.
            int packetAgeMs = unchecked((int)((uint)Environment.TickCount64 - clientTimestamp));
            packetAgeMs = Math.Clamp(packetAgeMs, 0, 1000);
            int rewindTicks = (int)Math.Round(packetAgeMs * TickRate / 1000.0);
            startTick = Math.Max(_tick - HistoryLength + 1, _tick - rewindTicks);
        }

        var bullet = CreateBullet(owner);
        if (_withCalculations && startTick < _tick)
        {
            // Replay the shot through the saved world states. The candidate shot
            // is evaluated at each historical tick against bullets that existed then.
            for (int historicalTick = startTick; historicalTick < _tick; historicalTick++)
            {
                float elapsed = (_tick - historicalTick) * TickSeconds;
                GetPosition(owner, elapsed, out float x, out float y);
                if (FindHistoricalCollision(owner, x, y, historicalTick, out float hitX, out float hitY))
                {
                    SetForbidden(hitX, hitY);
                    bullet.X = hitX;
                    bullet.Y = hitY;
                    bullet.Active = false;
                    _bullets.Add(bullet);
                    return;
                }
            }

            float currentAge = (_tick - startTick) * TickSeconds;
            GetPosition(owner, currentAge, out bullet.X, out bullet.Y);
        }

        _bullets.Add(bullet);
    }

    private Bullet CreateBullet(byte owner)
    {
        GetTurret(owner, out float x, out float y);
        return new Bullet { Id = _nextBulletId++, Owner = owner, X = x, Y = y };
    }

    private bool FindHistoricalCollision(byte owner, float x, float y, int tick, out float hitX, out float hitY)
    {
        hitX = x;
        hitY = y;
        List<BulletSnapshot> past = _history[PositiveModulo(tick, HistoryLength)];
        foreach (BulletSnapshot other in past)
        {
            if (other.owner == owner)
                continue;

            float dx = x - other.x;
            float dy = y - other.y;
            if (dx * dx + dy * dy <= CollisionRadius * CollisionRadius)
            {
                hitX = (x + other.x) * 0.5f;
                hitY = (y + other.y) * 0.5f;
                return true;
            }
        }
        return false;
    }

    private void SimulateTick()
    {
        foreach (Bullet bullet in _bullets)
        {
            if (!bullet.Active)
                continue;

            bullet.X += (bullet.Owner == 1 ? 1f : -1f) * BulletSpeed * TickSeconds * 0.8944272f;
            bullet.Y += (bullet.Owner == 1 ? 1f : -1f) * BulletSpeed * TickSeconds * 0.4472136f;
        }

        for (int i = 0; i < _bullets.Count; i++)
        {
            Bullet a = _bullets[i];
            if (!a.Active) continue;

            for (int j = i + 1; j < _bullets.Count; j++)
            {
                Bullet b = _bullets[j];
                if (!b.Active || a.Owner == b.Owner) continue;

                float dx = a.X - b.X;
                float dy = a.Y - b.Y;
                if (dx * dx + dy * dy <= CollisionRadius * CollisionRadius)
                {
                    SetForbidden((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f);
                    a.Active = false;
                    b.Active = false;
                }
            }
        }

        _bullets.RemoveAll(b => !b.Active || Math.Abs(b.X) > 8.5f || Math.Abs(b.Y) > 4.5f);
        if (_isColliding && _tick >= _collisionUntilTick)
            _isColliding = false;
    }

    private void SetForbidden(float x, float y)
    {
        _isColliding = true;
        _hitX = x;
        _hitY = y;
        _collisionUntilTick = _tick + 120;
    }

    private void SaveHistory()
    {
        List<BulletSnapshot> frame = _history[PositiveModulo(_tick, HistoryLength)];
        frame.Clear();
        foreach (Bullet bullet in _bullets)
            if (bullet.Active)
                frame.Add(bullet.ToSnapshot());
    }

    private async Task BroadcastSnapshotAsync()
    {
        IPEndPoint[] endpoints;
        byte[] bytes;

        lock (_gate)
        {
            endpoints = _clients.Values.Distinct().ToArray();
            var snapshot = new WorldSnapshot
            {
                sequenceID = _snapshotSequence++,
                p1X = -7f,
                p1Y = -3.5f,
                p2X = 7f,
                p2Y = 3.5f,
                isColliding = _isColliding,
                withCalculations = _withCalculations,
                message = _isColliding ? "FORBIDDEN" : (_clients.Count < 2 ? "WAITING FOR PLAYERS" : "CLEAR"),
                hitX = _hitX,
                hitY = _hitY,
                bullets = _bullets.Where(b => b.Active).Select(b => b.ToSnapshot()).ToArray()
            };
            bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, _jsonOptions);
        }

        foreach (IPEndPoint endpoint in endpoints)
        {
            try { await _udp.SendAsync(bytes, bytes.Length, endpoint); }
            catch (SocketException ex) { Console.WriteLine($"[UDP SEND ERROR] {ex.Message}"); }
        }
    }

    private void InputLoop()
    {
        while (_running)
        {
            try
            {
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Spacebar)
                {
                    _withCalculations = !_withCalculations;
                    lock (_gate)
                    {
                        _isColliding = false;
                        _bullets.Clear();
                        _collisionUntilTick = 0;
                    }
                    Console.WriteLine(_withCalculations
                        ? "[MODE] WITH CALCULATIONS (rewind + replay)"
                        : "[MODE] WITHOUT CALCULATIONS (spawn on arrival)");
                }
                else if (key.Key == ConsoleKey.Escape)
                {
                    _running = false;
                    break;
                }
            }
            catch (InvalidOperationException) { break; }
        }
    }

    private static void GetTurret(byte owner, out float x, out float y)
    {
        x = owner == 1 ? -7f : 7f;
        y = owner == 1 ? -3.5f : 3.5f;
    }

    private static void GetPosition(byte owner, float elapsed, out float x, out float y)
    {
        GetTurret(owner, out x, out y);
        float direction = owner == 1 ? 1f : -1f;
        x += direction * BulletSpeed * elapsed * 0.8944272f;
        y += direction * BulletSpeed * elapsed * 0.4472136f;
    }

    private static int PositiveModulo(int value, int divisor) => (value % divisor + divisor) % divisor;

    public static async Task Main()
    {
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; };
        await new Server().RunAsync();
    }
}
