using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ClothFit
{
    /// <summary>
    /// アバター内のPhysBoneと、それで揺れるボーンを調べる。
    /// SDKを直接参照しないので、VRChat SDKのないプロジェクトでもコンパイルが通る。
    /// </summary>
    public static class PhysBoneFinder
    {
        public class Chain
        {
            public Component component;
            public Transform root;
            public HashSet<Transform> bones = new HashSet<Transform>();
        }

        public static List<Chain> Find(GameObject avatar)
        {
            var result = new List<Chain>();
            foreach (MonoBehaviour c in avatar.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (c == null || c.GetType().Name != "VRCPhysBone") continue;
                var data = new SerializedObject(c);
                SerializedProperty rootProperty = data.FindProperty("rootTransform");
                Transform root = rootProperty == null ? null : rootProperty.objectReferenceValue as Transform;
                if (root == null) root = c.transform;

                var ignored = new HashSet<Transform>();
                SerializedProperty list = data.FindProperty("ignoreTransforms");
                if (list != null && list.isArray)
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var t = list.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
                        if (t != null) ignored.Add(t);
                    }

                var chain = new Chain { component = c, root = root };
                Collect(root, ignored, chain.bones);
                // Multi Child Type が Ignore で枝分かれするとき、根元のボーン自体は揺れない
                SerializedProperty multi = data.FindProperty("multiChildType");
                if (multi != null && multi.enumValueIndex == 0)
                {
                    int children = 0;
                    for (int i = 0; i < root.childCount; i++)
                        if (!ignored.Contains(root.GetChild(i))) children++;
                    if (children > 1) chain.bones.Remove(root);
                }
                result.Add(chain);
            }
            return result;
        }

        // ましゅまろPBのように、PhysBoneを外してビルド時に胸ボーンを動かすギミックがあるため、名前でも探す
        static readonly string[] SoftBodyNames = { "breast", "bust", "boob", "oppai", "胸", "おっぱい", "butt", "oshiri", "尻" };

        /// <summary>体が使っている胸・お尻のボーンのうち、親がすでに含まれないもの。</summary>
        public static List<Transform> FindSoftBodyRoots(HashSet<Transform> usedBones)
        {
            var result = new List<Transform>();
            foreach (Transform t in usedBones)
            {
                if (!IsSoftBody(t.name)) continue;
                bool nested = false;
                for (Transform p = t.parent; p != null && !nested; p = p.parent)
                    nested = usedBones.Contains(p) && IsSoftBody(p.name);
                if (!nested) result.Add(t);
            }
            return result;
        }

        static bool IsSoftBody(string name)
        {
            string n = name.ToLowerInvariant();
            foreach (string s in SoftBodyNames)
                if (n.Contains(s)) return true;
            return false;
        }

        public static HashSet<Transform> WithDescendants(Transform root)
        {
            var bones = new HashSet<Transform>();
            Collect(root, new HashSet<Transform>(), bones);
            return bones;
        }

        static void Collect(Transform t, HashSet<Transform> ignored, HashSet<Transform> bones)
        {
            if (ignored.Contains(t)) return;
            bones.Add(t);
            for (int i = 0; i < t.childCount; i++) Collect(t.GetChild(i), ignored, bones);
        }
    }
}
