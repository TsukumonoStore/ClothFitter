using System;using System.Collections.Generic;using System.Linq;using UnityEngine;using ClothFit;
// 胴体に左右の胸を付けた形で、動いたときの貫通を調べる
static class MotionTest{
 const float R=.05f,CX=.055f,CZ=.085f;
 static double Torso(double a){double c=Math.Cos(a)/.13,s=Math.Sin(a)/.09;return 1/Math.Sqrt(c*c+s*s);}
 // 中心軸から角度a・高さyの向きに飛ばした光線が、胴体と胸の球のうち最も外で出る距離
 static double Skin(double a,double y,double grow){double r=Torso(a);double dx=Math.Cos(a),dz=Math.Sin(a);
  foreach(int s in new[]{-1,1}){double b=dx*CX*s+dz*CZ,c=CX*CX+CZ*CZ+y*y-R*R,d=b*b-c;if(d>0)r=Math.Max(r,b+Math.Sqrt(d));}return r+grow;}
 // 谷間を張り渡すシャツ: 周囲の最大で広げる
 static double Shirt(double a,double y,double grow){double m=0;for(int i=-6;i<=6;i++)for(int j=-3;j<=3;j++){double b=a+i*.07;m=Math.Max(m,Skin(b,y+j*.008,0)*(1-.35*(1-Math.Cos(i*.07))));}return Math.Max(m,Skin(a,y,0))+grow;}
 static SkinnedMeshRenderer Make(string name,int nt,int ny,Func<double,double,double> r,Transform[] bones,Func<Vector3,BoneWeight> weight){
  var v=new List<Vector3>();var t=new List<int>();for(int j=0;j<=ny;j++)for(int i=0;i<=nt;i++){double a=(i%nt)*2*Math.PI/nt,y=-.2+.4*j/ny,q=r(a,y);v.Add(new Vector3((float)(q*Math.Cos(a)),(float)y,(float)(q*Math.Sin(a))));}
  for(int j=0;j<ny;j++)for(int i=0;i<nt;i++){int a=j*(nt+1)+i,b=a+1,c=a+nt+1,d=c+1;t.AddRange(new[]{a,c,b,b,c,d});}
  return new SkinnedMeshRenderer{name=name,transform=new Transform{localToWorldMatrix=I()},bones=bones,sharedMesh=new Mesh{name=name,v=v.ToArray(),t=t.ToArray(),bindposes=bones.Select(b=>b.worldToLocalMatrix).ToArray(),boneWeights=v.Select(weight).ToArray()}};}
 static Matrix4x4 I(float x=0,float y=0,float z=0)=>new Matrix4x4{m00=1,m11=1,m22=1,m33=1,m03=x,m13=y,m23=z};
 static float Soft(Vector3 p,int s){float d=(p-new Vector3(CX*s,0,CZ+.03f)).magnitude;float t=Math.Max(0,Math.Min(1,1.35f-d/.075f));return t*t*(3-2*t);}
 static BoneWeight BodyWeight(Vector3 p){float l=Soft(p,-1),r=Soft(p,1),k=Math.Max(1,l+r);l/=k;r/=k;return new BoneWeight{weight0=1-l-r,weight1=l,weight2=r,boneIndex0=0,boneIndex1=1,boneIndex2=2};}
 static int Count(SkinnedMeshRenderer body,SkinnedMeshRenderer cloth,Mesh m,Transform[] b,MotionPose p,Vector3[] delta){
  var B=SkinnedSnapshot.Capture(body,body.sharedMesh,body.bones,p);var C=SkinnedSnapshot.Capture(cloth,m,b,p);
  return new ClothFitSolver(C.WorldWith(delta),C.triangles,new BodySurface(B.world,B.triangles),new FitSettings()).Solve(true,null).penetratingBefore;}
 public static void Run(Action<string,bool,string> check){
  var chest=new Transform{name="Chest",localToWorldMatrix=I()};
  Func<string,int,Transform> br=(n,s)=>new Transform{name=n,parent=chest,localToWorldMatrix=I(CX*s,0,CZ-.02f)};
  var L=br("Breast_L",-1);var Rr=br("Breast_R",1);var body=Make("Body",150,90,(a,y)=>Skin(a,y,0),new[]{chest,L,Rr},BodyWeight);
  foreach(float gap in new[]{.002f,.004f}){
   // 服は体より粗く、揺れボーンのウェイトを持たない
   var cloth=Make("Shirt",80,50,(a,y)=>Shirt(a,y,gap),new[]{new Transform{name="Chest",localToWorldMatrix=I()}},p=>new BoneWeight{weight0=1});
   var set=new HashSet<Transform>{L,Rr};var bodies=new List<SkinnedMeshRenderer>{body};var w=System.Diagnostics.Stopwatch.StartNew();
   var s=new PhysBoneSync(bodies,set,set).Apply(cloth,.04f,.03f);var ms=new MotionSettings();var f=new MotionFitter(bodies,set,new FitSettings(),ms);var r=f.Fit(cloth,s.mesh,s.bones,null);long time=w.ElapsedMilliseconds;
   check("動き補正 隙間"+gap*1000+"mm",r.restAfter==0&&r.motionAfter==0&&r.motionBefore>0,"静止 "+r.restBefore+"→"+r.restAfter+" 動き "+r.motionBefore+"→"+r.motionAfter+" 最悪="+r.worstPose+" 移動"+(r.maxMove*1000).ToString("0.0")+"mm "+time+"ms");
   // 補正に使っていない中間・組み合わせ姿勢で確認
   var roots=MotionPose.FindRoots(bodies,set);var rnd=new Random(7);Func<float> u=()=>(float)(rnd.NextDouble()*2-1);int raw=0,syncOnly=0,final=0,bad=0;var zero=new Vector3[cloth.sharedMesh.v.Length];
   for(int i=0;i<60;i++){float x=u(),y=u(),k=Math.Max(1,(float)Math.Sqrt(x*x+y*y));var p=MotionPose.Make("乱数",roots,ms,up:x/k,inward:i%2==0?y/k:0,side:i%2==0?0:y/k,stretch:u());
    raw+=Count(body,cloth,cloth.sharedMesh,cloth.bones,p,zero);syncOnly+=Count(body,cloth,s.mesh,s.bones,p,zero);int c=Count(body,cloth,s.mesh,s.bones,p,r.delta);final+=c;if(c>0)bad++;}
   check("  未使用の60姿勢",raw>1000&&final<=raw/200,"元 "+raw+" → 同期だけ "+syncOnly+" → 補正後 "+final+"（"+bad+"姿勢に残り）");
  }
  Hard(check,body,chest,L,Rr);}
 // 同期だけでは足りない条件: 粗い服、大きい揺れ、重ね着
 static void Hard(Action<string,bool,string> check,SkinnedMeshRenderer body,Transform chest,Transform L,Transform Rr){
  var set=new HashSet<Transform>{L,Rr};var bodies=new List<SkinnedMeshRenderer>{body};
  foreach(var res in new[]{new[]{44,26},new[]{30,18}}){
   var ms=new MotionSettings{angle=35f,squish=.5f};var settings=new FitSettings();
   var f=new MotionFitter(bodies,set,settings,ms);var sync=new PhysBoneSync(bodies,set,set);
   Func<string,float,int[],SkinnedMeshRenderer> make=(n,g,q)=>Make(n,q[0],q[1],(a,y)=>Shirt(a,y,g),new[]{new Transform{name="Chest",localToWorldMatrix=I()}},p=>new BoneWeight{weight0=1});
   var inner=make("内側",.002f,res);var outer=make("外側",.005f,new[]{60,36});
   var s=sync.Apply(inner,.04f,.03f);var r=f.Fit(inner,s.mesh,s.bones,null);
   var roots=MotionPose.FindRoots(bodies,set);var rnd=new Random(3);Func<float> u=()=>(float)(rnd.NextDouble()*2-1);
   var poses=Enumerable.Range(0,40).Select(i=>{float x=u(),y=u(),k=Math.Max(1,(float)Math.Sqrt(x*x+y*y));return MotionPose.Make("乱数",roots,ms,up:x/k,inward:y/k,stretch:u());}).ToList();
   var zero=new Vector3[inner.sharedMesh.v.Length];var rest=SkinnedSnapshot.Capture(inner,s.mesh,s.bones,null);
   var one=rest.ToMeshSpace(new ClothFitSolver(rest.world,rest.triangles,new BodySurface(SkinnedSnapshot.Capture(body).world,body.sharedMesh.t),settings).Solve(false,null).displacement);
   int raw=poses.Sum(p=>Count(body,inner,inner.sharedMesh,inner.bones,p,zero)),still=poses.Sum(p=>Count(body,inner,s.mesh,s.bones,p,one)),done=poses.Sum(p=>Count(body,inner,s.mesh,s.bones,p,r.delta));
   check("厳しい条件 "+res[0]+"x"+res[1],r.restAfter==0&&done<=raw/100&&done<=still,"動き "+r.motionBefore+"→"+r.motionAfter+" 最悪="+r.worstPose+" 移動"+(r.maxMove*1000).ToString("0.0")+"mm / 未使用40姿勢 元 "+raw+" → 静止修正+同期 "+still+" → 動き補正 "+done);
   f.AddLayer(inner,s.mesh,s.bones,r.delta);var so=sync.Apply(outer,.04f,.03f);var ro=f.Fit(outer,so.mesh,so.bones,null);
   check("  重ね着の外側",ro.restAfter==0&&ro.motionAfter<=ro.motionBefore/50,"静止 "+ro.restBefore+"→"+ro.restAfter+" 動き "+ro.motionBefore+"→"+ro.motionAfter+" 最悪="+ro.worstPose+" 移動"+(ro.maxMove*1000).ToString("0.0")+"mm");
   check("  中断できる",f.Fit(outer,so.mesh,so.bones,x=>x>.3f)==null,"");
  }}
}
