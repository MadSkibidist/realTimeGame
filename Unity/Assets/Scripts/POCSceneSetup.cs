using UnityEngine;

public sealed class POCSceneSetup : MonoBehaviour {
    public void Awake() {
        Camera cam=Camera.main;
        if(cam==null){var c=new GameObject("Main Camera");cam=c.AddComponent<Camera>();c.tag="MainCamera";}
        cam.orthographic=true;cam.orthographicSize=6.2f;cam.transform.position=new Vector3(0,0,-10);
        cam.backgroundColor=new Color(.035f,.045f,.075f);cam.clearFlags=CameraClearFlags.SolidColor;

        MakeRect("Arena",Vector3.zero,new Vector3(17.5f,10.5f,.1f),new Color(.08f,.11f,.16f),-2);
        MakeRect("CenterLine",Vector3.zero,new Vector3(16f,.035f,.1f),new Color(.25f,.32f,.4f),-1);
        MakeRect("DiagonalAimLine_P1",new Vector3(-3.5f,-2,0),new Vector3(11.4f,.025f,.1f),new Color(.15f,.55f,.75f),-1,45);
        MakeRect("DiagonalAimLine_P2",new Vector3(3.5f,2,0),new Vector3(11.4f,.025f,.1f),new Color(.85f,.48f,.12f),-1,45);

        MakeTurret("Player1_Turret",new Vector2(-7,-4),new Color(.2f,.8f,1f),45);
        MakeTurret("Player2_Turret",new Vector2(7,4),new Color(1f,.65f,.15f),225);
        MakeLabel("P1: F",new Vector3(-7,-4.9f,0),new Color(.2f,.8f,1f),2);
        MakeLabel("P2: J",new Vector3(7,4.9f,0),new Color(1f,.65f,.15f),2);
        var mode=MakeLabel("WITH CALCULATIONS",new Vector3(0,5.1f,0),Color.cyan,2);
        var status=MakeLabel("WAITING FOR SERVER",new Vector3(0,4.55f,0),Color.white,2);
        var net=new GameObject("NetworkClient").AddComponent<NetworkClient>();
        net.modeLabel=mode;net.statusLabel=status;
    }
    static void MakeTurret(string name,Vector2 pos,Color color,float angle){
        var root=new GameObject(name);root.transform.position=pos;
        var body=MakeRect(name+"_Body",pos,new Vector3(.85f,.55f,.1f),color,0,angle);
        var barrel=MakeRect(name+"_Barrel",pos+new Vector2(Mathf.Cos(angle*Mathf.Deg2Rad),Mathf.Sin(angle*Mathf.Deg2Rad))*.55f,
            new Vector3(1.15f,.18f,.1f),Color.white,1,angle);
    }
    static GameObject MakeRect(string name,Vector3 pos,Vector3 scale,Color color,int order,float angle=0){
        var go=new GameObject(name);go.transform.position=pos;go.transform.localScale=scale;go.transform.rotation=Quaternion.Euler(0,0,angle);
        var sr=go.AddComponent<SpriteRenderer>();sr.sprite=Sprite.Create(Texture2D.whiteTexture,new Rect(0,0,1,1),new Vector2(.5f,.5f),1);
        sr.color=color;sr.sortingOrder=order;return go;
    }
    static TextMesh MakeLabel(string text,Vector3 pos,Color color,int size){
        var go=new GameObject("Label_"+text);go.transform.position=pos;
        var tm=go.AddComponent<TextMesh>();tm.text=text;tm.color=color;tm.fontSize=48;tm.characterSize=.075f;
        tm.anchor=TextAnchor.MiddleCenter;tm.alignment=TextAlignment.Center;return tm;
    }
}
