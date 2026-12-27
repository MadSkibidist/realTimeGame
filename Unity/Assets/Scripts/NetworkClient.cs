using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

[Serializable] public class WorldSnapshot {
    public uint sequenceID;
    public float p1X,p1Y,p2X,p2Y;
    public bool isColliding,withCalculations;
    public string message;
    public float hitX,hitY;
    public BulletSnapshot[] bullets;
}
[Serializable] public class BulletSnapshot { public int id,owner; public float x,y; }

public sealed class NetworkClient : MonoBehaviour {
    [Header("Server")] public string serverAddress="127.0.0.1"; public int serverPort=9050;
    [Header("Scene labels")] public TextMesh modeLabel,statusLabel;
    [Header("Input")] public KeyCode player1Key=KeyCode.F,player2Key=KeyCode.J;
    UdpClient p1,p2; IPEndPoint server; uint seq1,seq2; volatile bool running;
    readonly object snapshotLock=new object(); WorldSnapshot latest;
    readonly Dictionary<int,GameObject> bulletViews=new Dictionary<int,GameObject>();
    GameObject hitMarker; Sprite bulletSprite; Material bulletMaterial;
    uint lastSnapshot;

    void Awake() {
        server=new IPEndPoint(IPAddress.Parse(serverAddress),serverPort);
        p1=new UdpClient(9051); p2=new UdpClient(9052);
        p1.Connect(server); p2.Connect(server);
        running=true;
        _=ReceiveLoop(p1); _=ReceiveLoop(p2);
        bulletSprite=MakeCircleSprite();
        var marker= new GameObject("HitMarker"); hitMarker=marker;
        var sr=marker.AddComponent<SpriteRenderer>(); sr.sprite=bulletSprite; sr.color=Color.red;
        marker.transform.localScale=Vector3.one*.65f; marker.SetActive(false);
    }
    void Update() {
        byte mask=0;
        bool both=Input.GetKeyDown(KeyCode.Space);
        if(both||Input.GetKeyDown(player1Key)) SendInput(1,p1,ref seq1);
        if(both||Input.GetKeyDown(player2Key)) SendInput(2,p2,ref seq2);
        lock(snapshotLock) { if(latest!=null&&latest.sequenceID!=lastSnapshot){ApplySnapshot(latest);lastSnapshot=latest.sequenceID;} }
    }
    void SendInput(byte id,UdpClient socket,ref uint sequence) {
        byte[] packet=new byte[10]; packet[0]=id;
        Buffer.BlockCopy(BitConverter.GetBytes(++sequence),0,packet,1,4);
        packet[5]=1<<4;
        Buffer.BlockCopy(BitConverter.GetBytes(unchecked((uint)Environment.TickCount)),0,packet,6,4);
        try{socket.Send(packet,packet.Length);}catch(SocketException e){Debug.LogWarning(e.Message);}
    }
    async Task ReceiveLoop(UdpClient socket) {
        while(running)try {
            var r=await socket.ReceiveAsync();
            string json=System.Text.Encoding.UTF8.GetString(r.Buffer);
            WorldSnapshot state=JsonUtility.FromJson<WorldSnapshot>(json);
            if(state!=null)lock(snapshotLock){if(latest==null||state.sequenceID>=latest.sequenceID)latest=state;}
        } catch(ObjectDisposedException){break;} catch(SocketException){if(!running)break;} catch(Exception e){Debug.LogWarning("Snapshot parse: "+e.Message);}
    }
    void ApplySnapshot(WorldSnapshot s) {
        if(modeLabel!=null){modeLabel.text=s.withCalculations?"WITH CALCULATIONS":"WITHOUT CALCULATIONS";modeLabel.color=s.withCalculations?Color.cyan:Color.yellow;}
        if(statusLabel!=null){statusLabel.text=string.IsNullOrEmpty(s.message)?"READY":s.message;statusLabel.color=s.message=="FORBIDDEN"?Color.red:Color.white;}
        var alive=new HashSet<int>();
        if(s.bullets!=null)foreach(var b in s.bullets){
            alive.Add(b.id);
            if(!bulletViews.TryGetValue(b.id,out GameObject view)){
                view=new GameObject("Bullet_"+b.id);var sr=view.AddComponent<SpriteRenderer>();
                sr.sprite=bulletSprite;sr.color=b.owner==1?new Color(0.2f,0.8f,1f):new Color(1f,.65f,.15f);
                view.transform.localScale=Vector3.one*.22f;bulletViews.Add(b.id,view);
            }
            view.transform.position=new Vector3(b.x,b.y,0);
        }
        var remove=new List<int>();foreach(var kv in bulletViews)if(!alive.Contains(kv.Key)){Destroy(kv.Value);remove.Add(kv.Key);}
        foreach(int id in remove)bulletViews.Remove(id);
        if(s.isColliding){hitMarker.SetActive(true);hitMarker.transform.position=new Vector3(s.hitX,s.hitY,-.2f);}
        else hitMarker.SetActive(false);
    }
    Sprite MakeCircleSprite(){
        const int size=32;var tex=new Texture2D(size,size,TextureFormat.RGBA32,false);
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            float dx=x-size/2f,dy=y-size/2f;tex.SetPixel(x,y,dx*dx+dy*dy<(size*.43f)*(size*.43f)?Color.white:Color.clear);
        }
        tex.Apply();return Sprite.Create(tex,new Rect(0,0,size,size),new Vector2(.5f,.5f),size);
    }
    void OnDestroy(){running=false;p1?.Close();p2?.Close();foreach(var v in bulletViews.Values)if(v!=null)Destroy(v);if(hitMarker!=null)Destroy(hitMarker);}
}
