using UnityEngine;

namespace ClothFit
{
    /// <summary>生成メッシュのアセットに同梱し、「元に戻す」で使う元メッシュを覚えておく。</summary>
    public class ClothFitRecord : ScriptableObject
    {
        public Mesh originalMesh;
    }
}
