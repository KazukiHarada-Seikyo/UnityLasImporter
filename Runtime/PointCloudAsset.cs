using UnityEngine;

namespace Seikyo.PointCloud
{

    /// <summary>
    /// インポート済みの点群1タイル分。
    ///
    /// 頂点の座標は「このタイルの中心からの相対位置」で入っている。
    /// 元の座標に戻すには anchor を足す。
    /// 大きい数（タイルの位置）と小さい数（タイル内の位置）を分けることで、
    /// float の精度を使い切らずに済む。
    /// </summary>
    public class PointCloudAsset : ScriptableObject
    {
        [Header("元の座標系での位置")]
        [Tooltip("このタイルの中心。頂点座標にこれを足すと元の座標に戻る")]
        public double anchorX, anchorY, anchorZ;

        [Tooltip("元ファイルでの範囲")]
        public double minX, minY, minZ;
        public double maxX, maxY, maxZ;

        [Header("座標系")]
        [Tooltip("読み取れたEPSGコード。0 なら不明")]
        public int epsgCode;

        public string crsName;

        [Tooltip("取り込むときに X と Y を入れ替えたか")]
        public bool axisSwapped;

        [Header("中身")]
        public string sourceFileName;
        public long sourcePointCount;
        public int pointFormat;

        [Header("LOD")]
        [Tooltip("各段階のマス目の一辺（m）。細かい順")]
        public float[] cellSizes;

        [Tooltip("各段階のMesh。cellSizes と同じ並び")]
        public Mesh[] levels;

        [Tooltip("各段階の点数")]
        public int[] levelPointCounts;

        /// <summary>タイルの水平方向の大きさ（m）。LODの切り替え距離の計算に使う。</summary>
        public float HorizontalSize => (float)System.Math.Max(maxX - minX, maxY - minY);

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"{sourceFileName}  形式{pointFormat}  元 {sourcePointCount:N0} 点");
            sb.AppendLine($"中心 ({anchorX:F3}, {anchorY:F3}, {anchorZ:F3})" +
                          (epsgCode != 0 ? $"  EPSG:{epsgCode}" : "  座標系不明"));

            if (cellSizes != null)
            {
                for (int i = 0; i < cellSizes.Length; i++)
                    sb.AppendLine($"  LOD{i}  {cellSizes[i]} m  {levelPointCounts[i]:N0} 点");
            }

            return sb.ToString();
        }
    }

}
