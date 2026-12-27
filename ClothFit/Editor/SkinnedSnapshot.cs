using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ClothFit
{
    /// <summary>今のポーズ・シェイプキーでのワールド頂点と、ワールドの移動量をメッシュ座標へ戻す行列。</summary>
    public class SkinnedSnapshot
    {
        public Vector3[] world;
        public int[] triangles;
        public Vector3[] posed;        // シェイプキー適用後のメッシュ座標
        public Matrix4x4[] toWorld;

        public static SkinnedSnapshot Capture(SkinnedMeshRenderer renderer)
        {
            return Capture(renderer, renderer.sharedMesh, renderer.bones, null);
        }

        /// <summary>シェイプキーの値と位置は renderer のまま、メッシュ・ボーン・姿勢を差し替えて計算する。</summary>
        public static SkinnedSnapshot Capture(SkinnedMeshRenderer renderer, Mesh mesh, Transform[] bones, MotionPose pose)
        {
            Vector3[] local = mesh.vertices;
            if (local.Length == 0)
                throw new InvalidOperationException("「" + mesh.name + "」の頂点を読めません。FBXのインポート設定で Read/Write を有効にしてください。");
            ApplyBlendShapes(renderer, mesh, local);

            var snap = new SkinnedSnapshot
            {
                posed = local,
                toWorld = BuildMatrices(bones, mesh.bindposes, mesh.boneWeights, renderer.transform.localToWorldMatrix, local.Length, pose)
            };
            snap.world = new Vector3[local.Length];
            for (int i = 0; i < local.Length; i++) snap.world[i] = snap.toWorld[i].MultiplyPoint3x4(local[i]);
            snap.triangles = ReadTriangles(mesh);
            // 反転スケールでは面が裏返るので、巻き順を直して外向きをそろえる
            if (snap.toWorld[0].determinant < 0f)
                for (int i = 0; i + 2 < snap.triangles.Length; i += 3)
                {
                    int t = snap.triangles[i + 1];
                    snap.triangles[i + 1] = snap.triangles[i + 2];
                    snap.triangles[i + 2] = t;
                }
            return snap;
        }

        /// <summary>メッシュ座標で delta だけ動かしたときのワールド頂点。</summary>
        public Vector3[] WorldWith(Vector3[] delta)
        {
            var result = new Vector3[posed.Length];
            for (int i = 0; i < result.Length; i++) result[i] = toWorld[i].MultiplyPoint3x4(posed[i] + delta[i]);
            return result;
        }

        public Vector3[] ToMeshSpace(Vector3[] worldDelta)
        {
            var result = new Vector3[worldDelta.Length];
            for (int i = 0; i < result.Length; i++)
            {
                if (worldDelta[i] == Vector3.zero || Mathf.Abs(toWorld[i].determinant) < 1e-20f) continue;
                result[i] = toWorld[i].inverse.MultiplyVector(worldDelta[i]);
            }
            return result;
        }

        public static int[] ReadTriangles(Mesh mesh)
        {
            var list = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
                if (mesh.GetTopology(s) == MeshTopology.Triangles) list.AddRange(mesh.GetTriangles(s));
            return list.ToArray();
        }

        public static Matrix4x4[] BuildMatrices(Transform[] bones, Matrix4x4[] bind, BoneWeight[] weights, Matrix4x4 own, int vertexCount,
                                                 MotionPose pose = null)
        {
            var result = new Matrix4x4[vertexCount];
            if (weights.Length != vertexCount || bind.Length == 0 || bones.Length == 0)
            {
                for (int i = 0; i < vertexCount; i++) result[i] = own;
                return result;
            }
            var skin = new Matrix4x4[bind.Length];
            for (int b = 0; b < skin.Length; b++)
                {
                if (b >= bones.Length || bones[b] == null) skin[b] = own;
                else skin[b] = (pose == null ? bones[b].localToWorldMatrix : pose.BoneToWorld(bones[b])) * bind[b];
            }

            for (int i = 0; i < vertexCount; i++)
            {
                BoneWeight w = weights[i];
                float total = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                if (total < 1e-6f) { result[i] = own; continue; }
                var m = new Matrix4x4();
                Add(ref m, skin, w.boneIndex0, w.weight0 / total);
                Add(ref m, skin, w.boneIndex1, w.weight1 / total);
                Add(ref m, skin, w.boneIndex2, w.weight2 / total);
                Add(ref m, skin, w.boneIndex3, w.weight3 / total);
                m.m33 = 1f;
                result[i] = m;
            }
            return result;
        }

        static void Add(ref Matrix4x4 m, Matrix4x4[] skin, int bone, float w)
        {
            if (w <= 0f || bone < 0 || bone >= skin.Length) return;
            Accumulate(ref m, skin[bone], w);
        }

        public static void Accumulate(ref Matrix4x4 m, Matrix4x4 s, float w)
        {
            m.m00 += s.m00 * w; m.m01 += s.m01 * w; m.m02 += s.m02 * w; m.m03 += s.m03 * w;
            m.m10 += s.m10 * w; m.m11 += s.m11 * w; m.m12 += s.m12 * w; m.m13 += s.m13 * w;
            m.m20 += s.m20 * w; m.m21 += s.m21 * w; m.m22 += s.m22 * w; m.m23 += s.m23 * w;
        }

        static void ApplyBlendShapes(SkinnedMeshRenderer renderer, Mesh mesh, Vector3[] verts)
        {
            Vector3[] d0 = null, d1 = null, unusedNormals = null, unusedTangents = null;
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
            {
                float weight = renderer.GetBlendShapeWeight(shape);
                int frames = mesh.GetBlendShapeFrameCount(shape);
                if (Mathf.Abs(weight) < 1e-4f || frames == 0) continue;
                if (PlayerSettings.legacyClampBlendShapeWeights)
                    weight = Mathf.Clamp(weight, 0f, mesh.GetBlendShapeFrameWeight(shape, frames - 1));
                if (d0 == null)
                {
                    d0 = new Vector3[verts.Length];
                    d1 = new Vector3[verts.Length];
                    unusedNormals = new Vector3[verts.Length];
                    unusedTangents = new Vector3[verts.Length];
                }

                int upper = 0;
                while (upper < frames - 1 && mesh.GetBlendShapeFrameWeight(shape, upper) < weight) upper++;
                float w1 = mesh.GetBlendShapeFrameWeight(shape, upper);
                mesh.GetBlendShapeFrameVertices(shape, upper, d1, unusedNormals, unusedTangents);
                if (upper == 0)
                {
                    if (Mathf.Abs(w1) < 1e-6f) continue;
                    for (int i = 0; i < verts.Length; i++) verts[i] += d1[i] * (weight / w1);
                }
                else
                {
                    float w0 = mesh.GetBlendShapeFrameWeight(shape, upper - 1);
                    mesh.GetBlendShapeFrameVertices(shape, upper - 1, d0, unusedNormals, unusedTangents);
                    float t = (weight - w0) / (w1 - w0);
                    for (int i = 0; i < verts.Length; i++) verts[i] += d0[i] + (d1[i] - d0[i]) * t;
                }
            }
        }
    }
}
