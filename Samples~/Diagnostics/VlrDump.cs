using System.IO;
using UnityEngine;
using Seikyo.PointCloud;

namespace Seikyo.PointCloud.Samples
{

    /// <summary>
    /// LASのVLR（ヘッダ直後の可変長領域）に何が入っているかを一覧表示する。
    ///
    /// 座標系が読めないとき、「そもそも入っていない」のか
    /// 「入っているのに読めていない」のかを切り分けるための道具。
    /// </summary>
    public class VlrDump : MonoBehaviour
    {
        [Tooltip("調べる .las のフルパス")]
        public string filePath;

        void Start()
        {
            if (string.IsNullOrEmpty(filePath))
            {
                Debug.LogWarning("VlrDump: filePath が空なので何もしません");
                return;
            }

            if (!File.Exists(filePath))
            {
                Debug.LogError($"ファイルが見つかりません: {filePath}");
                return;
            }

            var sb = new System.Text.StringBuilder();

            using (var fs = File.OpenRead(filePath))
            {
                byte[] h = new byte[227];
                fs.Read(h, 0, 227);

                ushort headerSize = System.BitConverter.ToUInt16(h, 94);
                uint offsetToPointData = System.BitConverter.ToUInt32(h, 96);
                uint vlrCount = System.BitConverter.ToUInt32(h, 100);

                // ヘッダの終わりから点データの始まりまでが、VLRが置かれる領域。
                long region = offsetToPointData - headerSize;

                sb.AppendLine($"ヘッダサイズ: {headerSize}");
                sb.AppendLine($"点データ開始: {offsetToPointData}");
                sb.AppendLine($"VLRの宣言数: {vlrCount}");
                sb.AppendLine($"VLR領域の広さ: {region} バイト");
                sb.AppendLine();

                if (vlrCount == 0)
                {
                    sb.AppendLine("→ VLRが0個。座標系情報はファイルに入っていません。");
                    Debug.Log(sb.ToString());
                    return;
                }

                long pos = headerSize;
                var head = new byte[54];

                for (uint i = 0; i < vlrCount; i++)
                {
                    if (pos + 54 > offsetToPointData)
                    {
                        sb.AppendLine($"[{i}] 宣言より手前で領域が尽きました（{pos} バイト目）");
                        break;
                    }

                    fs.Position = pos;
                    fs.Read(head, 0, 54);

                    //  2-17  User ID（誰が書いたか）
                    // 18-19  Record ID（何のデータか）
                    // 20-21  このあとに続く中身のバイト数
                    // 22-53  説明
                    string userId = Ascii(head, 2, 16);
                    ushort recordId = System.BitConverter.ToUInt16(head, 18);
                    int length = System.BitConverter.ToUInt16(head, 20);
                    string desc = Ascii(head, 22, 32);

                    string meaning = Meaning(userId, recordId);

                    sb.AppendLine($"[{i}] UserID=\"{userId}\"  RecordID={recordId}  中身={length}B");
                    if (!string.IsNullOrEmpty(desc)) sb.AppendLine($"     説明: {desc}");
                    if (meaning != null) sb.AppendLine($"     → {meaning}");

                    pos += 54 + length;
                }
            }

            Debug.Log(sb.ToString());
        }

        static string Meaning(string userId, ushort recordId)
        {
            if (userId != "LASF_Projection") return null;

            switch (recordId)
            {
                case 34735: return "GeoTIFFキー（EPSGコードがここに入る）";
                case 34736: return "GeoTIFFの小数パラメータ";
                case 34737: return "GeoTIFFの文字列パラメータ";
                case 2111: return "WKT（鉛直方向の座標系）";
                case 2112: return "WKT（座標系）";
                default: return "座標系まわりの何か";
            }
        }

        static string Ascii(byte[] b, int offset, int length)
        {
            int end = offset;
            int limit = System.Math.Min(offset + length, b.Length);
            while (end < limit && b[end] != 0) end++;
            return System.Text.Encoding.ASCII.GetString(b, offset, end - offset).Trim();
        }
    }

}
