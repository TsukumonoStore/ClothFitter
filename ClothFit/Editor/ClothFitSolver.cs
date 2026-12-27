using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace ClothFit
{
    [Serializable]
    public class FitSettings
    {
        // 長さはすべてメートル
        public float margin = 0.002f;      // 体と服の間に空ける距離
        public float maxDepth = 0.03f;     // これより深い部分は直さない
        public float falloff = 0.03f;      // 押し出しを周囲になじませる範囲
        public int smoothing = 5;          // なじませた後の平滑化回数
        public float rigidSize = 0.03f;    // これより小さい独立パーツは形を保って動かす
        public int iterations = 4;
    }

    public class FitResult
    {
        public Vector3[] displacement;     // 元の頂点ごとのワールド移動量
        public int penetratingBefore, penetratingAfter;
        public List<Vector3> pointsBefore = new List<Vector3>();
        public List<Vector3> pointsAfter = new List<Vector3>();
        public float maxMove;
    }

    /// <summary>体の内側に入った服の表面を外へ押し出し、周囲となじませる。</summary>
    public class ClothFitSolver
    {
        struct Sample
        {
            public int a, b, c;
            public Vector3 bary;
            public Vector3 point;
        }

        const int CleanupPasses = 3;

        readonly BodySurface body;
        readonly FitSettings settings;
        readonly int[] map, tris;
        readonly Vector3[] rest;
        readonly int count;
        readonly int[][] neighbors;
        readonly List<int[]> smallParts;
        readonly TriangleBvh clothBvh;

        public ClothFitSolver(Vector3[] worldVertices, int[] triangles, BodySurface body, FitSettings settings)
        {
            this.body = body;
            this.settings = settings;
            map = MeshTools.Weld(worldVertices, out count);
            rest = MeshTools.PickUnique(worldVertices, map, count);
            tris = MeshTools.RemapTriangles(triangles, map);
            neighbors = MeshTools.BuildNeighbors(count, tris);
            smallParts = MeshTools.FindSmallParts(rest, neighbors, settings.rigidSize);
            clothBvh = new TriangleBvh(rest, tris);
        }

        /// <param name="progress">0〜1の進み具合。true を返すと中断して null を返す。</param>
        public FitResult Solve(bool inspectOnly, Func<float, bool> progress)
        {
            var result = new FitResult();
            var pos = (Vector3[])rest.Clone();
            var moved = new Vector3[count];
            result.penetratingBefore = Inspect(pos, result.pointsBefore);

            if (!inspectOnly && result.penetratingBefore + CountTooClose(pos) > 0)
            {
                int passes = settings.iterations + CleanupPasses;
                float limit = (settings.maxDepth + settings.margin) * 1.5f;
                for (int pass = 0; pass < passes; pass++)
                {
                    if (progress != null && progress((float)pass / passes)) return null;
                    Vector3[] normals;
                    Vector3[] required = RequiredPush(pos, out normals);
                    bool any = false;
                    for (int i = 0; i < count && !any; i++) any = required[i].sqrMagnitude > 1e-12f;
                    if (!any) break;

                    // 最後の数回は、なじませで残ったわずかな貫通だけを直接直す
                    Vector3[] push = pass < settings.iterations ? Spread(pos, required, normals) : required;
                    MoveSmallPartsTogether(push);
                    for (int i = 0; i < count; i++)
                    {
                        moved[i] = Vector3.ClampMagnitude(moved[i] + push[i], limit);
                        pos[i] = rest[i] + moved[i];
                    }
                    clothBvh.Refit(pos);
                }
            }

            result.penetratingAfter = Inspect(pos, result.pointsAfter);
            result.displacement = new Vector3[map.Length];
            for (int i = 0; i < map.Length; i++) result.displacement[i] = moved[map[i]];
            for (int i = 0; i < count; i++) result.maxMove = Math.Max(result.maxMove, moved[i].magnitude);
            return result;
        }

        // ---- 判定 ----

        float Range { get { return settings.maxDepth + settings.margin + settings.falloff; } }

        /// <summary>
        /// 頂点以外の検査点。面の中央と、体の頂点に最も近い服の表面を使う。
        /// 粗い服の面から体だけが突き出る貫通は、服の頂点だけ見ても見つからない。
        /// </summary>
        Sample[] BuildSamples(Vector3[] pos)
        {
            int triCount = tris.Length / 3;
            var samples = new Sample[triCount + body.vertices.Length];
            Parallel.For(0, triCount, t =>
            {
                samples[t] = MakeSample(pos, t, new Vector3(1f / 3f, 1f / 3f, 1f / 3f));
            });
            Parallel.For(0, body.vertices.Length, i =>
            {
                SurfaceHit hit = clothBvh.Closest(body.vertices[i], settings.maxDepth);
                samples[triCount + i] = hit.triangle < 0 ? new Sample { a = -1 } : MakeSample(pos, hit.triangle, hit.bary);
            });
            return samples;
        }

        Sample MakeSample(Vector3[] pos, int t, Vector3 bary)
        {
            int a = tris[t * 3], b = tris[t * 3 + 1], c = tris[t * 3 + 2];
            return new Sample { a = a, b = b, c = c, bary = bary, point = pos[a] * bary.x + pos[b] * bary.y + pos[c] * bary.z };
        }

        bool IsPenetrating(Vector3 p)
        {
            float h;
            Vector3 n;
            return body.Evaluate(p, settings.maxDepth, out h, out n) && h < -2e-5f;
        }

        int Inspect(Vector3[] pos, List<Vector3> points)
        {
            var bad = new bool[count];
            Parallel.For(0, count, i => { bad[i] = neighbors[i].Length > 0 && IsPenetrating(pos[i]); });
            Sample[] samples = BuildSamples(pos);
            var badSample = new bool[samples.Length];
            Parallel.For(0, samples.Length, i => { badSample[i] = samples[i].a >= 0 && IsPenetrating(samples[i].point); });
            for (int i = 0; i < count; i++) if (bad[i]) points.Add(pos[i]);
            for (int i = 0; i < samples.Length; i++) if (badSample[i]) points.Add(samples[i].point);
            return points.Count;
        }

        int CountTooClose(Vector3[] pos)
        {
            Vector3[] normals;
            Vector3[] push = RequiredPush(pos, out normals);
            int n = 0;
            for (int i = 0; i < count; i++) if (push[i].sqrMagnitude > 1e-12f) n++;
            return n;
        }

        // ---- 押し出し ----

        bool PushFor(Vector3 p, out Vector3 push, out Vector3 normal)
        {
            float h;
            push = Vector3.zero;
            bool reliable = body.Evaluate(p, Range, out h, out normal);
            if (!reliable || h >= settings.margin - 1e-5f || h < -settings.maxDepth) return false;
            push = normal * (settings.margin - h);
            return true;
        }

        Vector3[] RequiredPush(Vector3[] pos, out Vector3[] normals)
        {
            var push = new Vector3[count];
            var nrm = new Vector3[count];
            Parallel.For(0, count, i => { PushFor(pos[i], out push[i], out nrm[i]); });

            Sample[] samples = BuildSamples(pos);
            var samplePush = new Vector3[samples.Length];
            Parallel.For(0, samples.Length, i =>
            {
                Vector3 n;
                if (samples[i].a >= 0) PushFor(samples[i].point, out samplePush[i], out n);
            });
            // 検査点がちょうど必要量だけ動くように、面の3頂点へ配分する
            var extra = new Vector3[count];
            for (int i = 0; i < samples.Length; i++)
            {
                if (samplePush[i].sqrMagnitude < 1e-12f) continue;
                Sample s = samples[i];
                Vector3 p = samplePush[i] / s.bary.sqrMagnitude;
                KeepLarger(extra, s.a, p * s.bary.x);
                KeepLarger(extra, s.b, p * s.bary.y);
                KeepLarger(extra, s.c, p * s.bary.z);
            }
            for (int i = 0; i < count; i++) KeepLarger(push, i, extra[i]);
            normals = nrm;
            return push;
        }

        static void KeepLarger(Vector3[] array, int i, Vector3 v)
        {
            if (v.sqrMagnitude > array[i].sqrMagnitude) array[i] = v;
        }

        static long CellKey(int x, int y, int z)
        {
            return (x & 0x1FFFFFL) | ((y & 0x1FFFFFL) << 21) | ((z & 0x1FFFFFL) << 42);
        }

        Vector3[] Spread(Vector3[] pos, Vector3[] required, Vector3[] normals)
        {
            float r = settings.falloff;
            var field = (Vector3[])required.Clone();
            if (r > 1e-5f)
            {
                var grid = new Dictionary<long, List<int>>();
                for (int i = 0; i < count; i++)
                {
                    if (required[i].sqrMagnitude < 1e-12f) continue;
                    long key = CellKey(Cell(pos[i].x, r), Cell(pos[i].y, r), Cell(pos[i].z, r));
                    List<int> list;
                    if (!grid.TryGetValue(key, out list)) grid[key] = list = new List<int>();
                    list.Add(i);
                }
                Parallel.For(0, count, i =>
                {
                    int cx = Cell(pos[i].x, r), cy = Cell(pos[i].y, r), cz = Cell(pos[i].z, r);
                    Vector3 sum = Vector3.zero;
                    float strongest = 0f;
                    for (int x = cx - 1; x <= cx + 1; x++)
                        for (int y = cy - 1; y <= cy + 1; y++)
                            for (int z = cz - 1; z <= cz + 1; z++)
                            {
                                List<int> list;
                                if (!grid.TryGetValue(CellKey(x, y, z), out list)) continue;
                                for (int k = 0; k < list.Count; k++)
                                {
                                    int j = list[k];
                                    float q = (pos[i] - pos[j]).sqrMagnitude / (r * r);
                                    // 向かい側の面（反対の脚など）には影響させない
                                    if (q >= 1f || Vector3.Dot(normals[i], normals[j]) < 0f) continue;
                                    float w = (1f - q) * (1f - q);
                                    sum += required[j] * w;
                                    strongest = Math.Max(strongest, required[j].magnitude * w);
                                }
                            }
                    field[i] = MeshTools.Normalize(sum) * strongest;
                });
            }
            EnsureRequired(field, required);
            for (int s = 0; s < settings.smoothing; s++)
            {
                Vector3[] source = field;
                var next = new Vector3[count];
                Parallel.For(0, count, i =>
                {
                    int[] nb = neighbors[i];
                    if (nb.Length == 0) { next[i] = source[i]; return; }
                    Vector3 avg = Vector3.zero;
                    for (int k = 0; k < nb.Length; k++) avg += source[nb[k]];
                    next[i] = (source[i] + avg / nb.Length) * 0.5f;
                });
                field = next;
                EnsureRequired(field, required);
            }
            return field;
        }

        static int Cell(float v, float size) { return (int)Math.Floor(v / size); }

        static void EnsureRequired(Vector3[] field, Vector3[] required)
        {
            for (int i = 0; i < field.Length; i++)
            {
                float need = required[i].magnitude;
                if (need < 1e-6f) continue;
                Vector3 dir = required[i] / need;
                float has = Vector3.Dot(field[i], dir);
                if (has < need) field[i] += dir * (need - has);
            }
        }

        void MoveSmallPartsTogether(Vector3[] push)
        {
            foreach (int[] part in smallParts)
            {
                Vector3 sum = Vector3.zero;
                float total = 0f, strongest = 0f;
                foreach (int i in part)
                {
                    float m = push[i].magnitude;
                    sum += push[i];
                    total += m;
                    strongest = Math.Max(strongest, m);
                }
                // 指輪のように押す向きがばらばらなパーツは、平行移動では直せないので変形に任せる
                if (total < 1e-7f || sum.magnitude < total * 0.7f) continue;
                Vector3 move = MeshTools.Normalize(sum) * strongest;
                foreach (int i in part) push[i] = move;
            }
        }
    }
}
