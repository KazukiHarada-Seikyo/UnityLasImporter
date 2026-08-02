using System.IO;

namespace Seikyo.PointCloud
{

    /// <summary>
    /// LASの座標系情報（VLR / EVLR）を読む。
    ///
    /// 座標系は2通りの書き方がある:
    ///   GeoTIFFキー … 数値の羅列。EPSGコードが直接入っている。解釈の余地が無い
    ///   WKT         … 長い文字列。1.4 の形式6〜10 では必須
    ///
    /// 読めたEPSGコードから「軸の順番」を推奨するが、あくまで推奨。
    /// ファイルを書き出したソフトが軸順を無視していることが普通にあるため、
    /// 使う側で上書きできる前提で扱うこと。
    /// </summary>
    public struct LasCrsInfo
    {
        public enum Source { None, GeoTiff, Wkt }

        public enum AxisOrder
        {
            Unknown,          // 判断材料が無い
            EastingNorthing,  // X=東, Y=北。LASの標準。世界の大半の投影座標系
            NorthingEasting,  // X=北, Y=東。日本の平面直角座標系
        }

        /// <summary>投影座標系のEPSGコード。0 なら不明。</summary>
        public int epsgCode;

        /// <summary>地理座標系のEPSGコード。0 なら不明。</summary>
        public int geographicEpsg;

        public Source source;

        /// <summary>WKTから拾えた座標系の名前。無ければ null。</summary>
        public string name;

        /// <summary>推奨する軸の順番。断定ではない。</summary>
        public AxisOrder suggestedAxisOrder;

        /// <summary>推奨の根拠。ログに出して使う側が判断できるようにする。</summary>
        public string axisReason;

        public bool HasCrs => epsgCode != 0 || geographicEpsg != 0;

        // ===== VLR のレコード見出しは54バイト固定 ===============================
        //   0- 1  予約
        //   2-17  User ID（16バイト）
        //  18-19  Record ID
        //  20-21  このあとに続く中身のバイト数
        //  22-53  説明（32バイト）
        const int VlrHeaderSize = 54;

        // EVLR は 1.4 で増えた拡張版。中身のバイト数が8バイトになるため60バイト。
        const int EvlrHeaderSize = 60;

        const string ProjectionUserId = "LASF_Projection";
        const ushort GeoKeyDirectoryTag = 34735;
        const ushort OgcWktRecordId = 2112;

        // GeoTIFFキーの番号
        const ushort GTModelTypeGeoKey = 1024;
        const ushort GeographicTypeGeoKey = 2048;
        const ushort ProjectedCSTypeGeoKey = 3072;

        public static LasCrsInfo Read(FileStream fs, ushort headerSize, uint offsetToPointData,
                                      uint numberOfVlrs, ulong startOfFirstEvlr, uint numberOfEvlrs)
        {
            var crs = new LasCrsInfo();

            // ===== 通常のVLR。ヘッダの直後から、点データの手前まで =============
            long pos = headerSize;
            var head = new byte[VlrHeaderSize];

            for (uint i = 0; i < numberOfVlrs; i++)
            {
                if (pos + VlrHeaderSize > offsetToPointData) break;

                fs.Position = pos;
                if (fs.Read(head, 0, VlrHeaderSize) < VlrHeaderSize) break;

                string userId = Ascii(head, 2, 16);
                ushort recordId = System.BitConverter.ToUInt16(head, 18);
                int payloadLength = System.BitConverter.ToUInt16(head, 20);

                long payloadStart = pos + VlrHeaderSize;
                pos = payloadStart + payloadLength;

                if (userId != ProjectionUserId) continue;
                if (payloadLength <= 0) continue;

                var payload = new byte[payloadLength];
                fs.Position = payloadStart;
                if (fs.Read(payload, 0, payloadLength) < payloadLength) continue;

                if (recordId == GeoKeyDirectoryTag) ParseGeoKeys(payload, ref crs);
                else if (recordId == OgcWktRecordId) ParseWkt(Ascii(payload, 0, payloadLength), ref crs);
            }

            // ===== EVLR。1.4 でファイル末尾側に置かれることがある ===============
            if (numberOfEvlrs > 0 && startOfFirstEvlr > 0 && (long)startOfFirstEvlr < fs.Length)
            {
                long epos = (long)startOfFirstEvlr;
                var ehead = new byte[EvlrHeaderSize];

                for (uint i = 0; i < numberOfEvlrs; i++)
                {
                    if (epos + EvlrHeaderSize > fs.Length) break;

                    fs.Position = epos;
                    if (fs.Read(ehead, 0, EvlrHeaderSize) < EvlrHeaderSize) break;

                    string userId = Ascii(ehead, 2, 16);
                    ushort recordId = System.BitConverter.ToUInt16(ehead, 18);
                    ulong payloadLength = System.BitConverter.ToUInt64(ehead, 20);

                    long payloadStart = epos + EvlrHeaderSize;
                    epos = payloadStart + (long)payloadLength;

                    if (userId != ProjectionUserId) continue;

                    // 座標系の記述が何MBもあることは無い。異常値は読まない。
                    if (payloadLength == 0 || payloadLength > 1024 * 1024) continue;

                    var payload = new byte[payloadLength];
                    fs.Position = payloadStart;
                    if (fs.Read(payload, 0, (int)payloadLength) < (int)payloadLength) continue;

                    if (recordId == GeoKeyDirectoryTag) ParseGeoKeys(payload, ref crs);
                    else if (recordId == OgcWktRecordId) ParseWkt(Ascii(payload, 0, (int)payloadLength), ref crs);
                }
            }

            DecideAxisOrder(ref crs);
            return crs;
        }

        /// <summary>
        /// GeoTIFFキーを読む。
        ///
        /// 中身は ushort が4個ずつ並んでいるだけ。
        ///   先頭4個   … バージョンとキーの個数
        ///   以降4個ずつ … キー番号 / 値の置き場所 / 個数 / 値
        ///
        /// 「値の置き場所」が 0 のときは、4番目がその値そのもの。
        /// EPSGコードはこの形で入っているので、それだけ拾えばよい。
        /// </summary>
        static void ParseGeoKeys(byte[] p, ref LasCrsInfo crs)
        {
            if (p.Length < 8) return;

            int keyCount = System.BitConverter.ToUInt16(p, 6);

            for (int k = 0; k < keyCount; k++)
            {
                int at = 8 + k * 8;
                if (at + 8 > p.Length) break;

                ushort keyId = System.BitConverter.ToUInt16(p, at);
                ushort tiffTagLocation = System.BitConverter.ToUInt16(p, at + 2);
                ushort valueOffset = System.BitConverter.ToUInt16(p, at + 6);

                // 値が別の場所に置かれている形式は、EPSGコードでは使われない
                if (tiffTagLocation != 0) continue;

                switch (keyId)
                {
                    case ProjectedCSTypeGeoKey:
                        // 32767 は「独自定義」を意味する予約値
                        if (valueOffset != 0 && valueOffset != 32767)
                        {
                            crs.epsgCode = valueOffset;
                            crs.source = Source.GeoTiff;
                        }
                        break;

                    case GeographicTypeGeoKey:
                        if (valueOffset != 0 && valueOffset != 32767)
                        {
                            crs.geographicEpsg = valueOffset;
                            if (crs.source == Source.None) crs.source = Source.GeoTiff;
                        }
                        break;

                    case GTModelTypeGeoKey:
                        break;
                }
            }
        }

        /// <summary>
        /// WKTからEPSGコードと名前を拾う。
        ///
        /// WKTは入れ子構造の文法なので、本来はきちんとした構文解析が要る。
        /// ただ実用上は末尾の ID["EPSG",6675] / AUTHORITY["EPSG","6675"] を
        /// 拾えば足りる。入れ子の内側にも同じ書き方が現れるので、
        /// 「一番最後のもの」が外側＝座標系全体のコードになる。
        ///
        /// これは正式な解析ではなく当て物であることを承知の上で使う。
        /// </summary>
        static void ParseWkt(string wkt, ref LasCrsInfo crs)
        {
            if (string.IsNullOrEmpty(wkt)) return;

            crs.source = Source.Wkt;

            // 名前は PROJCRS[" または PROJCS[" の直後の引用符の中
            crs.name = ExtractName(wkt, "PROJCRS[\"") ?? ExtractName(wkt, "PROJCS[\"");

            int code = LastEpsgCode(wkt);
            if (code != 0) crs.epsgCode = code;

            // WKT2 には軸の順番がそのまま書いてある。
            //   AXIS["northing (X)",north, ORDER[1], ...]
            // 表に頼らず読めるので、あればこちらを優先する。
            int a = wkt.IndexOf("AXIS[", System.StringComparison.OrdinalIgnoreCase);
            if (a >= 0)
            {
                int end = wkt.IndexOf(',', a);
                if (end > a)
                {
                    string firstAxis = wkt.Substring(a, end - a).ToLowerInvariant();
                    if (firstAxis.Contains("northing"))
                    {
                        crs.suggestedAxisOrder = AxisOrder.NorthingEasting;
                        crs.axisReason = "WKTの1番目の軸が northing";
                    }
                    else if (firstAxis.Contains("easting"))
                    {
                        crs.suggestedAxisOrder = AxisOrder.EastingNorthing;
                        crs.axisReason = "WKTの1番目の軸が easting";
                    }
                }
            }
        }

        static string ExtractName(string wkt, string marker)
        {
            int i = wkt.IndexOf(marker, System.StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int start = i + marker.Length;
            int end = wkt.IndexOf('"', start);
            return end > start ? wkt.Substring(start, end - start) : null;
        }

        /// <summary>WKT中の最後の EPSG コードを拾う。</summary>
        static int LastEpsgCode(string wkt)
        {
            int result = 0;
            int i = 0;

            while (true)
            {
                int found = wkt.IndexOf("EPSG", i, System.StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                i = found + 4;

                // EPSG のあとに現れる最初の数字の並びを取る。
                // ID["EPSG",6675] も AUTHORITY["EPSG","6675"] もこれで拾える。
                int j = i;
                while (j < wkt.Length && !char.IsDigit(wkt[j]))
                {
                    // 数字の手前に別の要素が始まっていたら、そこで諦める
                    if (wkt[j] == '[' || wkt[j] == ']') break;
                    j++;
                }

                int numStart = j;
                while (j < wkt.Length && char.IsDigit(wkt[j])) j++;

                if (j > numStart && int.TryParse(wkt.Substring(numStart, j - numStart), out int code))
                    result = code;
            }

            return result;
        }

        /// <summary>
        /// EPSGコードから軸の順番を推奨する。
        ///
        /// 日本の平面直角座標系は、法令で「X軸は真北を正、Y軸は真東を正」と
        /// 定められており、EPSGの定義もそれに従って Northing, Easting の順。
        /// 一方でUTMなど世界の大半の投影座標系は Easting, Northing の順。
        ///
        /// 全世界のEPSGを表に持つのは重いので、日本の系だけを持ち、
        /// それ以外は「LASの標準どおり」と仮定する。
        /// </summary>
        static void DecideAxisOrder(ref LasCrsInfo crs)
        {
            // WKTから直接読めていたら、そちらを信じる
            if (crs.suggestedAxisOrder != AxisOrder.Unknown) return;

            if (crs.epsgCode == 0)
            {
                crs.suggestedAxisOrder = AxisOrder.Unknown;
                crs.axisReason = "座標系情報がファイルに入っていない";
                return;
            }

            if (IsJapanPlaneRectangular(crs.epsgCode))
            {
                crs.suggestedAxisOrder = AxisOrder.NorthingEasting;
                crs.axisReason = $"EPSG:{crs.epsgCode} は日本の平面直角座標系（X=北, Y=東）";
            }
            else
            {
                crs.suggestedAxisOrder = AxisOrder.EastingNorthing;
                crs.axisReason = $"EPSG:{crs.epsgCode} は日本の平面直角座標系ではないので標準（X=東, Y=北）と仮定";
            }
        }

        /// <summary>日本の平面直角座標系（19系 × 3測地系）かどうか。</summary>
        public static bool IsJapanPlaneRectangular(int epsg)
        {
            if (epsg >= 6669 && epsg <= 6687) return true;    // JGD2011
            if (epsg >= 2443 && epsg <= 2461) return true;    // JGD2000
            if (epsg >= 30161 && epsg <= 30179) return true;  // 日本測地系（旧）
            return false;
        }

        static string Ascii(byte[] b, int offset, int length)
        {
            int end = offset;
            int limit = System.Math.Min(offset + length, b.Length);
            while (end < limit && b[end] != 0) end++;
            return System.Text.Encoding.ASCII.GetString(b, offset, end - offset).Trim();
        }

        public string Describe()
        {
            if (!HasCrs) return "座標系: 不明（ファイルに情報なし）";

            string s = "座標系: ";
            if (epsgCode != 0) s += $"EPSG:{epsgCode}";
            else s += $"地理座標系 EPSG:{geographicEpsg}";

            if (!string.IsNullOrEmpty(name)) s += $" {name}";
            s += $"（{source}から取得）";
            return s;
        }
    }

}
