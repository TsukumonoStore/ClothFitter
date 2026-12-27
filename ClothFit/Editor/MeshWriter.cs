using System.IO;
using UnityEditor;
using UnityEngine;

namespace ClothFit
{
    /// <summary>変形結果を新しいメッシュアセットとして保存する。元のメッシュは書き換えない。</summary>
    public static class MeshWriter
    {
        const string Folder = "Assets/ClothFit_Generated";
        const string ShapeName = "ClothFit";

        public static Mesh Create(Mesh source, Vector3[] delta, bool asBlendShape, bool updateNormals, out string shapeName)
        {
            Mesh mesh = Object.Instantiate(source);
            Vector3[] before = source.vertices;
            var after = new Vector3[before.Length];
            for (int i = 0; i < before.Length; i++) after[i] = before[i] + delta[i];

            Vector3[] normals = source.normals;
            Vector4[] tangents = source.tangents;
            var normalDelta = new Vector3[before.Length];
            var tangentDelta = new Vector3[before.Length];
            if (updateNormals && normals.Length == before.Length)
                RotateNormals(source, before, after, normals, tangents, normalDelta, tangentDelta);

            shapeName = null;
            if (asBlendShape)
            {
                shapeName = ShapeName;
                for (int n = 2; mesh.GetBlendShapeIndex(shapeName) >= 0; n++) shapeName = ShapeName + "_" + n;
                mesh.AddBlendShapeFrame(shapeName, 100f, delta, normalDelta, tangentDelta);
            }
            else
            {
                mesh.vertices = after;
                if (updateNormals && normals.Length == before.Length)
                {
                    mesh.normals = normals;
                    if (tangents.Length == before.Length) mesh.tangents = tangents;
                }
                mesh.RecalculateBounds();
            }
            return mesh;
        }

        /// <summary>
        /// 面の向きが変わった分だけ元の法線を回す。
        /// 計算し直さないので、手で調整された法線（トゥーン向けなど）の特徴が残る。
        /// </summary>
        static void RotateNormals(Mesh source, Vector3[] before, Vector3[] after, Vector3[] normals, Vector4[] tangents,
                                  Vector3[] normalDelta, Vector3[] tangentDelta)
        {
            int n;
            int[] map = MeshTools.Weld(before, out n);
            int[] tris = MeshTools.RemapTriangles(SkinnedSnapshot.ReadTriangles(source), map);
            Vector3[] n0 = MeshTools.SmoothNormals(MeshTools.PickUnique(before, map, n), tris);
            Vector3[] n1 = MeshTools.SmoothNormals(MeshTools.PickUnique(after, map, n), tris);
            for (int i = 0; i < before.Length; i++)
            {
                Vector3 a = n0[map[i]], b = n1[map[i]];
                if (a == Vector3.zero || b == Vector3.zero || Vector3.Dot(a, b) < 0f) continue;
                Quaternion q = Quaternion.FromToRotation(a, b);
                Vector3 rotated = q * normals[i];
                normalDelta[i] = rotated - normals[i];
                normals[i] = rotated;
                if (tangents.Length != before.Length) continue;
                Vector4 t = tangents[i];
                var t0 = new Vector3(t.x, t.y, t.z);
                Vector3 t1 = q * t0;
                tangentDelta[i] = t1 - t0;
                tangents[i] = new Vector4(t1.x, t1.y, t1.z, t.w);
            }
        }

        public static void Save(Mesh mesh, Mesh source)
        {
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "ClothFit_Generated");
            Mesh original = FindOriginal(source);
            if (original == null) original = source;
            string name = original.name;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            string path = AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + name + "_fit.asset");
            AssetDatabase.CreateAsset(mesh, path);

            var record = ScriptableObject.CreateInstance<ClothFitRecord>();
            record.name = "ClothFitRecord";
            record.originalMesh = original;
            AssetDatabase.AddObjectToAsset(record, mesh);
        }

        /// <summary>このツールが作ったメッシュなら変形前のメッシュを、そうでなければ null を返す。</summary>
        public static Mesh FindOriginal(Mesh mesh)
        {
            string path = AssetDatabase.GetAssetPath(mesh);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".asset")) return null;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var record = o as ClothFitRecord;
                if (record != null) return record.originalMesh;
            }
            return null;
        }
    }
}
