using System.Collections.Generic;
using UnityEngine;

namespace Seikyo.PointCloud
{

    /// <summary>
    /// インポート済みの点群タイルを並べる。
    ///
    /// タイルはそれぞれ「自分の中心からの相対座標」で頂点を持っている。
    /// ここで全タイルに共通の基準点を決めて、GameObject の位置で並べ直す。
    ///
    ///   大きい数（タイルどうしの位置関係） -> GameObject の位置
    ///   小さい数（タイル内の位置）         -> 頂点の座標
    ///
    /// こう分けることで、頂点側の float の精度を使い切らずに済む。
    /// </summary>
    public class PointCloudSceneLoader : MonoBehaviour
    {
        [Tooltip("並べる点群アセット。.las をAssets内に置くと自動で作られる")]
        public List<PointCloudAsset> tiles = new List<PointCloudAsset>();

        [Tooltip("点を描くマテリアル。空なら PointCloud/UnlitVertexColor から作る")]
        public Material material;

        [Tooltip("点の間隔がこのピクセル数を下回ったら粗いLODに落とす")]
        [Range(0.5f, 8f)]
        public float targetPixelSpacing = 1.5f;

        [Tooltip("Playしたときにカメラを全体に合わせる")]
        public bool frameCamera = true;

        void Start()
        {
            Build();
        }

        public void Build()
        {
            // 既に作った子を消す
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }

            var valid = new List<PointCloudAsset>();
            foreach (var t in tiles) if (t != null) valid.Add(t);

            if (valid.Count == 0)
            {
                Debug.LogWarning("並べるタイルがありません");
                return;
            }

            var mat = material;
            if (mat == null)
            {
                var shader = Shader.Find("PointCloud/UnlitVertexColor");
                if (shader == null)
                {
                    Debug.LogError("シェーダが見つかりません: PointCloud/UnlitVertexColor");
                    return;
                }
                mat = new Material(shader);
            }

            // ===== 全タイルを包む範囲から、共通の基準点を決める =============
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;

            foreach (var t in valid)
            {
                if (t.minX < minX) minX = t.minX;
                if (t.minY < minY) minY = t.minY;
                if (t.minZ < minZ) minZ = t.minZ;
                if (t.maxX > maxX) maxX = t.maxX;
                if (t.maxY > maxY) maxY = t.maxY;
                if (t.maxZ > maxZ) maxZ = t.maxZ;
            }

            double originX = (minX + maxX) * 0.5;
            double originY = (minY + maxY) * 0.5;
            double originZ = (minZ + maxZ) * 0.5;

            // ===== タイルを置く ============================================
            long finest = 0;
            foreach (var t in valid)
            {
                var go = new GameObject(t.name);
                go.transform.SetParent(transform, false);

                var tile = go.AddComponent<PointCloudTile>();
                tile.asset = t;
                tile.targetPixelSpacing = targetPixelSpacing;
                tile.PlaceRelativeTo(originX, originY, originZ);

                go.GetComponent<MeshRenderer>().sharedMaterial = mat;

                if (t.levelPointCounts != null && t.levelPointCounts.Length > 0)
                    finest += t.levelPointCounts[0];

                // 座標系や軸の並びが食い違っていたら知らせる。混ざると位置がずれる。
                if (t.epsgCode != 0 && t.epsgCode != valid[0].epsgCode)
                    Debug.LogWarning($"{t.name} だけ座標系が違います（EPSG:{t.epsgCode}）");

                if (t.axisSwapped != valid[0].axisSwapped)
                    Debug.LogWarning($"{t.name} だけ軸の並びが違います");
            }

            Debug.Log($"{valid.Count} タイル\n" +
                      $"共通の基準点: ({originX:F3}, {originY:F3}, {originZ:F3})\n" +
                      $"全体範囲: X {maxX - minX:F1} m  Y {maxY - minY:F1} m  Z {maxZ - minZ:F1} m\n" +
                      $"一番細かい段階の合計: {finest:N0} 点");

            if (frameCamera && Camera.main != null)
            {
                float span = (float)System.Math.Max(maxX - minX, maxY - minY);
                Camera.main.transform.position = new Vector3(0, span * 0.6f, -span * 0.8f);
                Camera.main.transform.LookAt(Vector3.zero);
                Camera.main.farClipPlane = span * 5f;
            }
        }
    }

}
