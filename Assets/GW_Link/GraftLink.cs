using UnityEngine;
namespace Graftwake.Art {
[DisallowMultipleComponent,RequireComponent(typeof(LineRenderer))]
public sealed class GraftLink : MonoBehaviour {
 public Transform playerA, playerB;
 public Vector3 offset = Vector3.up;
 public int Tier {get; private set;}
 LineRenderer line;
 Material mat;
 float hold, phase, blend, surge;
 bool ready;
 void OnEnable(){
  line=GetComponent<LineRenderer>();
  line.enabled=false;
  mat=new Material(Resources.Load<Shader>("GWLinkPulse"));
  line.sharedMaterial=mat;
  line.useWorldSpace=true;
  line.positionCount=2;
  line.textureMode=LineTextureMode.Stretch;
  line.alignment=LineAlignment.View;
  line.widthCurve=AnimationCurve.Constant(0,1,1);
  line.widthMultiplier=1.45f;
  line.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
  line.receiveShadows=false;
 }
 void OnDisable(){
  if(line)line.enabled=false;
  if(Application.isPlaying)Destroy(mat);else DestroyImmediate(mat);
  ready=false;
 }
 void LateUpdate()=>Sample(Time.deltaTime);
 public void Sample(float dt){
  if(!playerA||!playerB||!playerA.gameObject.activeInHierarchy||!playerB.gameObject.activeInHierarchy){
   line.enabled=false;ready=false;return;
  }
  Vector3 a=playerA.position,b=playerB.position;
  float d=Vector3.Distance(a,b);
  if(!ready){Tier=d<4?0:d<8?1:2;blend=Tier;ready=true;hold=surge=0;}
  int next=d>=8.5f?2:d<3.5f?0:Tier==0&&d<4.5f?0:Tier==2&&d>=7.5f?2:1;
  if(next==Tier)hold=0;
  else if((hold+=dt)>=.199999f){Tier=next;hold=0;surge=1;}
  blend=Mathf.MoveTowards(blend,Tier,dt*4);
  phase+=dt*(.68f+.45f*blend);
  surge=Mathf.Max(0,surge-dt*2.2f);
  line.enabled=d>.1f;
  line.SetPosition(0,a+offset);line.SetPosition(1,b+offset);
  mat.SetVector("_Pulse",new Vector4(blend,phase,d,surge));
 }
}
}
