using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace LagCompensationServer;

public sealed class Program
{
    const int Port=9050, Rate=60, HistorySize=60;
    const float Speed=10f, Radius=.22f, MaxTravel=8.062258f;
    static readonly JsonSerializerOptions JsonOptions=new(){PropertyNamingPolicy=null,IncludeFields=true};
    readonly UdpClient udp=new(Port);
    readonly ConcurrentQueue<(byte[] data,IPEndPoint ep)> incoming=new();
    readonly Dictionary<IPEndPoint,byte> clients=new();
    readonly Dictionary<byte,uint> lastSeq=new();
    readonly List<Bullet> bullets=new();
    readonly Frame?[] history=new Frame[HistorySize];
    readonly CancellationTokenSource stop=new();
    volatile bool withCalculations=true;
    bool collided; string message="WAITING FOR PLAYERS"; V hit;
    long tick; uint snapshotSeq; int nextId=1;
    static readonly V P1=new(-7,-4),P2=new(7,4),D1=V.Unit(1,1),D2=V.Unit(-1,-1);

    public static async Task Main(){
        var s=new Program(); Console.WriteLine("[SERVER STARTED] UDP 9050 | 60 FPS");
        Console.WriteLine("[MODE] WITH CALCULATIONS"); Console.WriteLine("SPACE: toggle mode | Ctrl+C: stop");
        _=Task.Run(s.ReceiveLoop); new Thread(s.InputLoop){IsBackground=true}.Start();
        Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;s.stop.Cancel();};
        long next=System.Diagnostics.Stopwatch.GetTimestamp();
        try{while(!s.stop.IsCancellationRequested){
            s.ProcessIncoming();s.Simulate();s.SaveHistory();s.Broadcast();
            next+=System.Diagnostics.Stopwatch.Frequency/Rate;
            long wait=next-System.Diagnostics.Stopwatch.GetTimestamp();
            if(wait>0) await Task.Delay(TimeSpan.FromSeconds(wait/(double)System.Diagnostics.Stopwatch.Frequency),s.stop.Token);
            else if(wait < -System.Diagnostics.Stopwatch.Frequency) next=System.Diagnostics.Stopwatch.GetTimestamp();
        }}catch(OperationCanceledException){} finally{s.udp.Dispose();}
        Console.WriteLine("[SERVER STOPPED]");
    }
    async Task ReceiveLoop(){while(!stop.IsCancellationRequested)try{
        var r=await udp.ReceiveAsync(stop.Token);incoming.Enqueue((r.Buffer,r.RemoteEndPoint));
    }catch(OperationCanceledException){break;}catch(ObjectDisposedException){break;}catch(SocketException e){Console.WriteLine(e.Message);}}
    void InputLoop(){while(!stop.IsCancellationRequested)try{if(Console.ReadKey(true).Key==ConsoleKey.Spacebar){
        withCalculations=!withCalculations;Console.WriteLine(withCalculations?"[MODE] WITH CALCULATIONS":"[MODE] WITHOUT CALCULATIONS");
    }}catch(InvalidOperationException){Thread.Sleep(100);}}
    void ProcessIncoming(){while(incoming.TryDequeue(out var p)){
        if(p.data.Length!=10)continue;byte player=p.data[0];if(player is not(1 or 2))continue;
        uint seq=BitConverter.ToUInt32(p.data,1);byte mask=p.data[5];uint clientMs=BitConverter.ToUInt32(p.data,6);
        if(!clients.TryGetValue(p.ep,out byte known)){if(clients.Values.Contains(player))continue;clients[p.ep]=player;Console.WriteLine($"[CLIENT CONNECTED] Player {player} from {p.ep}");}
        else if(known!=player)continue;
        if(lastSeq.TryGetValue(player,out uint old)&&unchecked((int)(seq-old))<=0)continue;lastSeq[player]=seq;
        if((mask&(1<<4))!=0)Fire(player,seq,clientMs);
    }}
    void Fire(byte owner,uint seq,uint clientMs){
        if(collided)return;
        long age=unchecked((int)((uint)Environment.TickCount-clientMs));
        age=Math.Clamp(age,0,(int)(1000f*(HistorySize-2)/Rate));
        long fireTick=Math.Max(0,tick-(long)Math.Round(age*Rate/1000d));
        V origin=owner==1?P1:P2,dir=owner==1?D1:D2;
        var shot=new Bullet(nextId++,owner,origin,dir);
        if(withCalculations){
            // Replay this shot through the stored authoritative world states.
            for(long t=fireTick;t<=tick;t++){
                Frame? f=history[(int)(t%HistorySize)];if(f==null||f.tick!=t)continue;
                V pos=origin+dir*(Speed*((float)(t-fireTick)/Rate));
                foreach(var other in f.bullets)if(other.owner!=owner&&V.Dist2(pos,other.pos)<=Radius*Radius){
                    Collision(shot,other.id,(pos+other.pos)*.5f);return;
                }
            }
        }
        // In rewind mode, fast-forward the validated historical shot to the present.
        if(withCalculations) shot.pos=origin+dir*(Speed*((float)(tick-fireTick)/Rate));
        // Without rewind: delayed packets spawn at their arrival time.
        bullets.Add(shot);
    }
    void Simulate(){
        if(collided){tick++;return;}
        foreach(var b in bullets)b.pos+=b.dir*(Speed/Rate);
        for(int i=0;i<bullets.Count;i++)for(int j=i+1;j<bullets.Count;j++){
            if(bullets[i].owner==bullets[j].owner)continue;
            if(V.Dist2(bullets[i].pos,bullets[j].pos)<=Radius*Radius){
                Collision(bullets[i],bullets[j].id,(bullets[i].pos+bullets[j].pos)*.5f);return;
            }
        }
        // Shots terminate at the shared apex. A late, non-rewound shot therefore misses.
        bullets.RemoveAll(b=>V.Dist(b.origin,b.pos)>=MaxTravel);tick++;
    }
    void Collision(Bullet shot,int other,V point){
        collided=true;hit=point;message="FORBIDDEN";bullets.RemoveAll(b=>b.id==shot.id||b.id==other);
        Console.WriteLine($"[FORBIDDEN] Bullets collided at ({point.x:F2}, {point.y:F2})");
    }
    void SaveHistory()=>history[(int)(tick%HistorySize)]=new Frame(tick,bullets.Select(b=>new HBullet(b.id,b.owner,b.pos)).ToArray());
    void Broadcast(){
        var s=new WorldSnapshot{sequenceID=++snapshotSeq,p1X=P1.x,p1Y=P1.y,p2X=P2.x,p2Y=P2.y,
            isColliding=collided,withCalculations=withCalculations,message=message,hitX=hit.x,hitY=hit.y,
            bullets=bullets.Select(b=>new BulletSnapshot{id=b.id,owner=b.owner,x=b.pos.x,y=b.pos.y}).ToArray()};
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(s,JsonOptions);
        foreach(var ep in clients.Keys.ToArray())try{udp.Send(data,data.Length,ep);}catch(SocketException){}
    }
    sealed record Frame(long tick,HBullet[] bullets);sealed record HBullet(int id,byte owner,V pos);
    sealed class Bullet{public int id;public byte owner;public V origin,pos,dir;public Bullet(int i,byte o,V p,V d){id=i;owner=o;origin=pos=p;dir=d;}}
    readonly record struct V(float x,float y){
        public static V Unit(float x,float y){float n=MathF.Sqrt(x*x+y*y);return new(x/n,y/n);}
        public static float Dist2(V a,V b){float x=a.x-b.x,y=a.y-b.y;return x*x+y*y;}
        public static float Dist(V a,V b)=>MathF.Sqrt(Dist2(a,b));
        public static V operator +(V a,V b)=>new(a.x+b.x,a.y+b.y);
        public static V operator *(V a,float n)=>new(a.x*n,a.y*n);
    }
}
public sealed class WorldSnapshot{
 public uint sequenceID; public float p1X,p1Y,p2X,p2Y; public bool isColliding,withCalculations;
 public string message=""; public float hitX,hitY; public BulletSnapshot[] bullets=Array.Empty<BulletSnapshot>();
}
public sealed class BulletSnapshot{public int id,owner;public float x,y;}
