using UnityEngine;

public sealed class PerfusionWaveDeck
{
    public static readonly Rect Spine = new(-6.4f,-15,12.8f,30);
    public static readonly Rect Crosswalk = new(-17,-4.5f,34,9);
    static readonly Rect[] Corners = {
        new(-17,-15,10.6f,10.5f), new(6.4f,-15,10.6f,10.5f),
        new(-17,4.5f,10.6f,10.5f), new(6.4f,4.5f,10.6f,10.5f)
    };
    const float TravelTime=3.2f, WarningTime=7f;
    readonly Transform[] decks=new Transform[4];
    readonly Renderer[] seamLamps=new Renderer[4];
    readonly Vector3[] restPositions=new Vector3[4];
    readonly Collider[] supportColliders;
    readonly float[] retract=new float[4];
    readonly Material clear, alert;
    public Transform Root { get; }

    public PerfusionWaveDeck(Transform parent,Vector3 origin,Vector3 forward,Shader shader,
        Material existingCeramic=null,Material existingSteel=null)
    {
        shader=shader?shader:Shader.Find("Standard");
        Root=Group(parent,"Stage 2 | Transfer decks",Vector3.zero);
        Root.SetPositionAndRotation(origin,Quaternion.LookRotation(forward));
        Material steel=existingSteel?existingSteel:Finish(shader,new Color(.12f,.16f,.16f),Color.black,.62f);
        Material ceramic=existingCeramic?existingCeramic:Finish(shader,new Color(.61f,.56f,.46f),Color.black,.10f);
        Material trim=Finish(shader,new Color(.29f,.21f,.13f),Color.black,.63f);
        clear=Finish(shader,new Color(.04f,.23f,.18f),new Color(.015f,.19f,.125f),.20f);
        alert=Finish(shader,new Color(.81f,.26f,.028f),new Color(1.05f,.19f,.018f),.20f);
        AddDeck(Root,"Fixed longitudinal spine",Spine,ceramic,steel,trim);
        AddDeck(Root,"West pump landing",Rect.MinMaxRect(-17,-4.5f,-6.4f,4.5f),ceramic,steel,trim);
        AddDeck(Root,"East pump landing",Rect.MinMaxRect(6.4f,-4.5f,17,4.5f),ceramic,steel,trim);
        string[] labels={"Southwest","Southeast","Northwest","Northeast"};
        for(int i=0;i<4;i++)
        {
            Rect area=Corners[i];
            decks[i]=AddDeck(Root,labels[i]+" transfer deck",area,ceramic,steel,trim);
            restPositions[i]=decks[i].localPosition;
            float innerX=area.center.x<0?area.xMax:area.xMin;
            seamLamps[i]=Box(Root,labels[i]+" docking signal",
                new Vector3(innerX+(innerX<0?.075f:-.075f),.023f,area.center.y),
                new Vector3(.14f,.027f,area.height-.45f),clear);
        }
    }

    public PerfusionWaveDeck(Transform root,Transform[] authoredDecks,Renderer[] dockingSignals,
        Collider[] authoredColliders,Material connected,Material caution)
    {
        Root=root;
        supportColliders=authoredColliders;
        clear=connected;
        alert=caution;
        for(int i=0;i<4;i++)
        {
            decks[i]=authoredDecks[i];
            restPositions[i]=decks[i].localPosition;
            seamLamps[i]=dockingSignals[i];
        }
    }

    static Transform AddDeck(Transform parent,string title,Rect area,Material ceramic,Material steel,Material trim)
    {
        var deck=Group(parent,title,new Vector3(area.center.x,0,area.center.y));
        var span=new Vector3(area.width,1.05f,area.height);
        Box(deck,"Recessed steel frame",new Vector3(0,-.55f,0),span,steel);
        int columns=Mathf.CeilToInt(area.width/2.9f), rows=Mathf.CeilToInt(area.height/2.9f);
        float w=area.width/columns,d=area.height/rows;
        for(int x=0;x<columns;x++)
            for(int z=0;z<rows;z++)
                Box(deck,"Ceramic wear tile",new Vector3((x+.5f)*w-area.width/2,-.035f,(z+.5f)*d-area.height/2),
                    new Vector3(w-.033f,.07f,d-.033f),ceramic);
        for(int sign=-1;sign<=1;sign+=2)
        {
            Box(deck,"Riveted edge beam",new Vector3(sign*(area.width/2-.063f),-.13f,0),
                new Vector3(.135f,.22f,area.height),trim);
            Box(deck,"Deck end beam",new Vector3(0,-.13f,sign*(area.height/2-.063f)),
                new Vector3(area.width,.22f,.135f),trim);
            Box(deck,"Underslung hydraulic rail",new Vector3(sign*area.width*.30f,-1.21f,0),
                new Vector3(.32f,.32f,area.height*.9f),steel);
        }
        return deck;
    }

    static Material Finish(Shader shader,Color color,Color emission,float metallic)
    {
        var material=new Material(shader){color=color};
        material.SetFloat("_Metallic",metallic);
        material.SetFloat("_Glossiness",.52f);
        if(emission.maxColorComponent>0)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor",emission);
        }
        return material;
    }

    static Transform Group(Transform parent,string title,Vector3 position)
    {
        var child=new GameObject(title).transform;
        child.SetParent(parent,false);
        child.localPosition=position;
        return child;
    }

    static Renderer Box(Transform parent,string title,Vector3 position,Vector3 size,Material surface)
    {
        var child=GameObject.CreatePrimitive(PrimitiveType.Cube);
        child.name=title;
        child.transform.SetParent(parent,false);
        child.transform.localPosition=position;
        child.transform.localScale=size;
        child.GetComponent<Collider>().enabled=false;
        var render=child.GetComponent<Renderer>();
        render.sharedMaterial=surface;
        return render;
    }

    // A bit indicates a deck that has disconnected from the fixed floor.
    public static int AwayMask(float seconds) => seconds switch
    {
        >=35 and <80 => 0b1111,
        >=80 and <125 => 0b0110,
        >=125 and <166 => 0b1001,
        _ => 0
    };

    public static int WarningMask(float seconds) => AwayMask(seconds+WarningTime)&~AwayMask(seconds);

    public static string Cue(float seconds)
    {
        if(WarningMask(seconds)!=0) return "Amber seams: move back onto the fixed spine.";
        return AwayMask(seconds) switch
        {
            0b1111 => "Cross-shaped floor. Use the pump landings to regroup.",
            0b0110 => "Southwest and northeast decks connected.",
            0b1001 => "Southeast and northwest decks connected.",
            _ => "All decks connected."
        };
    }

    public void Tick(float seconds,float dt,Vector2 first,Vector2 second)
    {
        int requested=AwayMask(seconds);
        for(int i=0;i<4;i++)
        {
            bool away=(requested&(1<<i))!=0;
            Rect area=Corners[i];
            bool held=away && retract[i]==0 && (Near(area,first) || Near(area,second));
            retract[i]=Mathf.MoveTowards(retract[i],away&&!held?1:0,dt/TravelTime);
            Apply(i,retract[i],held || (WarningMask(seconds)&(1<<i))!=0,seconds);
        }
    }

    public void Preview(float seconds)
    {
        int mask=AwayMask(seconds), forecast=WarningMask(seconds);
        for(int i=0;i<4;i++)
        {
            bool away=(mask&(1<<i))!=0;
            float before=seconds-TravelTime;
            bool prior=(AwayMask(before)&(1<<i))!=0;
            float position=away?1:0;
            if(prior!=away)
            {
                float after=seconds;
                for(int step=0;step<7;step++)
                {
                    float mid=(before+after)*.5f;
                    if (((AwayMask(mid)&(1<<i))!=0)==away) after=mid;
                    else before=mid;
                }
                float progress=Mathf.Clamp01((seconds-after)/TravelTime);
                position=away?progress:1-progress;
            }
            retract[i]=position;
            Apply(i,position,(forecast&(1<<i))!=0,seconds);
        }
    }

    static bool Near(Rect area,Vector2 point) =>
        point.x>=area.xMin-.42f && point.x<=area.xMax+.42f &&
        point.y>=area.yMin-.42f && point.y<=area.yMax+.42f;

    void Apply(int i,float position,bool warning,float seconds)
    {
        Rect area=Corners[i];
        float sink=Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.66f,position));
        float slide=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.27f,1,position));
        decks[i].localPosition=restPositions[i]+new Vector3(Mathf.Sign(area.center.x)*slide*4.2f,-10.4f*sink,0);
        seamLamps[i].sharedMaterial=warning && Mathf.Repeat(seconds*1.35f,1)<.8f || position>0 ? alert:clear;
        if(supportColliders!=null) supportColliders[i].enabled=position==0;
    }

    public bool IsWalkable(Vector2 point)
    {
        if(Spine.Contains(point)||Crosswalk.Contains(point)) return true;
        for(int i=0;i<4;i++)
            if(retract[i]==0 && Corners[i].Contains(point)) return true;
        return false;
    }

    public Vector3 SurfaceOffset(Vector3 atRest)
    {
        Vector3 local=Root.InverseTransformPoint(atRest);
        for(int i=0;i<4;i++)
            if(Corners[i].Contains(new Vector2(local.x,local.z)))
            {
                return Root.TransformVector(decks[i].localPosition-restPositions[i]);
            }
        return Vector3.zero;
    }

    public Vector2 StepDrone(Vector2 position,Vector2 goal,float speed)
    {
        bool crossedX=Mathf.Sign(position.x)!=Mathf.Sign(goal.x);
        bool crossedY=Mathf.Sign(position.y)!=Mathf.Sign(goal.y);
        if(!IsWalkable(position)) return FixedNeighbor(position);
        Vector2 next=Vector2.MoveTowards(position,goal,speed);
        if(IsWalkable(next)) return next;
        return Vector2.MoveTowards(position,crossedX&&crossedY?Vector2.zero:FixedNeighbor(position),speed);
    }

    Vector2 FixedNeighbor(Vector2 point) =>
        Mathf.Abs(point.x)-6.4f < Mathf.Abs(point.y)-4.5f
            ? new Vector2(Mathf.Clamp(point.x,-5.95f,5.95f),point.y)
            : new Vector2(point.x,Mathf.Clamp(point.y,-4.05f,4.05f));
}
