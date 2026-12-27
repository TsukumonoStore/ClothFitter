using System;
using System.Collections.Generic;
using UnityEngine;

namespace ClothFit
{
    /// <summary>服が入り込んではいけない面（体、および先に処理した内側の服）。座標はすべてワールド。</summary>
    public class BodySurface
    {
        public readonly Vector3[] vertices;
        public readonly int[] triangles;
        readonly Vector3[] normals;
        readonly TriangleBvh bvh;

        public BodySurface(Vector3[] worldVertices, int[] tris)
        {
            int n;
            int[] map = MeshTools.Weld(worldVertices, out n);
            vertices = MeshTools.PickUnique(worldVertices, map, n);
            triangles = MeshTools.RemapTriangles(tris, map);
            normals = MeshTools.SmoothNormals(vertices, triangles);
            bvh = new TriangleBvh(vertices, triangles);
        }

        /// <summary>
        /// 最寄りの体表面から見た高さ（外側が正、内側が負）と外向き法線。
        /// 近くに面がない、または体の切れ目の横にいて内外を決められないときは false。
        /// </summary>
        public bool Evaluate(Vector3 p, float range, out float height, out Vector3 normal)
        {
            height = 0f;
            normal = Vector3.zero;
            SurfaceHit hit = bvh.Closest(p, range);
            if (hit.triangle < 0) return false;
            int t = hit.triangle * 3;
            normal = MeshTools.Normalize(normals[triangles[t]] * hit.bary.x
                                       + normals[triangles[t + 1]] * hit.bary.y
                                       + normals[triangles[t + 2]] * hit.bary.z);
            height = Vector3.Dot(p - hit.point, normal);
            float distance = (float)Math.Sqrt(hit.sqrDistance);
            return distance < 1e-5f || Math.Abs(height) >= distance * 0.3f;
        }

        /// <summary>
        /// 服を重ね着の下地として加えた新しい面を返す。
        /// 裏地のように体側を向いた面は、内外判定を狂わせるので除く。
        /// </summary>
        public BodySurface WithClothing(Vector3[] worldVertices, int[] tris)
        {
            var v = new List<Vector3>(vertices);
            var t = new List<int>(triangles);
            int offset = v.Count;
            v.AddRange(worldVertices);
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                Vector3 a = worldVertices[tris[i]], b = worldVertices[tris[i + 1]], c = worldVertices[tris[i + 2]];
                float h;
                Vector3 n;
                Evaluate((a + b + c) / 3f, 0.5f, out h, out n);
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) < 0f) continue;
                t.Add(offset + tris[i]); t.Add(offset + tris[i + 1]); t.Add(offset + tris[i + 2]);
            }
            return new BodySurface(v.ToArray(), t.ToArray());
        }
    }
}
