using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ClothFit
{
    [Serializable]
    public class MotionSettings
    {
        public float angle = 25f;          // 揺れる角度（度）
        public float squish = 0.35f;       // つぶれ・伸びの割合
        public float maxExpand = 0.015f;   // 動き対策で服を広げる上限（メートル）
    }

    /// <summary>胸などの揺れボーンが動いたときの姿勢。シーンは動かさず、計算の中だけで使う。</summary>
    public class MotionPose
    {
        public string name;
        Dictionary<Transform, Matrix4x4> moves;   // 揺れの根元 → ワールドでの動き

        public Matrix4x4 BoneToWorld(Transform bone)
        {
            for (Transform t = bone; t != null; t = t.parent)
            {
                Matrix4x4 move;
                if (moves.TryGetValue(t, out move)) return move * bone.localToWorldMatrix;
            }
            return bone.localToWorldMatrix;
        }

        /// <summary>揺れの根元ごとの位置と向き。forward は根元から、動く肉の中心への向き。</summary>
        public class Root
        {
            public Transform bone;
            public Vector3 pivot, forward, up, side;
            public float length;
            public float inward;            // 中央へ寄る向き（side に対する符号）。中央にあるものは 0
            public Vector3 min, max;        // 動く頂点の範囲
        }

        public static List<Root> FindRoots(IEnumerable<SkinnedMeshRenderer> bodies, HashSet<Transform> synced)
        {
            var sums = new Dictionary<Transform, Vector4>();
            var roots = new Dictionary<Transform, Root>();
            foreach (SkinnedMeshRenderer body in bodies)
            {
                Transform[] bones = body.bones;
                Transform[] rootOf = bones.Select(b => TopSynced(b, synced)).ToArray();
                Vector3[] world = SkinnedSnapshot.Capture(body).world;
                BoneWeight[] weights = body.sharedMesh.boneWeights;
                if (weights.Length != world.Length) continue;
                for (int v = 0; v < world.Length; v++)
                    for (int k = 0; k < 4; k++)
                    {
                        int b = PhysBoneSync.IndexAt(weights[v], k);
                        float w = PhysBoneSync.WeightAt(weights[v], k);
                        if (w < 0.02f || b < 0 || b >= bones.Length || rootOf[b] == null) continue;
                        Root r;
                        Transform t = rootOf[b];
                        if (!roots.TryGetValue(t, out r))
                        {
                            roots[t] = r = new Root { bone = t, pivot = t.localToWorldMatrix.MultiplyPoint3x4(Vector3.zero), min = world[v], max = world[v] };
                            sums[t] = new Vector4(0, 0, 0, 0);
                        }
                        Vector3 p = world[v] * w;
                        Vector4 s = sums[t];
                        sums[t] = new Vector4(s.x + p.x, s.y + p.y, s.z + p.z, s.w + w);
                        r.min = Vector3.Min(r.min, world[v]);
                        r.max = Vector3.Max(r.max, world[v]);
                    }
            }
            var list = roots.Values.ToList();
            if (list.Count == 0) return list;
            Vector3 middle = Vector3.zero;
            foreach (Root r in list) middle += r.pivot / list.Count;
            foreach (Root r in list)
            {
                Vector4 s = sums[r.bone];
                Vector3 arm = new Vector3(s.x / s.w, s.y / s.w, s.z / s.w) - r.pivot;
                r.length = arm.magnitude;
                Matrix4x4 m = r.bone.localToWorldMatrix;
                r.forward = r.length > 0.005f ? arm / r.length : MeshTools.Normalize(new Vector3(m.m01, m.m11, m.m21));
                Vector3 vertical = Math.Abs(r.forward.y) < 0.9f ? new Vector3(0, 1, 0) : new Vector3(0, 0, 1);
                r.side = MeshTools.Normalize(Vector3.Cross(vertical, r.forward));
                r.up = Vector3.Cross(r.forward, r.side);
                float offset = Vector3.Dot(middle - r.pivot, r.side);
                r.inward = Math.Abs(offset) < 0.01f ? 0f : Math.Sign(offset);
            }
            return list;
        }

        static Transform TopSynced(Transform bone, HashSet<Transform> synced)
        {
            Transform top = null;
            for (Transform t = bone; t != null; t = t.parent)
                if (synced.Contains(t)) top = t;
            return top;
        }

        /// <param name="up">上下の振れ（-1〜1）</param>
        /// <param name="side">左右の振れ。全部が同じ側へ動く</param>
        /// <param name="inward">寄せる(+)・離す(-)</param>
        /// <param name="shift">上下の平行移動</param>
        /// <param name="stretch">伸び(+)・つぶれ(-)</param>
        /// <param name="twist">左右で逆向きの上下動</param>
        public static MotionPose Make(string name, List<Root> roots, MotionSettings s,
            float up = 0f, float side = 0f, float inward = 0f, float shift = 0f, float stretch = 0f, float twist = 0f)
        {
            var pose = new MotionPose { name = name, moves = new Dictionary<Transform, Matrix4x4>() };
            Vector3 sameSide = roots.Count > 0 ? roots[0].side : Vector3.zero;
            float radians = s.angle * (float)Math.PI / 180f;
            foreach (Root r in roots)
            {
                float vertical = up + twist * (r.inward < 0f ? -1f : 1f);
                float horizontal = side * (Vector3.Dot(r.side, sameSide) < 0f ? -1f : 1f) + inward * r.inward;
                // forward を up / side の方へ傾ける回転
                Vector3 axis = Vector3.Cross(r.forward, r.up) * vertical + Vector3.Cross(r.forward, r.side) * horizontal;
                Matrix4x4 rotation = Rotation(MeshTools.Normalize(axis), axis.magnitude * radians);
                float along = 1f + stretch * s.squish;
                float across = 1f - stretch * s.squish * 0.35f;   // つぶれると横に広がる
                Vector3 move = r.up * (shift * r.length * (float)Math.Sin(radians));
                pose.moves[r.bone] = About(r.pivot, rotation * Scale(r.forward, along, across), move);
            }
            return pose;
        }

        /// <summary>検査と補正に使う、揺れの端の姿勢。</summary>
        public static List<MotionPose> Extremes(List<Root> roots, MotionSettings s)
        {
            var poses = new List<MotionPose>
            {
                Make("上", roots, s, up: 1f),
                Make("下", roots, s, up: -1f),
                Make("片側1", roots, s, side: 1f),
                Make("片側2", roots, s, side: -1f),
                Make("離す", roots, s, inward: -1f),
                Make("平行に上", roots, s, shift: 1f),
                Make("平行に下", roots, s, shift: -1f),
                Make("つぶれ", roots, s, stretch: -1f),
                Make("伸び", roots, s, stretch: 1f),
                Make("上でつぶれ", roots, s, up: 1f, stretch: -1f),
                Make("下で伸び", roots, s, up: -1f, stretch: 1f)
            };
            // 斜めの揺れと伸び縮みの組み合わせ
            foreach (float up in new[] { 0.7f, -0.7f })
                foreach (float inward in new[] { 0.7f, -0.7f })
                    foreach (float stretch in new[] { 1f, -1f })
                        poses.Add(Make((up > 0f ? "上" : "下") + (inward > 0f ? "・寄せる" : "・離す") + (stretch > 0f ? "・伸び" : "・つぶれ"),
                            roots, s, up: up, inward: inward, stretch: stretch));
            if (roots.Any(r => r.inward != 0f))
            {
                poses.Add(Make("寄せる", roots, s, inward: 1f));
                poses.Add(Make("左右交互1", roots, s, twist: 1f));
                poses.Add(Make("左右交互2", roots, s, twist: -1f));
            }
            return poses;
        }

        static Matrix4x4 About(Vector3 pivot, Matrix4x4 m, Vector3 move)
        {
            Vector3 t = pivot - m.MultiplyVector(pivot) + move;
            m.m03 = t.x; m.m13 = t.y; m.m23 = t.z; m.m33 = 1f;
            return m;
        }

        static Matrix4x4 Scale(Vector3 d, float along, float across)
        {
            float k = along - across;
            var m = new Matrix4x4();
            m.m00 = across + k * d.x * d.x; m.m01 = k * d.x * d.y; m.m02 = k * d.x * d.z;
            m.m10 = k * d.y * d.x; m.m11 = across + k * d.y * d.y; m.m12 = k * d.y * d.z;
            m.m20 = k * d.z * d.x; m.m21 = k * d.z * d.y; m.m22 = across + k * d.z * d.z;
            m.m33 = 1f;
            return m;
        }

        static Matrix4x4 Rotation(Vector3 a, float radians)
        {
            float c = (float)Math.Cos(radians), s = (float)Math.Sin(radians), t = 1f - c;
            var m = new Matrix4x4();
            m.m00 = c + t * a.x * a.x; m.m01 = t * a.x * a.y - s * a.z; m.m02 = t * a.x * a.z + s * a.y;
            m.m10 = t * a.y * a.x + s * a.z; m.m11 = c + t * a.y * a.y; m.m12 = t * a.y * a.z - s * a.x;
            m.m20 = t * a.z * a.x - s * a.y; m.m21 = t * a.z * a.y + s * a.x; m.m22 = c + t * a.z * a.z;
            m.m33 = 1f;
            return m;
        }
    }
}
