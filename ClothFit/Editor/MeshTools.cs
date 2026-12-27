using System;
using System.Collections.Generic;
using UnityEngine;

namespace ClothFit
{
    public static class MeshTools
    {
        /// <summary>同じ位置の頂点（UVの切れ目など）をまとめ、頂点→まとめ番号の表を返す。</summary>
        public static int[] Weld(Vector3[] verts, out int uniqueCount)
        {
            const double cell = 1e-5;
            var map = new int[verts.Length];
            uniqueCount = 0;
            if (verts.Length == 0) return map;
            Vector3 lo = verts[0];
            for (int i = 1; i < verts.Length; i++) lo = Vector3.Min(lo, verts[i]);
            var seen = new Dictionary<long, int>(verts.Length);
            for (int i = 0; i < verts.Length; i++)
            {
                long x = (long)Math.Round((verts[i].x - lo.x) / cell) & 0x1FFFFF;
                long y = (long)Math.Round((verts[i].y - lo.y) / cell) & 0x1FFFFF;
                long z = (long)Math.Round((verts[i].z - lo.z) / cell) & 0x1FFFFF;
                long key = x | (y << 21) | (z << 42);
                int id;
                if (!seen.TryGetValue(key, out id))
                {
                    id = uniqueCount++;
                    seen.Add(key, id);
                }
                map[i] = id;
            }
            return map;
        }

        public static Vector3[] PickUnique(Vector3[] verts, int[] map, int uniqueCount)
        {
            var result = new Vector3[uniqueCount];
            for (int i = verts.Length - 1; i >= 0; i--) result[map[i]] = verts[i];
            return result;
        }

        /// <summary>頂点番号をまとめ番号に置き換え、つぶれた面を捨てる。</summary>
        public static int[] RemapTriangles(int[] tris, int[] map)
        {
            var result = new List<int>(tris.Length);
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                int a = map[tris[i]], b = map[tris[i + 1]], c = map[tris[i + 2]];
                if (a == b || b == c || c == a) continue;
                result.Add(a); result.Add(b); result.Add(c);
            }
            return result.ToArray();
        }

        /// <summary>角度で重み付けしたなめらかな法線。</summary>
        public static Vector3[] SmoothNormals(Vector3[] verts, int[] tris)
        {
            var normals = new Vector3[verts.Length];
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                Vector3 a = verts[tris[i]], b = verts[tris[i + 1]], c = verts[tris[i + 2]];
                Vector3 n = Normalize(Vector3.Cross(b - a, c - a));
                normals[tris[i]] += n * Angle(b - a, c - a);
                normals[tris[i + 1]] += n * Angle(c - b, a - b);
                normals[tris[i + 2]] += n * Angle(a - c, b - c);
            }
            for (int i = 0; i < normals.Length; i++) normals[i] = Normalize(normals[i]);
            return normals;
        }

        /// <summary>Vector3.normalized は極小ベクトルを0にするため、小さな面でも使える版。</summary>
        public static Vector3 Normalize(Vector3 v)
        {
            double len = Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);
            if (len < 1e-18) return Vector3.zero;
            return new Vector3((float)(v.x / len), (float)(v.y / len), (float)(v.z / len));
        }

        static float Angle(Vector3 u, Vector3 v)
        {
            double cos = Vector3.Dot(Normalize(u), Normalize(v));
            return (float)Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos)));
        }

        public static int[][] BuildNeighbors(int count, int[] tris)
        {
            var sets = new HashSet<int>[count];
            for (int i = 0; i < tris.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = tris[i + k], b = tris[i + (k + 1) % 3];
                    (sets[a] ?? (sets[a] = new HashSet<int>())).Add(b);
                    (sets[b] ?? (sets[b] = new HashSet<int>())).Add(a);
                }
            var result = new int[count][];
            for (int i = 0; i < count; i++)
            {
                result[i] = new int[sets[i] == null ? 0 : sets[i].Count];
                if (sets[i] != null) sets[i].CopyTo(result[i]);
            }
            return result;
        }

        /// <summary>つながった面のまとまりのうち、対角線の長さが maxSize 以下のもの。</summary>
        public static List<int[]> FindSmallParts(Vector3[] rest, int[][] neighbors, float maxSize)
        {
            var parts = new List<int[]>();
            int count = rest.Length;
            var visited = new bool[count];
            var stack = new Stack<int>();
            for (int i = 0; i < count; i++)
            {
                if (visited[i] || neighbors[i].Length == 0) continue;
                var part = new List<int>();
                Vector3 lo = rest[i], hi = rest[i];
                visited[i] = true;
                stack.Push(i);
                while (stack.Count > 0)
                {
                    int v = stack.Pop();
                    part.Add(v);
                    lo = Vector3.Min(lo, rest[v]);
                    hi = Vector3.Max(hi, rest[v]);
                    foreach (int n in neighbors[v])
                        if (!visited[n]) { visited[n] = true; stack.Push(n); }
                }
                if ((hi - lo).magnitude <= maxSize) parts.Add(part.ToArray());
            }
            return parts;
        }
    }
}
