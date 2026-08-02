using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor.AssetImporters;
using Seikyo.PointCloud;

namespace Seikyo.PointCloud.Editor
{

    /// <summary>
    /// .las をUnityのアセットに変換する。
    ///
    /// このスクリプトは Assets/.../Editor/ フォルダの中に置くこと。
    /// Editor専用のAPIを使っているので、外に置くとビルドが通らない。
    ///
    /// 変換は .las を Assets 内に置いた時点で1回だけ走る。
    /// 以降は変換済みのアセットが読まれるので、実行のたびに待たされない。
    /// 設定を変えると自動で変換し直される。
    /// </summary>
    [ScriptedImporter(version: 1, ext: "las")]
    public class LasImporter : ScriptedImporter
    {
        public enum ColorSource
        {
            Auto,           // 色があればRGB、無ければ標高
            Elevation,
            Rgb,
            Intensity,
            Classification,
        }

        public enum ColorDepth { Auto, Bit8, Bit16 }

        public enum AxisOrderMode { Auto, LasStandard, JapanSurvey }

        [Header("LOD")]
        [Tooltip("一番細かい段階のマス目（m）")]
        public float finestCellSize = 0.5f;

        [Tooltip("段階の数。1段ごとにマス目が2倍になる")]
        [Range(1, 8)]
        public int levelCount = 4;

        [Tooltip("1マスの中から、どの点を残すか")]
        public GridDecimator.Representative representative = GridDecimator.Representative.First;

        [Header("軸")]
        public AxisOrderMode axisOrder = AxisOrderMode.Auto;

        [Header("色")]
        public ColorSource colorSource = ColorSource.Auto;
        public ColorDepth colorDepth = ColorDepth.Auto;

        public override void OnImportAsset(AssetImportContext ctx)
        {
            if (!LasHeaderInfo.TryRead(ctx.assetPath, out LasHeaderInfo info, out string error))
            {
                ctx.LogImportError($"読み込めません: {error}");
                return;
            }

            var asset = ScriptableObject.CreateInstance<PointCloudAsset>();
            asset.name = Path.GetFileNameWithoutExtension(ctx.assetPath);
            asset.sourceFileName = Path.GetFileName(ctx.assetPath);
            asset.sourcePointCount = (long)info.pointCount;
            asset.pointFormat = info.pointFormat;

            asset.minX = info.minX; asset.minY = info.minY; asset.minZ = info.minZ;
            asset.maxX = info.maxX; asset.maxY = info.maxY; asset.maxZ = info.maxZ;

            // タイル自身の中心をアンカーにする。
            // 隣のタイルを知らなくても決まる値であることが重要。
            // タイル同士の位置合わせは、実行時に GameObject の位置で行う。
            asset.anchorX = (info.minX + info.maxX) * 0.5;
            asset.anchorY = (info.minY + info.maxY) * 0.5;
            asset.anchorZ = (info.minZ + info.maxZ) * 0.5;

            asset.epsgCode = info.crs.epsgCode;
            asset.crsName = info.crs.name;

            bool swap = ResolveSwap(info);
            asset.axisSwapped = swap;

            // 色の基準を先に測る
            ColorSource resolvedColor = colorSource;
            if (resolvedColor == ColorSource.Auto)
                resolvedColor = info.HasColor ? ColorSource.Rgb : ColorSource.Elevation;
            if (resolvedColor == ColorSource.Rgb && !info.HasColor)
                resolvedColor = ColorSource.Elevation;

            Probe(info, out float colorScale, out float intensityScale);

            // ===== 段階ごとに間引いてMeshを作る ============================
            int levels = Mathf.Clamp(levelCount, 1, 8);
            float finest = Mathf.Max(0.001f, finestCellSize);

            asset.cellSizes = new float[levels];
            asset.levels = new Mesh[levels];
            asset.levelPointCounts = new int[levels];

            for (int L = 0; L < levels; L++)
            {
                float cell = finest * Mathf.Pow(2, L);
                asset.cellSizes[L] = cell;

                Mesh mesh = BuildLevel(info, asset, swap, cell,
                                       resolvedColor, colorScale, intensityScale);

                mesh.name = $"{asset.name}_LOD{L}_{cell}m";
                asset.levels[L] = mesh;
                asset.levelPointCounts[L] = mesh.vertexCount;

                ctx.AddObjectToAsset(mesh.name, mesh);
            }

            ctx.AddObjectToAsset("PointCloud", asset);
            ctx.SetMainObject(asset);

            ctx.LogImportWarning(asset.Describe());
        }

        bool ResolveSwap(LasHeaderInfo info)
        {
            switch (axisOrder)
            {
                case AxisOrderMode.LasStandard: return false;
                case AxisOrderMode.JapanSurvey: return true;
                default:
                    return info.crs.suggestedAxisOrder == LasCrsInfo.AxisOrder.NorthingEasting;
            }
        }

        /// <summary>
        /// 冒頭を少し読んで、色と強度の最大値を調べる。
        /// 色は仕様上16bitだが、実際には 0〜255 を入れているファイルが多い。
        /// </summary>
        void Probe(LasHeaderInfo info, out float colorScale, out float intensityScale)
        {
            const int sampleCount = 10000;

            int maxRgb = 0;
            int maxIntensity = 0;

            int n = (int)System.Math.Min(info.pointCount, (ulong)sampleCount);
            if (n > 0)
            {
                var buf = new byte[n * info.stride];

                using (var fs = File.OpenRead(info.path))
                {
                    fs.Position = info.offsetToPointData;

                    int filled = 0;
                    while (filled < buf.Length)
                    {
                        int got = fs.Read(buf, filled, buf.Length - filled);
                        if (got <= 0) break;
                        filled += got;
                    }
                    n = filled / info.stride;
                }

                for (int i = 0; i < n; i++)
                {
                    int at = i * info.stride;

                    int inten = System.BitConverter.ToUInt16(buf, at + 12);
                    if (inten > maxIntensity) maxIntensity = inten;

                    if (info.rgbOffset >= 0)
                    {
                        int r = System.BitConverter.ToUInt16(buf, at + info.rgbOffset);
                        int g = System.BitConverter.ToUInt16(buf, at + info.rgbOffset + 2);
                        int b = System.BitConverter.ToUInt16(buf, at + info.rgbOffset + 4);
                        if (r > maxRgb) maxRgb = r;
                        if (g > maxRgb) maxRgb = g;
                        if (b > maxRgb) maxRgb = b;
                    }
                }
            }

            switch (colorDepth)
            {
                case ColorDepth.Bit8: colorScale = 1f / 255f; break;
                case ColorDepth.Bit16: colorScale = 1f / 65535f; break;
                default: colorScale = maxRgb <= 255 ? 1f / 255f : 1f / 65535f; break;
            }

            intensityScale = maxIntensity > 0 ? 1f / maxIntensity : 1f / 65535f;
        }

        Mesh BuildLevel(LasHeaderInfo info, PointCloudAsset asset, bool swap, float cell,
                        ColorSource colorMode, float colorScale, float intensityScale)
        {
            // マス目の原点をマス目の倍数に丸める。
            // こうすると、隣のタイルを知らなくても格子線が同じ位置に来る。
            // ファイルごとに独立して処理しても継ぎ目がずれない。
            double gridX = System.Math.Floor(info.minX / cell) * cell;
            double gridY = System.Math.Floor(info.minY / cell) * cell;
            double gridZ = System.Math.Floor(info.minZ / cell) * cell;

            var decimator = new GridDecimator(gridX, gridY, gridZ, cell, representative);

            double heightRange = info.maxZ - info.minZ;
            if (heightRange <= 0) heightRange = 1;

            const int chunkPoints = 65536;
            byte[] buf = new byte[chunkPoints * info.stride];

            ulong done = 0;
            using (var fs = File.OpenRead(info.path))
            {
                fs.Position = info.offsetToPointData;

                while (done < info.pointCount)
                {
                    int want = (int)System.Math.Min((ulong)chunkPoints, info.pointCount - done);
                    int wantBytes = want * info.stride;

                    int filled = 0;
                    while (filled < wantBytes)
                    {
                        int got = fs.Read(buf, filled, wantBytes - filled);
                        if (got <= 0) break;
                        filled += got;
                    }
                    int decoded = filled / info.stride;
                    if (decoded == 0) break;

                    for (int i = 0; i < decoded; i++)
                    {
                        int at = i * info.stride;

                        int xi = System.BitConverter.ToInt32(buf, at + 0);
                        int yi = System.BitConverter.ToInt32(buf, at + 4);
                        int zi = System.BitConverter.ToInt32(buf, at + 8);

                        // 整数 → 実座標。ここは必ず double のまま。
                        double x = xi * info.scaleX + info.offX;
                        double y = yi * info.scaleY + info.offY;
                        double z = zi * info.scaleZ + info.offZ;

                        // タイル中心を引いてから float にする
                        float lx = (float)(x - asset.anchorX);
                        float ly = (float)(y - asset.anchorY);
                        float lz = (float)(z - asset.anchorZ);

                        // 測量(Z上) -> Unity(Y上)。横の2軸は並びに応じて入れ替える。
                        Vector3 v = swap ? new Vector3(ly, lz, lx) : new Vector3(lx, lz, ly);

                        Color32 c = MakeColor(info, buf, at, z, colorMode,
                                              colorScale, intensityScale, heightRange);

                        decimator.Add(x, y, z, v, c);
                    }

                    done += (ulong)decoded;
                }
            }

            int count = decimator.Count;

            var vArray = new Vector3[count];
            var cArray = new Color32[count];
            for (int i = 0; i < count; i++)
            {
                vArray[i] = decimator.Vertices[i];
                cArray[i] = decimator.Colors[i];
            }

            var mesh = new Mesh();
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vArray);
            mesh.SetColors(cArray);

            var indices = new int[count];
            for (int i = 0; i < count; i++) indices[i] = i;
            mesh.SetIndices(indices, MeshTopology.Points, 0);

            mesh.RecalculateBounds();
            return mesh;
        }

        Color32 MakeColor(LasHeaderInfo info, byte[] buf, int at, double z,
                          ColorSource mode, float colorScale, float intensityScale,
                          double heightRange)
        {
            switch (mode)
            {
                case ColorSource.Rgb:
                    if (info.rgbOffset < 0) break;
                    {
                        float r = System.BitConverter.ToUInt16(buf, at + info.rgbOffset) * colorScale;
                        float g = System.BitConverter.ToUInt16(buf, at + info.rgbOffset + 2) * colorScale;
                        float b = System.BitConverter.ToUInt16(buf, at + info.rgbOffset + 4) * colorScale;
                        return new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b));
                    }

                case ColorSource.Intensity:
                    {
                        // 強度は全フォーマット共通で12バイト目
                        float v = Mathf.Clamp01(System.BitConverter.ToUInt16(buf, at + 12) * intensityScale);
                        return new Color(v, v, v);
                    }

                case ColorSource.Classification:
                    {
                        byte c = buf[at + info.classOffset];

                        // 形式0〜5では上位3bitが別の意味のフラグ。潰さないと化ける。
                        if (info.classNeedsMask) c &= 0x1F;

                        return ClassColor(c);
                    }
            }

            // 標高（既定）。
            // このタイル自身の高さ範囲で正規化するので、
            // 標高差が大きく違うタイル同士では色がつながらない点に注意。
            float t = (float)((z - info.minZ) / heightRange);
            return Color.HSVToRGB(0.66f * (1f - Mathf.Clamp01(t)), 1f, 1f);
        }

        /// <summary>ASPRSが定めた分類番号に色を割り当てる。</summary>
        static Color ClassColor(byte c)
        {
            switch (c)
            {
                case 0:  return new Color(0.5f, 0.5f, 0.5f);
                case 1:  return new Color(0.7f, 0.7f, 0.7f);
                case 2:  return new Color(0.60f, 0.40f, 0.20f); // 地面
                case 3:  return new Color(0.40f, 0.70f, 0.30f); // 低い植生
                case 4:  return new Color(0.25f, 0.60f, 0.25f); // 中位の植生
                case 5:  return new Color(0.10f, 0.45f, 0.15f); // 高い植生
                case 6:  return new Color(0.90f, 0.35f, 0.25f); // 建物
                case 7:  return new Color(1.00f, 0.10f, 0.60f); // ノイズ（低い点）
                case 9:  return new Color(0.20f, 0.50f, 0.95f); // 水面
                case 10: return new Color(0.55f, 0.30f, 0.75f); // 鉄道
                case 11: return new Color(0.35f, 0.35f, 0.40f); // 道路面
                case 13: return new Color(0.95f, 0.85f, 0.30f);
                case 14: return new Color(0.95f, 0.75f, 0.20f); // 電線
                case 15: return new Color(0.85f, 0.60f, 0.15f); // 送電塔
                case 17: return new Color(0.75f, 0.75f, 0.85f); // 橋梁
                case 18: return new Color(1.00f, 0.30f, 0.30f); // ノイズ（高い点）
                default: return new Color(0.85f, 0.85f, 0.85f);
            }
        }
    }

}
