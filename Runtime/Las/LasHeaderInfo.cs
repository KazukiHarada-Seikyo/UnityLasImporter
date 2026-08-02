using System.IO;

namespace Seikyo.PointCloud
{

    /// <summary>
    /// LASのヘッダを、バージョンの違いを吸収して読む。
    /// あわせて「このフォーマットでは色や分類が何バイト目にあるか」を決め、
    /// VLRから座標系の情報も拾う。
    /// </summary>
    public struct LasHeaderInfo
    {
        public string path;

        public byte versionMajor;
        public byte versionMinor;
        public ushort headerSize;
        public ushort globalEncoding;

        public uint offsetToPointData;
        public uint numberOfVlrs;

        /// <summary>点データのフォーマット番号（0〜10）</summary>
        public byte pointFormat;

        /// <summary>1点あたりのバイト数。次の点まで何バイト進むか。</summary>
        public ushort stride;

        /// <summary>点の個数。1.4なら8バイト側の値を使う。</summary>
        public ulong pointCount;

        public double scaleX, scaleY, scaleZ;
        public double offX, offY, offZ;
        public double minX, minY, minZ;
        public double maxX, maxY, maxZ;

        /// <summary>LAZ（圧縮）ファイルなら true。中身は読めない。</summary>
        public bool isCompressed;

        /// <summary>仕様のサイズを超えた分。メーカー独自の追加情報が入っている。</summary>
        public int extraBytes;

        /// <summary>VLRから読み取った座標系。読めなければ中身は空。</summary>
        public LasCrsInfo crs;

        // ===== フォーマットごとに変わる位置 =====================================

        /// <summary>色（RGB）の位置。色を持たないフォーマットでは -1。</summary>
        public int rgbOffset;

        /// <summary>分類の位置。形式0〜5は15、形式6〜10は16。</summary>
        public int classOffset;

        /// <summary>形式0〜5では分類バイトの上位3bitが別の意味のフラグ。</summary>
        public bool classNeedsMask;

        public bool HasColor => rgbOffset >= 0;

        static readonly int[] NominalLength = { 20, 28, 26, 34, 57, 63, 30, 36, 38, 59, 67 };

        // 色の位置。-1 は色を持たないフォーマット。
        // 形式2 = 形式0 + 色           -> 20
        // 形式3 = 形式0 + GPS時刻 + 色 -> 28（GPS時刻の8バイトぶん押し出される）
        // 形式7 = 形式6 + 色           -> 30
        static readonly int[] RgbOffsetTable = { -1, -1, 20, 28, -1, 28, -1, 30, 30, -1, 30 };

        public static bool TryRead(string path, out LasHeaderInfo info, out string error)
        {
            info = default;
            info.path = path;
            error = null;

            byte[] h = new byte[375];

            using (var fs = File.OpenRead(path))
            {
                if (fs.Length < 227)
                {
                    error = "ファイルが短すぎます";
                    return false;
                }

                fs.Read(h, 0, 227);

                if (h[0] != 'L' || h[1] != 'A' || h[2] != 'S' || h[3] != 'F')
                {
                    error = "LASファイルではありません";
                    return false;
                }

                info.globalEncoding = System.BitConverter.ToUInt16(h, 6);
                info.versionMajor = h[24];
                info.versionMinor = h[25];
                info.headerSize = System.BitConverter.ToUInt16(h, 94);
                info.offsetToPointData = System.BitConverter.ToUInt32(h, 96);
                info.numberOfVlrs = System.BitConverter.ToUInt32(h, 100);

                // 104バイト目の一番上のビットは「圧縮されている（LAZ）」という印。
                byte rawFormat = h[104];
                info.isCompressed = (rawFormat & 0x80) != 0;
                info.pointFormat = (byte)(rawFormat & 0x3F);

                info.stride = System.BitConverter.ToUInt16(h, 105);
                info.pointCount = System.BitConverter.ToUInt32(h, 107);

                info.scaleX = System.BitConverter.ToDouble(h, 131);
                info.scaleY = System.BitConverter.ToDouble(h, 139);
                info.scaleZ = System.BitConverter.ToDouble(h, 147);
                info.offX = System.BitConverter.ToDouble(h, 155);
                info.offY = System.BitConverter.ToDouble(h, 163);
                info.offZ = System.BitConverter.ToDouble(h, 171);

                info.maxX = System.BitConverter.ToDouble(h, 179);
                info.minX = System.BitConverter.ToDouble(h, 187);
                info.maxY = System.BitConverter.ToDouble(h, 195);
                info.minY = System.BitConverter.ToDouble(h, 203);
                info.maxZ = System.BitConverter.ToDouble(h, 211);
                info.minZ = System.BitConverter.ToDouble(h, 219);

                ulong startOfFirstEvlr = 0;
                uint numberOfEvlrs = 0;

                // バージョン1.4 では点の個数が247バイト目に8バイトで入っている。
                // 107バイト目は 0 になっているので、そこだけ見ると
                // 「点が0個のファイル」に見えてしまう。
                if (info.headerSize > 227)
                {
                    int extra = System.Math.Min((int)info.headerSize, 375) - 227;
                    fs.Read(h, 227, extra);

                    if (info.headerSize >= 375)
                    {
                        startOfFirstEvlr = System.BitConverter.ToUInt64(h, 235);
                        numberOfEvlrs = System.BitConverter.ToUInt32(h, 243);

                        ulong count14 = System.BitConverter.ToUInt64(h, 247);
                        if (count14 != 0) info.pointCount = count14;
                    }
                }

                if (info.pointFormat > 10)
                {
                    error = $"知らないフォーマット番号です: {info.pointFormat}";
                    return false;
                }

                if (info.isCompressed)
                {
                    error = "LAZ（圧縮）ファイルです。展開してから読み込んでください";
                    return false;
                }

                // ===== 座標系を読む ==========================================
                // ヘッダの直後から点データの手前までがVLRの領域。
                info.crs = LasCrsInfo.Read(fs, info.headerSize, info.offsetToPointData,
                                           info.numberOfVlrs, startOfFirstEvlr, numberOfEvlrs);
            }

            int nominal = NominalLength[info.pointFormat];
            info.extraBytes = info.stride - nominal;

            if (info.extraBytes < 0)
            {
                error = $"1点のサイズ({info.stride})が、フォーマット{info.pointFormat}の規定({nominal})より短いです";
                return false;
            }

            info.rgbOffset = RgbOffsetTable[info.pointFormat];

            // 形式0〜5は分類が15バイト目、上位3bitがフラグ。
            // 形式6〜10は16バイト目で、1バイトまるごと分類に使える。
            bool extended = info.pointFormat >= 6;
            info.classOffset = extended ? 16 : 15;
            info.classNeedsMask = !extended;

            return true;
        }

        public string Describe() =>
            $"LAS {versionMajor}.{versionMinor}  形式{pointFormat}  " +
            $"{pointCount:N0}点  1点{stride}B" +
            (extraBytes > 0 ? $"（うちおまけ{extraBytes}B）" : "") +
            (HasColor ? "  色あり" : "  色なし") +
            $"\n  範囲 X {maxX - minX:F1}m  Y {maxY - minY:F1}m  Z {maxZ - minZ:F1}m" +
            $"\n  {crs.Describe()}";
    }

}
