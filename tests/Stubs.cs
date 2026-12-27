using System; using System.Collections.Generic; using System.Linq;
namespace UnityEngine {
 public struct Vector3 { public float x,y,z; public Vector3(float a,float b,float c){x=a;y=b;z=c;}
  public static Vector3 zero=>new Vector3(0,0,0); public float this[int i]=>i==0?x:i==1?y:z;
  public static Vector3 operator+(Vector3 a,Vector3 b)=>new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);
  public static Vector3 operator-(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
  public static Vector3 operator*(Vector3 a,float f)=>new Vector3(a.x*f,a.y*f,a.z*f);
  public static Vector3 operator/(Vector3 a,float f)=>new Vector3(a.x/f,a.y/f,a.z/f);
  public static bool operator==(Vector3 a,Vector3 b)=>(a-b).sqrMagnitude<9.99999944e-11f; public static bool operator!=(Vector3 a,Vector3 b)=>!(a==b);
  public override bool Equals(object o)=>false; public override int GetHashCode()=>0;
  public static float Dot(Vector3 a,Vector3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
  public static Vector3 Cross(Vector3 a,Vector3 b)=>new Vector3(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
  public float sqrMagnitude=>Dot(this,this); public float magnitude=>(float)Math.Sqrt(sqrMagnitude);
  public static Vector3 Min(Vector3 a,Vector3 b)=>new Vector3(Math.Min(a.x,b.x),Math.Min(a.y,b.y),Math.Min(a.z,b.z));
  public static Vector3 Max(Vector3 a,Vector3 b)=>new Vector3(Math.Max(a.x,b.x),Math.Max(a.y,b.y),Math.Max(a.z,b.z));
  public static Vector3 ClampMagnitude(Vector3 v,float m)=>v.magnitude>m?v*(m/v.magnitude):v; }
 public struct Vector4 { public float x,y,z,w; public Vector4(float a,float b,float c,float d){x=a;y=b;z=c;w=d;} }
 public static class Mathf { public static float Abs(float f)=>Math.Abs(f); public static float Clamp(float v,float a,float b)=>Math.Max(a,Math.Min(b,v)); }
 public struct Matrix4x4 { public float m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23,m30,m31,m32,m33;
  float[] A(){return new[]{m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23,m30,m31,m32,m33};}
  static Matrix4x4 F(float[] a){Matrix4x4 m;m.m00=a[0];m.m01=a[1];m.m02=a[2];m.m03=a[3];m.m10=a[4];m.m11=a[5];m.m12=a[6];m.m13=a[7];m.m20=a[8];m.m21=a[9];m.m22=a[10];m.m23=a[11];m.m30=a[12];m.m31=a[13];m.m32=a[14];m.m33=a[15];return m;}
  public static Matrix4x4 operator*(Matrix4x4 l,Matrix4x4 r){var a=l.A();var b=r.A();var c=new float[16];for(int i=0;i<4;i++)for(int j=0;j<4;j++)for(int k=0;k<4;k++)c[i*4+j]+=a[i*4+k]*b[k*4+j];return F(c);}
  public Vector3 MultiplyVector(Vector3 v)=>new Vector3(m00*v.x+m01*v.y+m02*v.z,m10*v.x+m11*v.y+m12*v.z,m20*v.x+m21*v.y+m22*v.z);
  public Vector3 MultiplyPoint3x4(Vector3 v)=>MultiplyVector(v)+new Vector3(m03,m13,m23);
  public float determinant=>m00*(m11*m22-m12*m21)-m01*(m10*m22-m12*m20)+m02*(m10*m21-m11*m20);
  public Matrix4x4 inverse{get{float d=1/determinant;var r=new Matrix4x4();r.m33=1;
   r.m00=(m11*m22-m12*m21)*d;r.m01=(m02*m21-m01*m22)*d;r.m02=(m01*m12-m02*m11)*d;
   r.m10=(m12*m20-m10*m22)*d;r.m11=(m00*m22-m02*m20)*d;r.m12=(m02*m10-m00*m12)*d;
   r.m20=(m10*m21-m11*m20)*d;r.m21=(m01*m20-m00*m21)*d;r.m22=(m00*m11-m01*m10)*d;
   var t=r.MultiplyVector(new Vector3(m03,m13,m23));r.m03=-t.x;r.m13=-t.y;r.m23=-t.z;return r;}} }
 public struct Quaternion { Vector3 u; float w;
  public static Quaternion FromToRotation(Vector3 a,Vector3 b){Quaternion q;q.u=Vector3.Cross(a,b);q.w=1+Vector3.Dot(a,b);float n=(float)Math.Sqrt(q.u.sqrMagnitude+q.w*q.w);q.u=q.u/n;q.w/=n;return q;}
  public static Vector3 operator*(Quaternion q,Vector3 v){var t=Vector3.Cross(q.u,v)*2;return v+t*q.w+Vector3.Cross(q.u,t);} }
 public struct Vector2{public Vector2(float a,float b){}} public struct Color{public static Color red;}
 public struct BoneWeight{public float weight0,weight1,weight2,weight3;public int boneIndex0,boneIndex1,boneIndex2,boneIndex3;}
 public enum MeshTopology{Triangles,Quads,Lines}
 [Flags] public enum HideFlags{None=0,HideAndDontSave=61}
 public class Object{public string name="x";public HideFlags hideFlags;public static T Instantiate<T>(T o)where T:Object{var m=o as Mesh;return (T)(object)m.Copy();}public static void DestroyImmediate(Object o){}
  public static implicit operator bool(Object o)=>o!=null;}
 public class ScriptableObject:Object{public static T CreateInstance<T>()where T:ScriptableObject{return null;}}
 public class SerializeField:Attribute{}
 public class Mesh:Object{public Vector3[] v,n=new Vector3[0];public Vector4[] tn=new Vector4[0];public int[] t;public List<string> names=new List<string>();public List<Vector3[]> shapes=new List<Vector3[]>();
  public Mesh Copy()=>new Mesh{v=(Vector3[])v.Clone(),n=(Vector3[])n.Clone(),tn=tn,t=t,names=names.ToList(),shapes=shapes.ToList(),bindposes=bindposes,boneWeights=boneWeights};
  public Vector3[] vertices{get=>(Vector3[])v.Clone();set=>v=value;}public Vector3[] normals{get=>(Vector3[])n.Clone();set=>n=value;}public Vector4[] tangents{get=>(Vector4[])tn.Clone();set=>tn=value;}
  public int subMeshCount=>1;public MeshTopology GetTopology(int s)=>MeshTopology.Triangles;public int[] GetTriangles(int s)=>(int[])t.Clone();
  public Matrix4x4[] bindposes{get;set;}public BoneWeight[] boneWeights{get;set;}
  public int blendShapeCount=>names.Count;public int GetBlendShapeFrameCount(int s)=>1;public float GetBlendShapeFrameWeight(int s,int f)=>100;public int GetBlendShapeIndex(string s)=>names.IndexOf(s);
  public void GetBlendShapeFrameVertices(int s,int f,Vector3[] a,Vector3[] b,Vector3[] c){shapes[s].CopyTo(a,0);}
  public void AddBlendShapeFrame(string s,float w,Vector3[] a,Vector3[] b,Vector3[] c){names.Add(s);shapes.Add(a);}public void RecalculateBounds(){} }
 public class Component:Object{public Transform transform;public GameObject gameObject;}
 public class MonoBehaviour:Component{} public enum FontStyle{Bold} public class Transform:Component{public Matrix4x4 worldToLocalMatrix=>localToWorldMatrix.inverse;public List<Transform> kids=new List<Transform>();public Transform parent;public int childCount=>kids.Count;public Transform GetChild(int i)=>kids[i];public bool IsChildOf(Transform t){for(var p=this;p!=null;p=p.parent)if(p==t)return true;return false;}public Matrix4x4 localToWorldMatrix;public Vector3 right,up;}
 public class Renderer:Component{} public class SkinnedMeshRenderer:Renderer{public Mesh sharedMesh;public Transform[] bones;public Dictionary<int,float> w=new Dictionary<int,float>();public float GetBlendShapeWeight(int i)=>w.ContainsKey(i)?w[i]:0;public void SetBlendShapeWeight(int i,float f){w[i]=f;}}
 public class GameObject:Object{public Transform transform;public bool activeInHierarchy;public T[] GetComponentsInChildren<T>(bool b)=>null;}
 public class Camera:Component{} public class Shader:Object{public static Shader Find(string s)=>null;}
 public class Material:Object{public Material(Shader s){}public void SetInt(string s,int i){}public bool SetPass(int i)=>true;}
 public static class GL{public const int LINES=1;public static void Begin(int i){}public static void End(){}public static void Color(Color c){}public static void Vertex(Vector3 v){}}
 public static class Debug{public static void LogException(Exception e){}} public enum TextAnchor{MiddleLeft}
 public enum EventType{Repaint} public class Event{public static Event current;public EventType type;}
}
namespace UnityEngine.Rendering{public enum CompareFunction{Always=8}}
namespace UnityEngine.UIElements{using UnityEngine;
 public struct StyleLength{public static implicit operator StyleLength(float f)=>default(StyleLength);} public struct StyleFloat{public static implicit operator StyleFloat(float f)=>default(StyleFloat);}
 public struct StyleEnum<T>{public static implicit operator StyleEnum<T>(T f)=>default(StyleEnum<T>);} public enum FlexDirection{Row}
 public class IStyle{public StyleLength paddingLeft,paddingRight,paddingTop,marginTop,marginBottom,flexBasis,width,height;public StyleFloat flexGrow,flexShrink;public StyleEnum<FlexDirection> flexDirection;public StyleEnum<TextAnchor> unityTextAlign;public StyleEnum<FontStyle> unityFontStyleAndWeight;}
 public class VisualElement{public IStyle style;public string tooltip{get;set;}public void Add(VisualElement e){}public void Clear(){}}
 public class Label:VisualElement{public Label(string s){}} public class ScrollView:VisualElement{} public class Button:VisualElement{public Button(Action a){}public string text{get;set;}}
 public class ChangeEvent<T>{public T newValue;} public class BaseField<T>:VisualElement{public T value{get;set;}public void SetValueWithoutNotify(T v){}public void RegisterValueChangedCallback(Action<ChangeEvent<T>> a){}}
 public class Slider:BaseField<float>{public Slider(string s,float a,float b){}public bool showInputField{get;set;}} public class SliderInt:BaseField<int>{public SliderInt(string s,int a,int b){}public bool showInputField{get;set;}}
 public class Toggle:BaseField<bool>{public Toggle(string s){}} public class DropdownField:BaseField<string>{public DropdownField(string l,List<string> c,int i){}public DropdownField(List<string> c,int i){}}
 public enum HelpBoxMessageType{Info,Warning,Error} public class HelpBox:VisualElement{public HelpBox(string s,HelpBoxMessageType t){}public string text{get;set;}public HelpBoxMessageType messageType{get;set;}}
}
namespace UnityEditor.UIElements{public class ObjectField:UnityEngine.UIElements.BaseField<UnityEngine.Object>{public ObjectField(string s){}public Type objectType{get;set;}public bool allowSceneObjects{get;set;}}}
namespace UnityEditor{using UnityEngine;
 public class SerializedObject{public SerializedObject(Object o){}public SerializedProperty FindProperty(string s)=>null;} public class SerializedProperty{public Object objectReferenceValue;public bool isArray;public int arraySize,enumValueIndex;public SerializedProperty GetArrayElementAtIndex(int i)=>null;} public class MenuItem:Attribute{public MenuItem(string s){}} public class EditorWindow:ScriptableObject{public Vector2 minSize{get;set;}public UnityEngine.UIElements.VisualElement rootVisualElement;public static T GetWindow<T>(string s)where T:EditorWindow=>null;}
 public class SceneView{public Camera camera;public static event Action<SceneView> duringSceneGui;public static void RepaintAll(){}}
 public static class PlayerSettings{public static bool legacyClampBlendShapeWeights;} public static class EditorApplication{public static bool isPlayingOrWillChangePlaymode;}
 public static class EditorUtility{public static bool IsPersistent(Object o)=>false;public static void ClearProgressBar(){}public static void DisplayProgressBar(string a,string b,float f){}public static bool DisplayCancelableProgressBar(string a,string b,float f)=>false;}
 public static class EditorGUIUtility{public static void PingObject(Object o){}}
 public static class Undo{public static void IncrementCurrentGroup(){}public static void SetCurrentGroupName(string s){}public static int GetCurrentGroup()=>0;public static void RecordObject(Object o,string s){}public static void CollapseUndoOperations(int i){}}
 public static class PrefabUtility{public static void RecordPrefabInstancePropertyModifications(Object o){}}
 public static class AssetDatabase{public static bool IsValidFolder(string s)=>true;public static string CreateFolder(string a,string b)=>"";public static string GenerateUniqueAssetPath(string s)=>s;public static void CreateAsset(Object o,string s){}public static void AddObjectToAsset(Object o,Object p){}public static string GetAssetPath(Object o)=>"";public static Object[] LoadAllAssetsAtPath(string s)=>null;public static void SaveAssets(){}}
}
