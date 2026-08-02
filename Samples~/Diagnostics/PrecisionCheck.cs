using System.IO;
using UnityEngine;
using Seikyo.PointCloud;

namespace Seikyo.PointCloud.Samples
{

    /// <summary>
    /// LASを読んで、float32 にしたときに各軸がどれだけ歪むかを数字で出す。
    ///
    /// 目視では モアレ と 精度落ち の区別が付かないので、間隔を直接測る。
    /// LasTestFileWriter が作った規則正しい格子に対して使うのが分かりやすい。
    ///
    /// 同じファイル・同じコードでも、座標の大きい軸ほど大きく壊れる。
    /// </summary>
    public class PrecisionCheck : MonoBehaviour
    {
        [Tooltip("調べる .las のフルパス")]
        public string filePath;

        [Tooltip("何行ぶん調べるか")]
        public int sampleRows = 12;

        void Start()
        {
            if (!LasHeaderInfo.TryRead(filePath, out LasHeaderInfo info, out string err))
            {
                Debug.LogError($"読めません: {err}");
                return;
            }

            double anchorX = (info.minX + info.maxX) * 0.5;
            double anchorY = (info.minY + info.maxY) * 0.5;

            // LasTestFileWriter は X を内側ループで回しているので、
            //   隣の点        -> X が1マス進む
            //   side 個先の点 -> Y が1マス進む
            int side = Mathf.RoundToInt(Mathf.Sqrt(info.pointCount));

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(info.Describe());
            sb.AppendLine($"格子 {side} x {side}   アンカー ({anchorX:F3}, {anchorY:F3})");
            sb.AppendLine();

            using (var fs = File.OpenRead(info.path))
            {
                sb.AppendLine("=== X方向（隣の点との間隔） ===");
                Measure(fs, info, 1, info.scaleX, info.offX, anchorX, 0, sb);

                sb.AppendLine();
                sb.AppendLine("=== Y方向（1行先との間隔） ===");
                Measure(fs, info, side, info.scaleY, info.offY, anchorY, 4, sb);
            }

            Debug.Log(sb.ToString());
        }

        /// <summary>
        /// step 個おきに点を拾い、アンカーあり／なしで float にしたときの間隔を測る。
        /// fieldOffset は点レコード内のバイト位置（X=0, Y=4）。
        /// </summary>
        void Measure(FileStream fs, LasHeaderInfo info, int step,
                     double scale, double offset, double anchor, int fieldOffset,
                     System.Text.StringBuilder sb)
        {
            var buf = new byte[4];

            double prevExact = 0;
            float prevRaw = 0, prevAnchored = 0;

            for (int r = 0; r < sampleRows; r++)
            {
                long index = (long)r * step;
                if ((ulong)index >= info.pointCount) break;

                fs.Position = info.offsetToPointData + index * info.stride + fieldOffset;
                fs.Read(buf, 0, 4);

                int vi = System.BitConverter.ToInt32(buf, 0);
                double exact = vi * scale + offset;

                float raw = (float)exact;                 // そのまま float に
                float anchored = (float)(exact - anchor); // 引いてから float に

                if (r > 0)
                {
                    double dExact = exact - prevExact;
                    double dRaw = raw - prevRaw;
                    double dAnchored = anchored - prevAnchored;

                    string flag = Mathf.Abs((float)(dRaw - dExact)) > 1e-6f ? "  <-- ずれ" : "";

                    sb.AppendLine(
                        $"  正 {dExact * 1000:F3} mm   " +
                        $"アンカーあり {dAnchored * 1000:F3} mm   " +
                        $"アンカーなし {dRaw * 1000:F3} mm{flag}");
                }

                prevExact = exact;
                prevRaw = raw;
                prevAnchored = anchored;
            }
        }
    }

}
