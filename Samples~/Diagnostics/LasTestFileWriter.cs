using System.IO;
using UnityEngine;
using Seikyo.PointCloud;

namespace Seikyo.PointCloud.Samples
{

    /// <summary>
    /// テスト用の .las を書き出す。
    ///
    /// 狙い:
    ///   - 座標を大きな値に置く（float が苦しむ位置）
    ///   - 細かい格子を作る（間隔が保たれるかを見る）
    ///   - 色を付ける／付けないを選べる（形式1・2・3）
    ///   - 色を8bitで入れるか16bitで入れるかを選べる（判定の検証用）
    /// </summary>
    public class LasTestFileWriter : MonoBehaviour
    {
        public enum Format
        {
            Format1_NoColor = 1,   // XYZ + 強度 + GPS時刻。28バイト
            Format2_Color = 2,     // XYZ + 強度 + 色。26バイト。色は20バイト目
            Format3_ColorGps = 3,  // XYZ + 強度 + GPS時刻 + 色。34バイト。色は28バイト目
        }

        [Header("出力先（フォルダではなくファイル名まで書く）")]
        public string outputPath = "";

        [Header("形式")]
        public Format format = Format.Format2_Color;

        [Tooltip("色を 0〜255 で入れる。実ファイルの多くがこの入れ方をしている")]
        public bool write8BitColor = true;

        [Header("置く場所（大きくすると float が苦しむ）")]
        public double originX = -4500.0;
        public double originY = 165375.0;
        public double originZ = 45.0;

        [Header("大きさと密度")]
        [Tooltip("一辺の長さ（m）")]
        public double sizeMeters = 30.0;
        [Tooltip("点の間隔（m）")]
        public double spacing = 0.05;

        [Header("刻む波")]
        [Tooltip("波の高さ（m）。0.005 = 5mm")]
        public double amplitude = 0.005;
        [Tooltip("波の周期（m）")]
        public double wavelength = 2.0;

        [Header("LASの分解能")]
        [Tooltip("0.001 = mm単位で保持。0.01 なら cm単位")]
        public double scale = 0.001;

        void Start()
        {
            if (string.IsNullOrEmpty(outputPath))
            {
                Debug.LogError("outputPath を設定してください（ファイル名まで）");
                return;
            }

            // フォルダを指定してしまった場合の保険。
            // File.Create はフォルダに対して「アクセス拒否」を返すため。
            if (Directory.Exists(outputPath))
            {
                outputPath = Path.Combine(outputPath, "wave_test.las");
                Debug.LogWarning($"フォルダが指定されたのでファイル名を足しました: {outputPath}");
            }

            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            // 形式ごとの1点のバイト数と、色の位置
            byte pdrf = (byte)format;
            ushort stride = pdrf == 1 ? (ushort)28 : pdrf == 2 ? (ushort)26 : (ushort)34;
            bool hasColor = pdrf != 1;
            bool hasGps = pdrf != 2;

            int side = Mathf.Max(2, (int)(sizeMeters / spacing));
            int pointCount = side * side;

            Debug.Log($"形式{pdrf} / 1点{stride}B / {side} x {side} = {pointCount:N0} 点を書き出します...");

            // ===== 点を作る ============================================
            var xi = new int[pointCount];
            var yi = new int[pointCount];
            var zi = new int[pointCount];
            var cr = new ushort[pointCount];
            var cg = new ushort[pointCount];
            var cb = new ushort[pointCount];

            // 色の上限。8bitなら255、16bitなら65535。
            int colorMax = write8BitColor ? 255 : 65535;

            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;

            int k = 0;
            for (int iy = 0; iy < side; iy++)
            {
                for (int ix = 0; ix < side; ix++)
                {
                    double lx = ix * spacing;
                    double ly = iy * spacing;

                    double x = originX + lx;
                    double y = originY + ly;
                    double z = originZ + amplitude * System.Math.Sin(2.0 * System.Math.PI * lx / wavelength);

                    xi[k] = (int)System.Math.Round(x / scale);
                    yi[k] = (int)System.Math.Round(y / scale);
                    zi[k] = (int)System.Math.Round(z / scale);

                    if (hasColor)
                    {
                        // 位置から色を作る。標高由来の色と見分けが付くように、
                        // 赤は横方向、緑は縦方向のグラデーションにする。
                        double u = lx / sizeMeters;
                        double v = ly / sizeMeters;
                        cr[k] = (ushort)(u * colorMax);
                        cg[k] = (ushort)(v * colorMax);
                        cb[k] = (ushort)(colorMax * 0.5);
                    }

                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                    if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;

                    k++;
                }
            }

            // ===== ファイルに書く ======================================
            // 読むときに見ていた位置に、上から順に値を入れていくだけ。
            using (var fs = File.Create(outputPath))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(new byte[] { (byte)'L', (byte)'A', (byte)'S', (byte)'F' }); // 0
                w.Write((ushort)0);                     // 4   File Source ID
                w.Write((ushort)0);                     // 6   Global Encoding
                w.Write(new byte[16]);                  // 8   GUID
                w.Write((byte)1);                       // 24  バージョン major
                w.Write((byte)2);                       // 25  バージョン minor
                WriteFixed(w, "PointCloudKit", 32);     // 26  System Identifier
                WriteFixed(w, "LasTestFileWriter", 32); // 58  Generating Software
                w.Write((ushort)1);                     // 90  作成日
                w.Write((ushort)2026);                  // 92  作成年
                w.Write((ushort)227);                   // 94  ヘッダサイズ
                w.Write((uint)227);                     // 96  点データの開始位置
                w.Write((uint)0);                       // 100 VLRの数
                w.Write(pdrf);                          // 104 フォーマット番号
                w.Write(stride);                        // 105 1点のバイト数
                w.Write((uint)pointCount);              // 107 点の数

                w.Write((uint)pointCount);              // 111 リターン別の点数（5個）
                for (int i = 0; i < 4; i++) w.Write((uint)0);

                w.Write(scale); w.Write(scale); w.Write(scale);  // 131 スケール
                w.Write(0.0); w.Write(0.0); w.Write(0.0);        // 155 オフセット

                w.Write(maxX); w.Write(minX);           // 179 範囲。Max→Min の順。
                w.Write(maxY); w.Write(minY);
                w.Write(maxZ); w.Write(minZ);

                for (int i = 0; i < pointCount; i++)
                {
                    w.Write(xi[i]);          // 0  X（整数）
                    w.Write(yi[i]);          // 4  Y（整数）
                    w.Write(zi[i]);          // 8  Z（整数）
                    w.Write((ushort)1000);   // 12 強度
                    w.Write((byte)0x09);     // 14 「1回のうち1回目の反射」
                    w.Write((byte)2);        // 15 分類（2 = 地面）
                    w.Write((sbyte)0);       // 16 スキャン角
                    w.Write((byte)0);        // 17 ユーザーデータ
                    w.Write((ushort)1);      // 18 点の出所ID

                    // ここから先が形式で変わる。
                    // 形式2: そのまま色       -> 色は20バイト目
                    // 形式3: GPS時刻のあとに色 -> 色は28バイト目
                    if (hasGps) w.Write(0.0);

                    if (hasColor)
                    {
                        w.Write(cr[i]);
                        w.Write(cg[i]);
                        w.Write(cb[i]);
                    }
                }
            }

            var fi = new FileInfo(outputPath);
            Debug.Log(
                $"書き出し完了: {outputPath}\n" +
                $"形式{pdrf} / {pointCount:N0} 点 / {fi.Length:N0} バイト\n" +
                (hasColor ? $"色: 0〜{colorMax}（{(write8BitColor ? "8bit" : "16bit")}の入れ方）\n" : "色: なし\n") +
                $"X: {minX:F3} 〜 {maxX:F3}\n" +
                $"Y: {minY:F3} 〜 {maxY:F3}\n" +
                $"Z: {minZ:F4} 〜 {maxZ:F4}  （波の高さ {(maxZ - minZ) * 1000:F1} mm）");
        }

        /// <summary>固定長の文字列フィールドを書く。余りは0で埋める。</summary>
        static void WriteFixed(BinaryWriter w, string text, int length)
        {
            var buf = new byte[length];
            for (int i = 0; i < text.Length && i < length; i++) buf[i] = (byte)text[i];
            w.Write(buf);
        }
    }

}
