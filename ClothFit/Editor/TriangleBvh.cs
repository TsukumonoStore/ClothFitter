using System;
using UnityEngine;

namespace ClothFit
{
    public struct SurfaceHit
    {
        public int triangle;      // -1 = 範囲内に面がない
        public Vector3 point;
        public Vector3 bary;
        public float sqrDistance;
    }

    /// <summary>三角形群への最近接点検索。構築後の検索は複数スレッドから呼んでよい。</summary>
    public class TriangleBvh
    {
        const int LeafSize = 4;

        readonly int[] tris;
        readonly int[] order;
        Vector3[] verts;
        Vector3[] boundsMin, boundsMax;
        int[] start, count, right;   // count > 0 なら葉。左の子は常に node + 1
        int nodeCount;

        public TriangleBvh(Vector3[] vertices, int[] triangles)
        {
            verts = vertices;
            tris = triangles;
            int n = triangles.Length / 3;
            order = new int[n];
            var centroids = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
                centroids[i] = (verts[tris[i * 3]] + verts[tris[i * 3 + 1]] + verts[tris[i * 3 + 2]]) / 3f;
            }
            int capacity = Math.Max(1, n * 2);
            boundsMin = new Vector3[capacity];
            boundsMax = new Vector3[capacity];
            start = new int[capacity];
            count = new int[capacity];
            right = new int[capacity];
            if (n > 0)
            {
                Build(0, n, centroids, new float[n]);
                Refit(vertices);
            }
        }

        int Build(int first, int length, Vector3[] centroids, float[] keys)
        {
            int node = nodeCount++;
            start[node] = first;
            if (length <= LeafSize)
            {
                count[node] = length;
                return node;
            }
            Vector3 lo = centroids[order[first]], hi = lo;
            for (int i = first + 1; i < first + length; i++)
            {
                lo = Vector3.Min(lo, centroids[order[i]]);
                hi = Vector3.Max(hi, centroids[order[i]]);
            }
            Vector3 size = hi - lo;
            int axis = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);
            for (int i = first; i < first + length; i++) keys[i] = centroids[order[i]][axis];
            Array.Sort(keys, order, first, length);
            int half = length / 2;
            Build(first, half, centroids, keys);
            right[node] = Build(first + half, length - half, centroids, keys);
            return node;
        }

        /// <summary>面のつながりはそのままで、頂点位置だけ更新する。</summary>
        public void Refit(Vector3[] vertices)
        {
            verts = vertices;
            for (int node = nodeCount - 1; node >= 0; node--)
            {
                Vector3 lo, hi;
                if (count[node] > 0)
                {
                    lo = hi = verts[tris[order[start[node]] * 3]];
                    for (int i = start[node]; i < start[node] + count[node]; i++)
                        for (int k = 0; k < 3; k++)
                        {
                            Vector3 p = verts[tris[order[i] * 3 + k]];
                            lo = Vector3.Min(lo, p);
                            hi = Vector3.Max(hi, p);
                        }
                }
                else
                {
                    lo = Vector3.Min(boundsMin[node + 1], boundsMin[right[node]]);
                    hi = Vector3.Max(boundsMax[node + 1], boundsMax[right[node]]);
                }
                boundsMin[node] = lo;
                boundsMax[node] = hi;
            }
        }

        public SurfaceHit Closest(Vector3 p, float maxDistance)
        {
            var hit = new SurfaceHit { triangle = -1, sqrDistance = maxDistance * maxDistance };
            if (nodeCount > 0 && SqrDistanceToBox(p, 0) < hit.sqrDistance) Search(0, p, ref hit);
            return hit;
        }

        void Search(int node, Vector3 p, ref SurfaceHit hit)
        {
            if (count[node] > 0)
            {
                for (int i = start[node]; i < start[node] + count[node]; i++)
                {
                    int t = order[i];
                    Vector3 bary;
                    Vector3 c = ClosestOnTriangle(p, verts[tris[t * 3]], verts[tris[t * 3 + 1]], verts[tris[t * 3 + 2]], out bary);
                    float d = (p - c).sqrMagnitude;
                    if (d < hit.sqrDistance)
                    {
                        hit.sqrDistance = d;
                        hit.triangle = t;
                        hit.point = c;
                        hit.bary = bary;
                    }
                }
                return;
            }
            int near = node + 1, far = right[node];
            float dn = SqrDistanceToBox(p, near), df = SqrDistanceToBox(p, far);
            if (df < dn)
            {
                int n = near; near = far; far = n;
                float d = dn; dn = df; df = d;
            }
            if (dn < hit.sqrDistance) Search(near, p, ref hit);
            if (df < hit.sqrDistance) Search(far, p, ref hit);
        }

        float SqrDistanceToBox(Vector3 p, int node)
        {
            Vector3 lo = boundsMin[node], hi = boundsMax[node];
            float x = Math.Max(0f, Math.Max(lo.x - p.x, p.x - hi.x));
            float y = Math.Max(0f, Math.Max(lo.y - p.y, p.y - hi.y));
            float z = Math.Max(0f, Math.Max(lo.z - p.z, p.z - hi.z));
            return x * x + y * y + z * z;
        }

        static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 bary)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) { bary = new Vector3(1, 0, 0); return a; }

            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) { bary = new Vector3(0, 1, 0); return b; }

            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f && d1 - d3 > 0f)
            {
                float t = d1 / (d1 - d3);
                bary = new Vector3(1 - t, t, 0);
                return a + ab * t;
            }

            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) { bary = new Vector3(0, 0, 1); return c; }

            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f && d2 - d6 > 0f)
            {
                float t = d2 / (d2 - d6);
                bary = new Vector3(1 - t, 0, t);
                return a + ac * t;
            }

            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f && (d4 - d3) + (d5 - d6) > 0f)
            {
                float t = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                bary = new Vector3(0, 1 - t, t);
                return b + (c - b) * t;
            }

            float sum = va + vb + vc;
            if (!(Math.Abs(sum) > 0f)) { bary = new Vector3(1, 0, 0); return a; }
            float v = vb / sum, w = vc / sum;
            bary = new Vector3(1 - v - w, v, w);
            return a + ab * v + ac * w;
        }
    }
}
