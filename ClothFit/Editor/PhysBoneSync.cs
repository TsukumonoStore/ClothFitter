using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace ClothFit
{
    /// <summary>
    /// 体のPhysBoneで揺れるボーンのウェイトを服へ写し、服が体と同じボーンで動くようにする。
    /// 今の見た目は変わらないように、頂点位置を補正する。
    /// </summary>
    public class PhysBoneSync
    {
        public class Result
        {
            public Mesh mesh;               // null = 変更なし
            public Transform[] bones;
            public int changedVertices;
            public List<string> replacedBones = new List<string>();
        }

        struct Influence
        {
            public int bone;                // bodyBones の番号
            public float weight;
        }

        readonly List<Transform> bodyBones = new List<Transform>();
        readonly List<Influence[]> bodyWeights = new List<Influence[]>();
        readonly TriangleBvh bvh;
        readonly int[] bodyTris;

        readonly HashSet<Transform> allPhysBones;
        readonly List<Transform> columns = new List<Transform>();   // 同期するボーン
        readonly int[] columnOfBodyBone;

        public int SyncedBoneCount { get { return columns.Count; } }

        public PhysBoneSync(IEnumerable<SkinnedMeshRenderer> bodies, HashSet<Transform> synced, HashSet<Transform> allPhysBones)
        {
            this.allPhysBones = allPhysBones;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var ids = new Dictionary<Transform, int>();
            foreach (SkinnedMeshRenderer body in bodies)
            {
                SkinnedSnapshot snap = SkinnedSnapshot.Capture(body);
                Transform[] bones = body.bones;
                BoneWeight[] weights = body.sharedMesh.boneWeights;
                if (weights.Length != snap.world.Length) continue;
                int offset = verts.Count;
                verts.AddRange(snap.world);
                tris.AddRange(snap.triangles.Select(t => t + offset));
                foreach (BoneWeight w in weights)
                {
                    var list = new List<Influence>(4);
                    float total = 0f;
                    for (int k = 0; k < 4; k++)
                    {
                        int b = IndexAt(w, k);
                        float value = WeightAt(w, k);
                        if (value <= 0f || b < 0 || b >= bones.Length || bones[b] == null) continue;
                        int id;
                        if (!ids.TryGetValue(bones[b], out id))
                        {
                            id = bodyBones.Count;
                            ids.Add(bones[b], id);
                            bodyBones.Add(bones[b]);
                        }
                        list.Add(new Influence { bone = id, weight = value });
                        total += value;
                    }
                    bodyWeights.Add(list.Select(x => new Influence { bone = x.bone, weight = x.weight / total }).ToArray());
                }
            }
            columnOfBodyBone = new int[bodyBones.Count];
            for (int i = 0; i < bodyBones.Count; i++)
            {
                columnOfBodyBone[i] = -1;
                if (!synced.Contains(bodyBones[i]) || Mathf.Abs(bodyBones[i].localToWorldMatrix.determinant) < 1e-20f) continue;
                columnOfBodyBone[i] = columns.Count;
                columns.Add(bodyBones[i]);
            }
            bodyTris = tris.ToArray();
            bvh = new TriangleBvh(verts.ToArray(), bodyTris);
        }

        /// <param name="reach">体からこの距離まで同期させる（半分までは完全に、そこから先は徐々に弱く）。</param>
        public Result Apply(SkinnedMeshRenderer cloth, float reach, float rigidSize)
        {
            var result = new Result();
            Mesh source = cloth.sharedMesh;
            BoneWeight[] oldWeights = source.boneWeights;
            Matrix4x4[] oldBind = source.bindposes;
            SkinnedSnapshot snap = SkinnedSnapshot.Capture(cloth);
            int n = snap.world.Length, cols = columns.Count;
            if (oldWeights.Length != n || oldBind.Length == 0)
                throw new InvalidOperationException("「" + cloth.name + "」はボーンで動く服ではないため、同期できません。");

            var bones = new List<Transform>(cloth.bones);
            while (bones.Count < oldBind.Length) bones.Add(null);
            if (bones.Count > oldBind.Length) bones.RemoveRange(oldBind.Length, bones.Count - oldBind.Length);
            int oldCount = bones.Count;

            // 服のボーンのうち、体の揺れボーンに当たるもの（服専用の Breast_L など）を探す
            var columnOf = new int[oldCount];
            var ownPhysBone = new bool[oldCount];
            for (int b = 0; b < oldCount; b++)
            {
                columnOf[b] = FindColumn(bones[b]);
                ownPhysBone[b] = columnOf[b] < 0 && bones[b] != null && allPhysBones.Contains(bones[b]);
            }

            // 体の表面から、揺れボーンのウェイトを写し取る
            int count;
            int[] map = MeshTools.Weld(snap.world, out count);
            Vector3[] pos = MeshTools.PickUnique(snap.world, map, count);
            int[][] neighbors = MeshTools.BuildNeighbors(count, MeshTools.RemapTriangles(snap.triangles, map));
            // [頂点][列] = 体から写す強さを掛けたウェイト。最後の列は写す強さそのもの
            var field = new float[count][];
            var restBone = new int[count];
            Parallel.For(0, count, i => { field[i] = SampleBody(pos[i], reach, out restBone[i]); });
            for (int pass = 0; pass < 3; pass++) field = Smooth(field, neighbors, cols + 1);
            foreach (int[] part in MeshTools.FindSmallParts(pos, neighbors, rigidSize)) Average(field, part, cols + 1);

            var weightsPerVertex = new Dictionary<int, float>[n];
            var boneIndex = new Dictionary<Transform, int>();
            for (int b = 0; b < oldCount; b++)
                if (bones[b] != null && !boneIndex.ContainsKey(bones[b])) boneIndex.Add(bones[b], b);

            for (int v = 0; v < n; v++)
            {
                BoneWeight w = oldWeights[v];
                float total = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                if (total < 1e-6f) continue;
                float[] f = field[map[v]];
                float own = 0f, normal = 0f;
                bool hasCounterpart = false;
                for (int k = 0; k < 4; k++)
                {
                    float value = WeightAt(w, k) / total;
                    int b = IndexAt(w, k);
                    if (value <= 0f || b >= oldCount) continue;
                    if (ownPhysBone[b]) own += value;
                    if (columnOf[b] < 0) normal += value;
                    else if (bones[b] != columns[columnOf[b]]) hasCounterpart = true;
                }
                // スカートなど、服自身のPhysBoneで揺れる部分はそちらを優先する
                float keep = 1f - own;
                float strength = f[cols] * keep, moved = 0f;
                for (int c = 0; c < cols; c++) moved += f[c] * keep;
                bool wasSynced = normal < 0.999f;
                if (moved < 0.001f && !hasCounterpart && !(wasSynced && strength > 0.001f)) continue;

                var mix = new Dictionary<int, float>();
                float rest = Math.Max(0f, strength - moved);
                bool useBodyRest = normal < 0.05f && restBone[map[v]] >= 0;
                for (int k = 0; k < 4; k++)
                {
                    float value = WeightAt(w, k) / total;
                    int b = IndexAt(w, k);
                    if (value <= 0f || b >= oldCount) continue;
                    if (columnOf[b] >= 0) AddWeight(mix, Index(columns[columnOf[b]], bones, boneIndex), value * (1f - strength));
                    else AddWeight(mix, b, value * (1f - strength) + (useBodyRest ? 0f : rest * value / normal));
                }
                if (useBodyRest) AddWeight(mix, Index(bodyBones[restBone[map[v]]], bones, boneIndex), rest);
                for (int c = 0; c < cols; c++)
                    if (f[c] * keep > 0f) AddWeight(mix, Index(columns[c], bones, boneIndex), f[c] * keep);
                weightsPerVertex[v] = mix;
                result.changedVertices++;
            }
            if (result.changedVertices == 0) return result;

            for (int b = 0; b < oldCount; b++)
                if (columnOf[b] >= 0 && bones[b] != columns[columnOf[b]]) result.replacedBones.Add(bones[b].name);

            var newWeights = (BoneWeight[])oldWeights.Clone();
            for (int v = 0; v < n; v++)
                if (weightsPerVertex[v] != null) newWeights[v] = Pack(weightsPerVertex[v]);

            Matrix4x4[] newBind = MakeBindposes(bones, oldBind, newWeights, snap);
            Mesh mesh = UnityEngine.Object.Instantiate(source);
            mesh.bindposes = newBind;
            mesh.boneWeights = newWeights;

            // ボーンが変わっても今の見た目が変わらないように、基本形状の側を合わせる
            Transform[] boneArray = bones.ToArray();
            Matrix4x4[] toWorld = SkinnedSnapshot.BuildMatrices(boneArray, newBind, newWeights, cloth.transform.localToWorldMatrix, n);
            Vector3[] vertices = source.vertices;
            for (int v = 0; v < n; v++)
            {
                if (weightsPerVertex[v] == null || Mathf.Abs(toWorld[v].determinant) < 1e-20f) continue;
                vertices[v] += toWorld[v].inverse.MultiplyPoint3x4(snap.world[v]) - snap.posed[v];
            }
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            result.mesh = mesh;
            result.bones = boneArray;
            return result;
        }

        float[] SampleBody(Vector3 p, float reach, out int restBone)
        {
            int cols = columns.Count;
            var f = new float[cols + 1];
            restBone = -1;
            SurfaceHit hit = bvh.Closest(p, reach);
            if (hit.triangle < 0) return f;
            float t = Mathf.Clamp((1f - (float)Math.Sqrt(hit.sqrDistance) / reach) * 2f, 0f, 1f);
            float strength = t * t * (3f - 2f * t);
            float strongest = 0f;
            for (int k = 0; k < 3; k++)
                foreach (Influence x in bodyWeights[bodyTris[hit.triangle * 3 + k]])
                {
                    float w = x.weight * hit.bary[k];
                    int c = columnOfBodyBone[x.bone];
                    if (c >= 0) f[c] += w * strength;
                    else if (w > strongest) { strongest = w; restBone = x.bone; }
                }
            f[cols] = strength;
            return f;
        }

        static float[][] Smooth(float[][] field, int[][] neighbors, int width)
        {
            var next = new float[field.Length][];
            Parallel.For(0, field.Length, i =>
            {
                int[] nb = neighbors[i];
                if (nb.Length == 0) { next[i] = field[i]; return; }
                var f = new float[width];
                foreach (int j in nb)
                    for (int c = 0; c < width; c++) f[c] += field[j][c];
                for (int c = 0; c < width; c++) f[c] = (f[c] / nb.Length + field[i][c]) * 0.5f;
                next[i] = f;
            });
            return next;
        }

        /// <summary>ボタンなどが揺れでゆがまないよう、パーツ全体を同じウェイトにそろえる。</summary>
        static void Average(float[][] field, int[] part, int width)
        {
            var f = new float[width];
            foreach (int i in part)
                for (int c = 0; c < width; c++) f[c] += field[i][c] / part.Length;
            foreach (int i in part) field[i] = f;
        }

        int FindColumn(Transform bone)
        {
            if (bone == null) return -1;
            int same = columns.IndexOf(bone);
            if (same >= 0) return same;
            // 体のほかのボーンそのものなら、名前が似ていても置き換えない
            if (bodyBones.Contains(bone)) return -1;
            string name = Simplify(bone.name);
            Vector3 position = bone.localToWorldMatrix.MultiplyPoint3x4(Vector3.zero);
            int best = -1, bestLength = 0;
            for (int c = 0; c < columns.Count; c++)
            {
                string target = Simplify(columns[c].name);
                bool exact = name == target;
                bool similar = target.Length >= 6 && (name.StartsWith(target, StringComparison.Ordinal) || name.EndsWith(target, StringComparison.Ordinal));
                if (!exact && !similar) continue;
                if ((columns[c].localToWorldMatrix.MultiplyPoint3x4(Vector3.zero) - position).magnitude > 0.08f) continue;
                int length = exact ? int.MaxValue : target.Length;
                if (length > bestLength) { best = c; bestLength = length; }
            }
            return best;
        }

        static string Simplify(string name)
        {
            return new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        }

        static int Index(Transform bone, List<Transform> bones, Dictionary<Transform, int> index)
        {
            int i;
            if (index.TryGetValue(bone, out i)) return i;
            i = bones.Count;
            bones.Add(bone);
            index.Add(bone, i);
            return i;
        }

        static void AddWeight(Dictionary<int, float> mix, int bone, float w)
        {
            if (w <= 0f) return;
            float old;
            mix.TryGetValue(bone, out old);
            mix[bone] = old + w;
        }

        static BoneWeight Pack(Dictionary<int, float> mix)
        {
            var top = mix.OrderByDescending(x => x.Value).ThenBy(x => x.Key).Take(4).ToList();
            float total = top.Sum(x => x.Value);
            var w = new BoneWeight();
            if (top.Count > 0) { w.boneIndex0 = top[0].Key; w.weight0 = top[0].Value / total; }
            if (top.Count > 1) { w.boneIndex1 = top[1].Key; w.weight1 = top[1].Value / total; }
            if (top.Count > 2) { w.boneIndex2 = top[2].Key; w.weight2 = top[2].Value / total; }
            if (top.Count > 3) { w.boneIndex3 = top[3].Key; w.weight3 = top[3].Value / total; }
            return w;
        }

        /// <summary>追加したボーンの初期姿勢を、そのボーンが動かす頂点の今の変換の平均から決める。</summary>
        static Matrix4x4[] MakeBindposes(List<Transform> bones, Matrix4x4[] oldBind, BoneWeight[] weights, SkinnedSnapshot snap)
        {
            var bind = new Matrix4x4[bones.Count];
            Array.Copy(oldBind, bind, oldBind.Length);
            var sum = new Matrix4x4[bones.Count];
            var total = new float[bones.Count];
            for (int v = 0; v < weights.Length; v++)
                for (int k = 0; k < 4; k++)
                {
                    int b = IndexAt(weights[v], k);
                    float w = WeightAt(weights[v], k);
                    if (w > 0f && b >= oldBind.Length) total[b] += w;
                }
            for (int v = 0; v < weights.Length; v++)
                for (int k = 0; k < 4; k++)
                {
                    int b = IndexAt(weights[v], k);
                    float w = WeightAt(weights[v], k);
                    if (w > 0f && b >= oldBind.Length) SkinnedSnapshot.Accumulate(ref sum[b], snap.toWorld[v], w / total[b]);
                }
            for (int b = oldBind.Length; b < bind.Length; b++)
            {
                // ウェイト上位4本に残らず、どの頂点にも使われなかったボーン
                if (total[b] <= 0f) sum[b] = snap.toWorld[0];
                sum[b].m33 = 1f;
                bind[b] = bones[b].worldToLocalMatrix * sum[b];
            }
            return bind;
        }

        public static int IndexAt(BoneWeight w, int k)
        {
            return k == 0 ? w.boneIndex0 : k == 1 ? w.boneIndex1 : k == 2 ? w.boneIndex2 : w.boneIndex3;
        }

        public static float WeightAt(BoneWeight w, int k)
        {
            return k == 0 ? w.weight0 : k == 1 ? w.weight1 : k == 2 ? w.weight2 : w.weight3;
        }
    }
}
