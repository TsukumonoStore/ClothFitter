using System;using System.Collections.Generic;using System.Linq;using UnityEngine;using ClothFit;
static class T{
 // 半径 r(th,y) の筒。UVの切れ目として th=0/2π の頂点を重複させる
 static void Tube(List<Vector3> v,List<int> t,int nt,int ny,float y0,float y1,Func<double,double,double> r,bool flip=false,float cx=0){
  int o=v.Count;for(int j=0;j<=ny;j++)for(int i=0;i<=nt;i++){double a=(i%nt)*2*Math.PI/nt;double y=y0+(y1-y0)*j/ny;double R=r(a,y);v.Add(new Vector3(cx+(float)(R*Math.Cos(a)),(float)y,(float)(R*Math.Sin(a))));}
  for(int j=0;j<ny;j++)for(int i=0;i<nt;i++){int a=o+j*(nt+1)+i,b=a+1,c=a+nt+1,d=c+1;var q=flip?new[]{a,b,c,b,d,c}:new[]{a,c,b,b,c,d};t.AddRange(q);}}
 static double BodyR(double a,double y)=>0.10+0.02*Math.Sin(y*12)+0.008*Math.Cos(3*a);
 static int fails;static void Check(string n,bool ok,string info=""){Console.WriteLine((ok?"OK   ":"FAIL ")+n+"  "+info);if(!ok)fails++;}
 // 体の解析式で独立に確認: 服の面を細かくサンプルして内側の最大深さ(mm)
 static double Depth(Vector3[] v,int[] t,float cx=0){double w=0;for(int i=0;i<t.Length;i+=3)for(int p=0;p<=4;p++)for(int q=0;q<=4-p;q++){var s=v[t[i]]*(p/4f)+v[t[i+1]]*(q/4f)+v[t[i+2]]*((4-p-q)/4f);double x=s.x-cx,r=Math.Sqrt(x*x+s.z*s.z);w=Math.Max(w,(BodyR(Math.Atan2(s.z,x),s.y)-r)*1000);}return w;}
 static Vector3[] Add(Vector3[] a,Vector3[] d)=>a.Select((x,i)=>x+d[i]).ToArray();
 static Matrix4x4 Tr(float x,float y,float z,float ang=0,float sc=1){float c=(float)Math.Cos(ang)*sc,s=(float)Math.Sin(ang)*sc;return new Matrix4x4{m00=c,m01=-s,m10=s,m11=c,m22=sc,m33=1,m03=x,m13=y,m23=z};}
 static void Sync(){
  Func<Vector3,float> soft=p=>{float d=(p-new Vector3(.11f,.05f,0)).magnitude;float t=Math.Max(0,1-d/.12f);return t*t*(3-2*t);};
  foreach(string kind in new[]{"揺れボーンなし","服専用の揺れボーンあり","服の胸ボーンに拡大あり","体と同じ骨を共有"}){
   var chest=new Transform{name="Chest",localToWorldMatrix=Tr(1,.5f,2)};var br=new Transform{name="Breast_L",localToWorldMatrix=Tr(1.08f,.55f,2)};
   var bv=new List<Vector3>();var bt=new List<int>();Tube(bv,bt,100,120,-.4f,.4f,(a,y)=>.1);
   Func<List<Vector3>,List<int>,float,Transform,Transform,SkinnedMeshRenderer> mk=(vv,tt,amp,c0,b0)=>new SkinnedMeshRenderer{name="服",sharedMesh=new Mesh{v=vv.ToArray(),t=tt.ToArray(),bindposes=new[]{Tr(0,0,0),Tr(-.08f,-.05f,0)},boneWeights=vv.Select(p=>{float w=amp*soft(p);return new BoneWeight{weight0=1-w,weight1=w,boneIndex0=0,boneIndex1=1};}).ToArray()},bones=new[]{c0,b0},transform=new Transform{localToWorldMatrix=Tr(0,0,0)}};
   var body=mk(bv,bt,1,chest,br);
   var cv=new List<Vector3>();var ct=new List<int>();Tube(cv,ct,60,60,-.3f,.3f,(a,y)=>.104);
   bool shared=kind=="体と同じ骨を共有";float sc=kind=="服の胸ボーンに拡大あり"?1.1f:1;
   var cchest=shared?chest:new Transform{name="Chest_wear",localToWorldMatrix=chest.localToWorldMatrix};var cbr=shared?br:new Transform{name="Breast_L.001",localToWorldMatrix=Tr(1.08f,.55f,2,0,sc)};
   var cloth=mk(cv,ct,kind=="揺れボーンなし"?0:.4f,cchest,cbr);
   var before=SkinnedSnapshot.Capture(cloth).world;var set=new HashSet<Transform>{br};
   var sync=new PhysBoneSync(new[]{body},set,set);
   Matrix4x4 rest=br.localToWorldMatrix,swing=Tr(1.095f,.53f,2.01f,-.35f);
   Func<int> pen=()=>{br.localToWorldMatrix=swing;var B=SkinnedSnapshot.Capture(body);var C=SkinnedSnapshot.Capture(cloth);int r=new ClothFitSolver(C.world,C.triangles,new BodySurface(B.world,B.triangles),new FitSettings()).Solve(true,null).penetratingBefore;br.localToWorldMatrix=rest;return r;};
   Matrix4x4 swing1=swing,squish=rest*new Matrix4x4{m00=1.5f,m11=0.8f,m22=1.25f,m33=1};swing=squish;int q0=pen();swing=swing1;int p0=pen();var orig=cloth.sharedMesh;var r1=sync.Apply(cloth,.04f,.03f);cloth.sharedMesh=r1.mesh;cloth.bones=r1.bones;int p1=pen();swing=squish;int q1=pen();swing=swing1;
   var after=SkinnedSnapshot.Capture(cloth).world;double e=0;for(int i=0;i<before.Length;i++)e=Math.Max(e,(before[i]-after[i]).magnitude*1000);
   bool bindOk=cloth.bones.Length==cloth.sharedMesh.bindposes.Length&&cloth.bones[0]==cchest&&cloth.bones[1]==cbr;
   Check("PB同期: "+kind,p0>0&&p1==0&&e<.01&&bindOk,"揺れた時の貫通 "+p0+"→"+p1+" 静止時のずれ"+e.ToString("0.0000")+"mm 置換["+string.Join(",",r1.replacedBones)+"]");
   Check("  つぶれ(不均一な拡大)に追従",q0>0&&q1==0,q0+"→"+q1);
   var r2=sync.Apply(cloth,.04f,.03f);if(r2.mesh!=null){cloth.sharedMesh=r2.mesh;cloth.bones=r2.bones;}var a2=SkinnedSnapshot.Capture(cloth).world;e=0;for(int i=0;i<before.Length;i++)e=Math.Max(e,(before[i]-a2[i]).magnitude*1000);
   Check("  2回実行しても安定",pen()==0&&e<.02&&cloth.bones.Length==r1.bones.Length);
   cloth.bones=cloth.bones.Take(orig.bindposes.Length).ToArray();cloth.sharedMesh=orig;var a3=SkinnedSnapshot.Capture(cloth).world;Check("  元に戻せる",before.Zip(a3,(x,y)=>(x-y).magnitude).Max()==0);
   if(!shared){var far=mk(cv.Select(p=>new Vector3(p.x*2,p.y,p.z*2)).ToList(),ct,0,cchest,cbr);Check("  離れた服は不変",sync.Apply(far,.04f,.03f).mesh==null);
    var skirt=mk(cv,ct,0,cbr,cchest);skirt.bones=new[]{new Transform{name="Skirt",localToWorldMatrix=chest.localToWorldMatrix},cchest};var s2=new PhysBoneSync(new[]{body},set,new HashSet<Transform>{br,skirt.bones[0]});Check("  服自身のPBは優先",s2.Apply(skirt,.04f,.03f).mesh==null);}
  }}
 static void Main(){
  var bv=new List<Vector3>();var bt=new List<int>();Tube(bv,bt,120,150,-.4f,.4f,BodyR);
  var body=new BodySurface(bv.ToArray(),bt.ToArray());float h;Vector3 nn;body.Evaluate(new Vector3(.2f,0,0),1,out h,out nn);Check("体の法線が外向き",h>0);
  foreach(int res in new[]{24,60,140}){var v=new List<Vector3>();var t=new List<int>();Tube(v,t,res,res,-.3f,.3f,(a,y)=>0.112+0.004*Math.Sin(5*a));
   var va=v.ToArray();var ta=t.ToArray();var w=System.Diagnostics.Stopwatch.StartNew();var r=new ClothFitSolver(va,ta,body,new FitSettings()).Solve(false,null);
   var f=Add(va,r.displacement);Check("筒"+res,Depth(f,ta)<0.6&&r.penetratingAfter==0,"深さ "+Depth(va,ta).ToString("0.00")+"→"+Depth(f,ta).ToString("0.00")+"mm 件数 "+r.penetratingBefore+"→"+r.penetratingAfter+" "+w.ElapsedMilliseconds+"ms");
   bool seam=true;for(int j=0;j<=res;j++)if((f[j*(res+1)]-f[j*(res+1)+res]).magnitude>1e-6)seam=false;Check("  UV切れ目が開かない",seam);}
  {var v=new List<Vector3>();var t=new List<int>();Tube(v,t,80,80,-.3f,.3f,(a,y)=>0.116);int k=v.Count;Tube(v,t,80,80,-.3f,.3f,(a,y)=>0.114,true);
   var va=v.ToArray();var r=new ClothFitSolver(va,t.ToArray(),body,new FitSettings()).Solve(false,null);var f=Add(va,r.displacement);double min=9,max=0;for(int i=0;i<k;i++){double d=(new Vector3(f[i].x,0,f[i].z).magnitude-new Vector3(f[i+k].x,0,f[i+k].z).magnitude)*1000;min=Math.Min(min,d);max=Math.Max(max,d);}
   Check("厚みのある服",Depth(f,t.ToArray())<.6&&min>0,"厚み2mm→"+min.ToString("0.00")+"〜"+max.ToString("0.00"));
   // 重ね着: 上着が内側の服に刺さっている
   var b2=body.WithClothing(f,t.ToArray());var jv=new List<Vector3>();var jt=new List<int>();Tube(jv,jt,70,70,-.25f,.25f,(a,y)=>0.117);
   var ja=jv.ToArray();var jr=new ClothFitSolver(ja,jt.ToArray(),b2,new FitSettings()).Solve(false,null);Check("重ね着",jr.penetratingAfter==0&&jr.penetratingBefore>0,jr.penetratingBefore+"→"+jr.penetratingAfter);}
  {var v=new List<Vector3>();var t=new List<int>();Tube(v,t,80,80,-.3f,.3f,(a,y)=>0.16);var r=new ClothFitSolver(v.ToArray(),t.ToArray(),body,new FitSettings()).Solve(false,null);Check("貫通のない服は不変",r.maxMove==0&&r.penetratingBefore==0);}
  {// 小物: 1cmの箱が埋まっている
   var v=new List<Vector3>();var t=new List<int>();float bx=(float)BodyR(0,0);for(int i=0;i<8;i++)v.Add(new Vector3(bx-.003f+(i&1)*.006f,((i>>1)&1)*.01f,((i>>2)&1)*.01f));int[] q={0,2,1,1,2,3,4,5,6,5,7,6,0,1,4,1,5,4,2,6,3,3,6,7,0,4,2,2,4,6,1,3,5,3,7,5};
   var va=v.ToArray();var r=new ClothFitSolver(va,q,body,new FitSettings()).Solve(false,null);var f=Add(va,r.displacement);double e=0;for(int i=0;i<8;i++)for(int j=0;j<8;j++)e=Math.Max(e,Math.Abs((f[i]-f[j]).magnitude-(va[i]-va[j]).magnitude)*1000);Check("小物の形を保つ",e<.3&&r.maxMove>.003&&r.penetratingAfter==0,"形のずれ "+e.ToString("0.000")+"mm 残り"+r.penetratingAfter);}
  {// 脚2本: 左脚だけ貫通
   var b=new List<Vector3>();var tt=new List<int>();Tube(b,tt,80,80,-.4f,.4f,(a,y)=>.05,false,-.056f);Tube(b,tt,80,80,-.4f,.4f,(a,y)=>.05,false,.056f);var legs=new BodySurface(b.ToArray(),tt.ToArray());
   var v=new List<Vector3>();var t=new List<int>();Tube(v,t,60,60,-.3f,.3f,(a,y)=>.048,false,-.056f);int k=v.Count;Tube(v,t,60,60,-.3f,.3f,(a,y)=>.0530,false,.056f);
   var r=new ClothFitSolver(v.ToArray(),t.ToArray(),legs,new FitSettings()).Solve(false,null);float m=0;for(int i=k;i<v.Count;i++)m=Math.Max(m,r.displacement[i].magnitude*1000);Check("反対の脚に影響しない",m<.5&&r.penetratingAfter==0,"右脚の移動 "+m.ToString("0.00")+"mm 残り"+r.penetratingAfter);}
  // スキニング込み: 曲げ+拡大+反転ボーン、シェイプキー、焼き込みとシェイプキー出力
  foreach(float mir in new[]{1f,-1f})foreach(bool shape in new[]{false,true}){
   var v=new List<Vector3>();var t=new List<int>();Tube(v,t,60,60,-.3f,.3f,(a,y)=>0.112);int n=v.Count;
   var b0=new Matrix4x4{m00=mir,m11=1,m22=1,m33=1,m03=.3f};float c=(float)Math.Cos(.5),s=(float)Math.Sin(.5);
   var b1=b0*new Matrix4x4{m00=1.2f*c,m01=-1.2f*s,m10=1.2f*s,m11=1.2f*c,m22=1.2f,m33=1,m13=.02f};var I=new Matrix4x4{m00=1,m11=1,m22=1,m33=1};
   Func<List<Vector3>,List<int>,SkinnedMeshRenderer> mk=(vv,ts)=>new SkinnedMeshRenderer{sharedMesh=new Mesh{v=vv.ToArray(),t=ts.ToArray(),n=vv.Select(p=>MeshTools.Normalize(new Vector3(p.x,0,p.z))).ToArray(),bindposes=new[]{I,I},boneWeights=vv.Select(p=>{float w=Math.Max(0,Math.Min(1,.5f+p.y*5));return new BoneWeight{weight0=w,weight1=1-w,boneIndex0=1,boneIndex1=0};}).ToArray(),names={"slim"},shapes={vv.Select(p=>new Vector3(-p.x*.05f,0,-p.z*.05f)).ToArray()}},bones=new[]{new Transform{localToWorldMatrix=b0},new Transform{localToWorldMatrix=b1}},transform=new Transform{localToWorldMatrix=I}};
   var bs=SkinnedSnapshot.Capture(mk(bv,bt));var bw=new BodySurface(bs.world,bs.triangles);var cr=mk(v,t);cr.w[0]=60;
   var cs=SkinnedSnapshot.Capture(cr);var r=new ClothFitSolver(cs.world,cs.triangles,bw,new FitSettings()).Solve(false,null);
   string nm;var src=cr.sharedMesh;var orig=src.vertices;cr.sharedMesh=MeshWriter.Create(src,cs.ToMeshSpace(r.displacement),shape,true,out nm);if(shape)cr.w[cr.sharedMesh.GetBlendShapeIndex(nm)]=100;
   var again=SkinnedSnapshot.Capture(cr);double e=0;for(int i=0;i<n;i++)e=Math.Max(e,(again.world[i]-(cs.world[i]+r.displacement[i])).magnitude*1000);
   int left=new ClothFitSolver(again.world,again.triangles,bw,new FitSettings()).Solve(true,null).penetratingBefore;bool same=orig.Zip(src.v,(a,b)=>(a-b).magnitude==0).All(x=>x);
   Check("ポーズ付き 反転="+(mir<0)+" キー出力="+shape,e<.01&&left==0&&r.penetratingBefore>0&&same,r.penetratingBefore+"→再検査 "+left+" 誤差"+e.ToString("0.0000")+"mm");}
  {// 規模: 体5万・服5万頂点
   var b=new List<Vector3>();var tt=new List<int>();Tube(b,tt,220,220,-.4f,.4f,BodyR);var B=new BodySurface(b.ToArray(),tt.ToArray());var v=new List<Vector3>();var t=new List<int>();Tube(v,t,220,220,-.3f,.3f,(a,y)=>.112);var w=System.Diagnostics.Stopwatch.StartNew();var r=new ClothFitSolver(v.ToArray(),t.ToArray(),B,new FitSettings()).Solve(false,null);Check("大きいメッシュ",r.penetratingAfter==0,v.Count+"頂点 "+w.ElapsedMilliseconds+"ms");}
  Sync();
  MotionTest.Run((n,ok,i)=>Check(n,ok,i));
  {// ましゅまろPB旧方式: Chest/breast_L(複製)/breast_L(体が使う)/breast_L_end
   Func<string,Transform,Transform> t=(nm,pa)=>{var x=new Transform{name=nm,parent=pa};if(pa!=null)pa.kids.Add(x);return x;};
   var ch=t("Chest",null);var outer=t("breast_L",ch);var inner=t("breast_L",outer);var end=t("breast_L_end",inner);
   var f=PhysBoneFinder.FindSoftBodyRoots(new HashSet<Transform>{ch,inner,end});Check("入れ子の胸ボーンで体側を選ぶ",f.Count==1&&f[0]==inner&&PhysBoneFinder.WithDescendants(inner).Count==2);}
  Console.WriteLine("fails="+fails);}
}
