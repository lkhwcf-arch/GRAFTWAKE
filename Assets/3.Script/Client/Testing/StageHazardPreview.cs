using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections.Generic;

namespace N3.Client.Testing
{
    public sealed class StageHazardPreview : MonoBehaviour
    {
        static readonly string[] Areas = { "1", "1-2", "2", "2-2", "3", "3-2", "3-3", "4" };
        static readonly string[] Patterns = { "Walls", "Spikes", "Projectiles", "Projectiles / Spikes", "Laser", "Laser / Projectiles", "Laser / Projectiles / Spikes", "Laser / Sweep" };
        enum Hazard { Wall = 0, Spike = 1, Shot = 2, Beam = 3, Sweep = 4 }
        static readonly Hazard[][] Sequences = {
            new[] { Hazard.Wall, Hazard.Wall },
            new[] { Hazard.Spike, Hazard.Spike },
            new[] { Hazard.Shot, Hazard.Shot },
            new[] { Hazard.Shot, Hazard.Spike },
            new[] { Hazard.Beam, Hazard.Beam },
            new[] { Hazard.Beam, Hazard.Shot },
            new[] { Hazard.Beam, Hazard.Shot, Hazard.Spike },
            new[] { Hazard.Sweep, Hazard.Beam }
        };
        static readonly Hazard[] Secondary = {
            Hazard.Spike, Hazard.Shot, Hazard.Spike, Hazard.Shot,
            Hazard.Spike, Hazard.Shot, Hazard.Spike, Hazard.Spike
        };
        static readonly int[] SecondarySide = { 1, -1, 1, -1, -1, 1, 1, -1 };
        const float SecondaryWarning = 2.85f;
        const float SecondaryLive = 3.53f;
        const float SecondaryEnd = 4.53f;
        const float Cycle = 5f;
        const float Telegraph = 1.35f;
        const float ImpactEnd = 3.9f;
        readonly List<Material> materials = new();
        Transform deck, player, hub, beam, warning, shot, wallA, wallB, sweep;
        readonly Transform[] spikes = new Transform[7];
        readonly Transform[] flankSpikes = new Transform[9];
        Transform flankWarning, flankShot;
        bool secondaryVisible;
        float time, immunity;
        int area, hits;
        Material iron, amber, hot, cyan, edge;

        void Start()
        {
            iron = Coat("Charcoal steel", new Color(.12f,.16f,.18f), false);
            amber = Coat("Warning amber", new Color(1f,.48f,.055f), true);
            hot = Coat("Hazard red", new Color(1f,.1f,.07f), true);
            cyan = Coat("Player teal", new Color(.1f,.85f,.72f), true);
            edge = Coat("Brushed frame", new Color(.27f,.32f,.34f), false);
            deck = Shape("Arena foundation", PrimitiveType.Cube, iron, new Vector3(0,-.55f,0), new Vector3(18,1,14));
            for (int x = -4; x <= 4; x++)
                for (int z = -3; z <= 3; z++)
                    Shape("Deck plate", PrimitiveType.Cube, (x+z)%3==0?edge:iron,
                        new Vector3(x*2,-.05f,z*2), new Vector3(1.97f,.1f,1.97f));
            for (int side = -1; side <= 1; side += 2)
            {
                Shape("Field rim", PrimitiveType.Cube, edge, new Vector3(8.9f*side,.16f,0), new Vector3(.2f,.3f,14));
                Shape("Launcher socket", PrimitiveType.Cube, iron, new Vector3(9.3f*side,.5f,0), new Vector3(.8f,1,2.1f));
            }
            player = Shape("Test player", PrimitiveType.Capsule, cyan, new Vector3(0,.68f,-4), new Vector3(.68f,.68f,.68f));
            hub = Shape("Rotating emitter", PrimitiveType.Cylinder, iron, new Vector3(0,.22f,0), new Vector3(1.05f,.22f,1.05f));
            beam = Shape("Active beam", PrimitiveType.Cube, hot, Vector3.zero, new Vector3(.22f,.22f,1));
            warning = Shape("Floor warning", PrimitiveType.Cube, amber, Vector3.zero, Vector3.one);
            shot = Shape("Projectile", PrimitiveType.Sphere, hot, Vector3.zero, Vector3.one*.56f);
            wallA = Shape("Moving boundary A", PrimitiveType.Cube, edge, Vector3.zero, Vector3.one);
            wallB = Shape("Moving boundary B", PrimitiveType.Cube, edge, Vector3.zero, Vector3.one);
            sweep = Shape("Boss sweep placeholder", PrimitiveType.Cube, hot, Vector3.zero, Vector3.one);
            for (int i=0;i<spikes.Length;i++)
                spikes[i] = Shape("Spike piston", PrimitiveType.Cylinder, hot, Vector3.zero, new Vector3(.31f,.64f,.31f));
            flankWarning = Shape("Secondary warning", PrimitiveType.Cube, amber, Vector3.zero, Vector3.one);
            flankShot = Shape("Secondary projectile", PrimitiveType.Sphere, hot, Vector3.zero, Vector3.one);
            for (int i = 0; i < flankSpikes.Length; i++)
                flankSpikes[i] = Shape("Secondary spike piston", PrimitiveType.Cylinder, hot, Vector3.zero, new Vector3(.4f,.55f,.4f));
            Shape("Arrival threshold", PrimitiveType.Cube, cyan, new Vector3(0,.025f,-6.85f), new Vector3(2.8f,.04f,.22f));
            Shape("Exit threshold", PrimitiveType.Cube, cyan, new Vector3(0,.025f,6.85f), new Vector3(2.8f,.04f,.22f));
            ApplyPattern(0);
        }

        void Update()
        {
            var keys = Keyboard.current;
            if (keys != null)
            {
                var numbers = new[] {keys.digit1Key,keys.digit2Key,keys.digit3Key,keys.digit4Key,keys.digit5Key,keys.digit6Key,keys.digit7Key,keys.digit8Key};
                for(int i=0;i<numbers.Length;i++) if(numbers[i].wasPressedThisFrame) Select(i);
                if(keys.rKey.wasPressedThisFrame) Select(area);
                Vector3 direction = new((keys.dKey.isPressed?1:0)-(keys.aKey.isPressed?1:0),0,(keys.wKey.isPressed?1:0)-(keys.sKey.isPressed?1:0));
                player.position += Vector3.ClampMagnitude(direction,1)*5f*Time.deltaTime;
            }
            var p=player.position;
            player.position = new Vector3(Mathf.Clamp(p.x,-8.4f,8.4f),p.y,Mathf.Clamp(p.z,-6.4f,6.4f));
            immunity = Mathf.Max(0, immunity-Time.deltaTime);
            time += Time.deltaTime;
            ApplyPattern(time);
        }

        void Select(int index)
        {
            area=index;
            time=0;
            hits=0;
            immunity=0;
            player.position=new Vector3(0,.68f,-4);
        }

        void ApplyPattern(float clock)
        {
            var list = Sequences[area];
            int beat = Mathf.FloorToInt(clock/Cycle);
            float local = clock%Cycle;
            Hazard hazard = list[beat%list.Length];
            bool live = local>=Telegraph && local<ImpactEnd;
            bool cue = local<Telegraph;
            float progress = Mathf.InverseLerp(Telegraph,ImpactEnd,local);
            beam.gameObject.SetActive(live && hazard==Hazard.Beam);
            shot.gameObject.SetActive(live && hazard==Hazard.Shot);
            sweep.gameObject.SetActive(live && hazard==Hazard.Sweep);
            hub.gameObject.SetActive(hazard==Hazard.Beam);
            warning.gameObject.SetActive(cue);
            foreach(var spike in spikes) spike.gameObject.SetActive(live && hazard==Hazard.Spike);
            wallA.gameObject.SetActive(hazard==Hazard.Wall);
            wallB.gameObject.SetActive(hazard==Hazard.Wall);
            int direction = beat%2==0 ? 1 : -1;
            var position = player.position;
            bool hit = false;
            switch(hazard)
            {
                case Hazard.Wall:
                    bool horizontal = beat%2==0;
                    float openness = Mathf.Clamp01(Mathf.Min((local-Telegraph)/.55f,(ImpactEnd-local)/.55f));
                    Vector3 axis=horizontal?Vector3.forward:Vector3.right;
                    Vector3 size=horizontal?new Vector3(17.4f,1.1f,.28f):new Vector3(.28f,1.1f,13.4f);
                    Vector3 height=Vector3.up*Mathf.Lerp(-.63f,.54f,openness);
                    Pose(wallA,axis*3.45f+height,size);
                    Pose(wallB,-axis*3.45f+height,size);
                    Pose(warning,axis*3.45f+Vector3.up*.025f,new Vector3(size.x,.03f,size.z));
                    if(openness>.6f)
                    {
                        float distance = Vector3.Dot(position,axis);
                        if(Mathf.Abs(distance)>3.13f && Mathf.Abs(distance)<3.72f)
                            player.position -= axis*(distance-Mathf.Sign(distance)*3.11f);
                    }
                    break;
                case Hazard.Spike:
                    float z = direction*1.8f;
                    Pose(warning,new Vector3(0,.025f,z),new Vector3(11.7f,.035f,1.35f));
                    for(int i=0;i<spikes.Length;i++)
                    {
                        float rise=Mathf.Clamp01(Mathf.Min(progress*7,(1-progress)*7));
                        Pose(spikes[i],new Vector3((i-3)*1.7f,-.58f+rise,z),new Vector3(.46f,.62f,.46f));
                    }
                    hit=live && progress>.08f && progress<.92f && Mathf.Abs(position.z-z)<.7f && Mathf.Abs(position.x)<5.85f;
                    break;
                case Hazard.Shot:
                    float lane=direction*2f;
                    Pose(warning,new Vector3(0,.025f,lane),new Vector3(17.6f,.035f,.7f));
                    Pose(shot,new Vector3(direction*Mathf.Lerp(-9,9,progress),.42f,lane),new Vector3(1.1f,.5f,.48f));
                    hit=live && Mathf.Abs(position.x-shot.position.x)<.72f && Mathf.Abs(position.z-lane)<.52f;
                    break;
                case Hazard.Beam:
                    float angle=direction*progress*360f;
                    Vector3 aim=Quaternion.Euler(0,angle,0)*Vector3.forward;
                    float length=Mathf.Min(8.65f/Mathf.Max(.001f,Mathf.Abs(aim.x)),6.65f/Mathf.Max(.001f,Mathf.Abs(aim.z)));
                    Pose(warning,new Vector3(0,.025f,3.3f),new Vector3(.25f,.035f,6.6f));
                    Pose(beam,aim*(length*.5f)+Vector3.up*.18f,new Vector3(.24f,.18f,length));
                    beam.rotation=Quaternion.Euler(0,angle,0);
                    Vector3 flat=new(position.x,0,position.z);
                    float along=Vector3.Dot(flat,aim);
                    hit=live && along>0 && along<length && (flat-along*aim).sqrMagnitude<.2f;
                    break;
                case Hazard.Sweep:
                    float x=direction*4.25f;
                    Pose(warning,new Vector3(x,.025f,0),new Vector3(7.9f,.035f,13.4f));
                    Pose(sweep,new Vector3(x,.22f,Mathf.Lerp(6,-6,progress)),new Vector3(7.9f,.35f,.65f));
                    hit=live && Mathf.Abs(position.x-x)<3.95f && Mathf.Abs(position.z-sweep.position.z)<.55f;
                    break;
            }
            hit |= ApplySecondary(local, position);
            if (hit && immunity<=0) { hits++; immunity=.7f; }
        }

        bool ApplySecondary(float local, Vector3 position)
        {
            Hazard hazard = Secondary[area];
            int side = SecondarySide[area];
            secondaryVisible = local >= SecondaryWarning && local < SecondaryEnd;
            bool cue = secondaryVisible && local < SecondaryLive;
            bool live = secondaryVisible && !cue;
            bool spikePatch = hazard == Hazard.Spike;
            flankWarning.gameObject.SetActive(cue);
            flankShot.gameObject.SetActive(live && !spikePatch);
            foreach (var spike in flankSpikes) spike.gameObject.SetActive(live && spikePatch);
            if (!secondaryVisible) return false;

            float progress = Mathf.InverseLerp(SecondaryLive, SecondaryEnd, local);
            if (spikePatch)
            {
                float x = side * 5.2f;
                const float z = -.7f;
                Pose(flankWarning, new Vector3(x,.028f,z), new Vector3(3.4f,.035f,3.4f));
                float rise = Mathf.Clamp01(Mathf.Min(progress, 1-progress) * 8);
                for (int i = 0; i < flankSpikes.Length; i++)
                    flankSpikes[i].position = new Vector3(x + i%3 - 1, -.38f + rise, z + i/3 - 1);
                return live && rise > .5f && Mathf.Abs(position.x-x)<1.65f && Mathf.Abs(position.z-z)<1.65f;
            }

            float lane = side * 4.7f;
            Pose(flankWarning, new Vector3(0,.028f,lane), new Vector3(17.6f,.035f,.44f));
            Pose(flankShot, new Vector3(side*Mathf.Lerp(-9,9,progress),.42f,lane), new Vector3(.9f,.48f,.48f));
            return live && Mathf.Abs(position.x-flankShot.position.x)<.66f && Mathf.Abs(position.z-lane)<.5f;
        }

        void OnGUI()
        {
            GUI.Box(new Rect(18,18,355,108),"");
            GUI.Label(new Rect(30,27,330,22),$"STAGE {Areas[area]}   |   {Patterns[area]}");
            GUI.Label(new Rect(30,51,330,22),$"{(time%Cycle<Telegraph?"WARNING":time%Cycle<ImpactEnd?"ACTIVE":"RECOVERY")}     Hits: {hits} {(secondaryVisible ? "+ " + Secondary[area] : "")}");
            GUI.Label(new Rect(30,75,330,22),"1–8: select stage    WASD: move    R: restart");
        }

        Material Coat(string label, Color color, bool glow)
        {
            var material=new Material(Shader.Find("Universal Render Pipeline/Lit")) {name=label,color=color};
            if(glow) {material.EnableKeyword("_EMISSION"); material.SetColor("_EmissionColor",color*1.4f);}
            materials.Add(material);
            return material;
        }

        Transform Shape(string label,PrimitiveType type, Material material,Vector3 position,Vector3 scale)
        {
            var obj=GameObject.CreatePrimitive(type);
            obj.name=label;
            obj.transform.SetParent(transform,false);
            obj.GetComponent<Renderer>().sharedMaterial=material;
            Destroy(obj.GetComponent<Collider>());
            Pose(obj.transform,position,scale);
            return obj.transform;
        }

        static void Pose(Transform shape,Vector3 position,Vector3 scale)
        {
            shape.position=position;
            shape.localScale=scale;
        }

        void OnDestroy()
        {
            foreach(var material in materials) Destroy(material);
        }
    }
}
