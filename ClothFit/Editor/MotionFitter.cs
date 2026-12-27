using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ClothFit
{
    /// <summary>静止時と、揺れの端の各姿勢のどれでも体が出ないように、服の基本形状を少しずつ広げる。</summary>
    public class MotionFitter
    {
        public class Result
        {
            public Vector3[] delta;               // メッシュ座標での移動量
            public int restBefore, restAfter;
            public int motionBefore, motionAfter; // 全姿勢の貫通箇所の合計
            public string worstPose;
            public float maxMove;
            public List<Vector3> restPoints;
        }

        const int Rounds = 3;
        const float RegionPadding = 0.12f;

        readonly List<SkinnedMeshRenderer> bodies;
        readonly FitSettings settings, motionFit;
        readonly MotionSettings motion;
        readonly List<MotionPose.Root> roots;
        readonly List<MotionPose> poses;
        BodySurface restBody;
        readonly BodySurface[] poseBodies;

        public int PoseCount { get { return poses.Count; } }

        public MotionFitter(List<SkinnedMeshRenderer> bodies, HashSet<Transform> synced, FitSettings settings, MotionSettings motion)
        {
            this.bodies = bodies;
            this.settings = settings;
            this.motion = motion;
            // 動いている間は、体が出なければ十分なので隙間は半分でよい
            motionFit = new FitSettings
            {
                margin = settings.margin * 0.5f, maxDepth = settings.maxDepth, falloff = settings.falloff,
                smoothing = settings.smoothing, rigidSize = settings.rigidSize, iterations = 2
            };
            roots = MotionPose.FindRoots(bodies, synced);
            poses = MotionPose.Extremes(roots, motion);
            restBody = BuildBody(null);
            poseBodies = poses.Select(BuildBody).ToArray();
        }

        BodySurface BuildBody(MotionPose pose)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            foreach (SkinnedMeshRenderer b in bodies)
            {
                SkinnedSnapshot rest = SkinnedSnapshot.Capture(b);
                SkinnedSnapshot snap = pose == null ? rest : SkinnedSnapshot.Capture(b, b.sharedMesh, b.bones, pose);
                Region region = pose == null ? Region.All(snap.triangles, snap.world.Length) : Crop(rest.world, snap.triangles);
                int offset = verts.Count;
                verts.AddRange(region.Pick(snap.world));
                tris.AddRange(region.triangles.Select(t => t + offset));
            }
            return new BodySurface(verts.ToArray(), tris.ToArray());
        }

        /// <param name="original">同期前の服。動きの貫通が何か所減ったかの比較に使う。</param>
        /// <param name="mesh">同期後のメッシュ</param>
        /// <param name="progress">true を返すと中断して null を返す。</param>
        public Result Fit(SkinnedMeshRenderer original, Mesh mesh, Transform[] bones, Func<float, bool> progress)
        {
            SkinnedSnapshot rest = SkinnedSnapshot.Capture(original, mesh, bones, null);
            Region region = Crop(rest.world, rest.triangles);
            int n = rest.world.Length;
            var result = new Result { delta = new Vector3[n], restPoints = new List<Vector3>() };
            bool moving = region.triangles.Length > 0;
            float steps = 2f + (moving ? poses.Count * (Rounds + 2f) : 0f), step = 0f;
            Func<bool> cancelled = () => progress != null && progress(Math.Min(1f, step++ / steps));

            if (moving)
                for (int p = 0; p < poses.Count; p++)
                {
                    if (cancelled()) return null;
                    result.motionBefore += Count(SkinnedSnapshot.Capture(original, original.sharedMesh, original.bones, poses[p]).world, region, poseBodies[p]);
                }

            if (cancelled()) return null;
            FitResult first = new ClothFitSolver(rest.world, rest.triangles, restBody, settings).Solve(false, null);
            result.restBefore = first.penetratingBefore;
            Vector3[] delta = rest.ToMeshSpace(first.displacement);
            var baseline = (Vector3[])delta.Clone();

            if (moving)
            {
                SkinnedSnapshot[] posed = poses.Select(p => SkinnedSnapshot.Capture(original, mesh, bones, p)).ToArray();
                for (int round = 0; round < Rounds; round++)
                {
                    bool changed = false;
                    for (int p = 0; p < poses.Count; p++)
                    {
                        if (cancelled()) return null;
                        FitResult fit = new ClothFitSolver(region.Pick(posed[p].WorldWith(delta)), region.triangles, poseBodies[p], motionFit).Solve(false, null);
                        if (fit.maxMove < 1e-5f) continue;
                        changed = true;
                        var world = new Vector3[n];
                        for (int i = 0; i < region.vertices.Length; i++) world[region.vertices[i]] = fit.displacement[i];
                        Vector3[] add = posed[p].ToMeshSpace(world);
                        for (int v = 0; v < n; v++) delta[v] += add[v];
                        LimitExpansion(rest, baseline, delta);
                    }
                    if (!changed) break;
                }
            }

            // 動きへの補正で静止時の形が崩れていないか、最後にもう一度直す
            if (cancelled()) return null;
            FitResult last = new ClothFitSolver(rest.WorldWith(delta), rest.triangles, restBody, settings).Solve(false, null);
            Vector3[] fix = rest.ToMeshSpace(last.displacement);
            for (int v = 0; v < n; v++) delta[v] += fix[v];
            result.restAfter = last.penetratingAfter;
            result.restPoints = last.pointsAfter;

            if (moving)
            {
                int worst = 0;
                for (int p = 0; p < poses.Count; p++)
                {
                    if (cancelled()) return null;
                    int left = Count(SkinnedSnapshot.Capture(original, mesh, bones, poses[p]).WorldWith(delta), region, poseBodies[p]);
                    result.motionAfter += left;
                    if (left > worst) { worst = left; result.worstPose = poses[p].name; }
                }
            }
            for (int v = 0; v < n; v++) result.maxMove = Math.Max(result.maxMove, rest.toWorld[v].MultiplyVector(delta[v]).magnitude);
            result.delta = delta;
            return result;
        }

        /// <summary>直し終えた服を、次に処理する外側の服の下地に加える。</summary>
        public void AddLayer(SkinnedMeshRenderer original, Mesh mesh, Transform[] bones, Vector3[] delta)
        {
            SkinnedSnapshot rest = SkinnedSnapshot.Capture(original, mesh, bones, null);
            Region region = Crop(rest.world, rest.triangles);
            restBody = restBody.WithClothing(rest.WorldWith(delta), rest.triangles);
            for (int p = 0; p < poses.Count; p++)
                poseBodies[p] = poseBodies[p].WithClothing(
                    region.Pick(SkinnedSnapshot.Capture(original, mesh, bones, poses[p]).WorldWith(delta)), region.triangles);
        }

        int Count(Vector3[] world, Region region, BodySurface body)
        {
            return new ClothFitSolver(region.Pick(world), region.triangles, body, motionFit).Solve(true, null).penetratingBefore;
        }

        void LimitExpansion(SkinnedSnapshot rest, Vector3[] baseline, Vector3[] delta)
        {
            for (int v = 0; v < delta.Length; v++)
            {
                Vector3 extra = delta[v] - baseline[v];
                float length = rest.toWorld[v].MultiplyVector(extra).magnitude;
                if (length > motion.maxExpand) delta[v] = baseline[v] + extra * (motion.maxExpand / length);
            }
        }

        // ---- 揺れる場所の周辺だけを切り出す ----

        class Region
        {
            public int[] vertices;    // 切り出し後の番号 → 元の番号
            public int[] triangles;   // 切り出し後の番号

            public Vector3[] Pick(Vector3[] all)
            {
                var result = new Vector3[vertices.Length];
                for (int i = 0; i < result.Length; i++) result[i] = all[vertices[i]];
                return result;
            }

            public static Region All(int[] tris, int count)
            {
                return new Region { vertices = Enumerable.Range(0, count).ToArray(), triangles = tris };
            }
        }

        Region Crop(Vector3[] restWorld, int[] tris)
        {
            var inside = new bool[restWorld.Length];
            var pad = new Vector3(RegionPadding, RegionPadding, RegionPadding);
            for (int v = 0; v < restWorld.Length; v++)
                foreach (MotionPose.Root r in roots)
                {
                    Vector3 p = restWorld[v], lo = r.min - pad, hi = r.max + pad;
                    if (p.x >= lo.x && p.y >= lo.y && p.z >= lo.z && p.x <= hi.x && p.y <= hi.y && p.z <= hi.z) { inside[v] = true; break; }
                }
            var index = new Dictionary<int, int>();
            var vertices = new List<int>();
            var triangles = new List<int>();
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                if (!inside[tris[i]] && !inside[tris[i + 1]] && !inside[tris[i + 2]]) continue;
                for (int k = 0; k < 3; k++)
                {
                    int id;
                    if (!index.TryGetValue(tris[i + k], out id))
                    {
                        id = vertices.Count;
                        index.Add(tris[i + k], id);
                        vertices.Add(tris[i + k]);
                    }
                    triangles.Add(id);
                }
            }
            return new Region { vertices = vertices.ToArray(), triangles = triangles.ToArray() };
        }
    }
}
