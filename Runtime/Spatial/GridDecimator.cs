using System.Collections.Generic;
using UnityEngine;

namespace Seikyo.PointCloud
{

    /// <summary>
    /// 空間をマス目に区切って、1マスにつき1点だけ残す。
    ///
    /// 「先頭からN点」で減らすと、点はファイル内で測った順に並んでいるので
    /// 場所が偏る（後半が丸ごと消える）。マス目で減らせば全域から均等に残る。
    ///
    /// マス目の基準点（origin）は全ファイル共通にすること。
    /// ファイルごとに切るとタイル境界でマスがずれ、継ぎ目に二重や抜けができる。
    /// </summary>
    public class GridDecimator
    {
        public enum Representative
        {
            First,      // 最初に来た点。比較しないので一番速い
            Lowest,     // 一番低い点。地面が残るのでDEM向き
            Highest,    // 一番高い点。樹冠や屋根が残る
            CellCenter, // マスの中心に一番近い点。見た目が均等になる
        }

        // 1軸あたり21ビット = 約200万マス。
        // 0.1m のマスなら 200km 四方まで表せる。
        const int BitsPerAxis = 21;
        const long MaxCell = (1L << BitsPerAxis) - 1;

        readonly double _originX, _originY, _originZ;
        readonly double _cellSize;
        readonly Representative _mode;

        // マスの識別番号 -> 保存済みリストの何番目か
        readonly Dictionary<ulong, int> _cellToIndex = new Dictionary<ulong, int>();

        readonly List<Vector3> _vertices = new List<Vector3>();
        readonly List<Color32> _colors = new List<Color32>();

        // 代表点を選ぶための比較値。小さいほど良い、という向きに揃えてある。
        readonly List<double> _score = new List<double>();

        public IReadOnlyList<Vector3> Vertices => _vertices;
        public IReadOnlyList<Color32> Colors => _colors;

        /// <summary>残った点の数（＝点が入っているマスの数）</summary>
        public int Count => _vertices.Count;

        /// <summary>読み込んだ点の総数。減った割合を出すのに使う。</summary>
        public long Examined { get; private set; }

        public GridDecimator(double originX, double originY, double originZ,
                             double cellSize, Representative mode)
        {
            _originX = originX;
            _originY = originY;
            _originZ = originZ;
            _cellSize = cellSize > 0 ? cellSize : 1.0;
            _mode = mode;
        }

        /// <summary>
        /// 点を1つ渡す。
        ///
        /// x, y, z は元の座標（double）。マスの計算と代表点の比較に使う。
        /// vertex と color は、既に変換済みの表示用の値。
        /// 座標変換と色付けは呼び出す側の仕事、マス分けはこちらの仕事、と分けてある。
        /// </summary>
        public void Add(double x, double y, double z, Vector3 vertex, Color32 color)
        {
            Examined++;

            ulong key = CellKey(x, y, z);

            if (!_cellToIndex.TryGetValue(key, out int index))
            {
                // このマスは初めて。無条件で入れる。
                _cellToIndex[key] = _vertices.Count;
                _vertices.Add(vertex);
                _colors.Add(color);
                _score.Add(Score(x, y, z));
                return;
            }

            // First は「最初に来た点」なので、2点目以降は見なくてよい
            if (_mode == Representative.First) return;

            double s = Score(x, y, z);
            if (s < _score[index])
            {
                _vertices[index] = vertex;
                _colors[index] = color;
                _score[index] = s;
            }
        }

        /// <summary>
        /// 代表点の比較値。小さい方を採用する向きに揃えてある。
        /// 「一番高い点」は高さの符号を反転させることで同じ比較で扱える。
        /// </summary>
        double Score(double x, double y, double z)
        {
            switch (_mode)
            {
                case Representative.Lowest:
                    return z;

                case Representative.Highest:
                    return -z;

                case Representative.CellCenter:
                    {
                        // マスの中心からの距離。平方根は順序を変えないので取らない。
                        double cx = System.Math.Floor((x - _originX) / _cellSize);
                        double cy = System.Math.Floor((y - _originY) / _cellSize);
                        double cz = System.Math.Floor((z - _originZ) / _cellSize);

                        double dx = (x - _originX) - (cx + 0.5) * _cellSize;
                        double dy = (y - _originY) - (cy + 0.5) * _cellSize;
                        double dz = (z - _originZ) - (cz + 0.5) * _cellSize;

                        return dx * dx + dy * dy + dz * dz;
                    }

                default:
                    return 0;
            }
        }

        /// <summary>
        /// XYZ のマス番号を1つの64ビット数値に詰め込む。
        ///
        ///   [ Xのマス番号 21bit ][ Yのマス番号 21bit ][ Zのマス番号 21bit ]
        ///
        /// この数値が同じ＝同じマス。辞書の鍵として使う。
        ///
        /// 後でLODの階層を作るときは、この「21ビットずつ並べる」を
        /// 「1ビットずつ交互に混ぜる」に変える。そうすると上位ビットが
        /// 大きいマスを表すようになり、階層が自然にできる。
        /// </summary>
        ulong CellKey(double x, double y, double z)
        {
            long cx = Clamp((long)System.Math.Floor((x - _originX) / _cellSize));
            long cy = Clamp((long)System.Math.Floor((y - _originY) / _cellSize));
            long cz = Clamp((long)System.Math.Floor((z - _originZ) / _cellSize));

            return ((ulong)cx << (BitsPerAxis * 2))
                 | ((ulong)cy << BitsPerAxis)
                 | (ulong)cz;
        }

        static long Clamp(long v) => v < 0 ? 0 : (v > MaxCell ? MaxCell : v);
    }

}
