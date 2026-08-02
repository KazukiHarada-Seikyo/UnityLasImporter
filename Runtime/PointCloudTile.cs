using UnityEngine;
using UnityEngine.Rendering;

namespace Seikyo.PointCloud
{

    /// <summary>
    /// 点群タイルを1枚表示し、カメラからの距離でLODを切り替える。
    ///
    /// 判定は「そのカメラが描き始める直前」に行う。
    /// シーンビューとゲームビューのように複数のカメラがあるとき、
    /// それぞれに正しい段階を選ぶにはこの形でないといけない。
    ///
    /// 切り替えの基準は「画面上で点の間隔が何ピクセルに見えるか」。
    /// 1ピクセルを下回るほど細かくしても画面には出ないので、そこが切り替え点になる。
    ///
    /// 距離 d、マス目 s のとき、画面上の間隔（ピクセル）は
    ///     s / d × 画面の高さ / (2 × tan(画角/2))
    ///
    /// 必要な細かさは距離に反比例するだけなので、
    /// 遠景をいくら広げても点数はあまり増えない。
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class PointCloudTile : MonoBehaviour
    {
        // ===== 設定（保存される） ==============================================

        [Tooltip("表示する点群アセット")]
        public PointCloudAsset asset;

        [Tooltip("点の間隔がこのピクセル数を下回ったら粗いLODに落とす")]
        [Range(0.5f, 8f)]
        public float targetPixelSpacing = 1.5f;

        [Tooltip("常にこの段階を使う。-1 なら距離で自動")]
        public int forceLevel = -1;

        // ===== 実行中の状態（保存されない） ====================================
        //
        // 毎フレーム書き換わる値を public のまま持つと、Unity が保存対象として
        // 扱ってしまい、何もしていないのにシーンが「未保存」になり続ける。
        // NonSerialized にして、表示は Editor 側で行う。

        [System.NonSerialized] public int currentLevel = -1;
        [System.NonSerialized] public int currentPointCount;
        [System.NonSerialized] public float distanceToCamera;
        [System.NonSerialized] public string cameraInUse;

        MeshFilter _filter;
        MeshRenderer _renderer;

        void OnEnable()
        {
            _filter = GetComponent<MeshFilter>();
            _renderer = GetComponent<MeshRenderer>();

            currentLevel = -1;

            // URP / HDRP などのパイプライン用
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;

            // 旧来のパイプライン用。どちらか一方しか呼ばれない。
            Camera.onPreCull -= Evaluate;
            Camera.onPreCull += Evaluate;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            Camera.onPreCull -= Evaluate;
        }

        void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam) => Evaluate(cam);

        /// <summary>
        /// このカメラ向けに段階を選び、Meshを差し替える。
        /// 描画の直前に呼ばれるので、ここで差し替えればそのカメラには反映される。
        /// </summary>
        void Evaluate(Camera cam)
        {
            if (this == null || cam == null) return;
            if (asset == null || asset.levels == null || asset.levels.Length == 0) return;
            if (_filter == null) return;

            // プレビュー用やリフレクション用のカメラは無視する。
            // 一瞬だけ現れて消えるので、判定に混ざると表示が暴れる。
            if (cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection) return;

            cameraInUse = cam.cameraType == CameraType.SceneView ? "SceneView" : cam.name;

            // ===== 距離を測る ==========================================
            Mesh m = _filter.sharedMesh != null
                ? _filter.sharedMesh
                : asset.levels[asset.levels.Length - 1];

            Bounds b = m != null
                ? new Bounds(transform.position + m.bounds.center, m.bounds.size)
                : new Bounds(transform.position, Vector3.one);

            Vector3 camPos = cam.transform.position;

            // タイルの一番近いところまでの距離。中心ではなく境界で測る。
            // 大きなタイルの上にいるとき、中心までの距離だと遠すぎる判定になる。
            distanceToCamera = Mathf.Max(0.01f, Vector3.Distance(camPos, b.ClosestPoint(camPos)));

            // ===== 段階を選ぶ ==========================================
            int level;

            if (forceLevel >= 0)
            {
                level = Mathf.Clamp(forceLevel, 0, asset.levels.Length - 1);
            }
            else
            {
                float pixelsPerMeter = PixelsPerMeterAt1m(cam);
                level = asset.cellSizes.Length - 1;

                // 一番細かい段階から順に見て、目標ピクセル数を満たす最初の段階を使う
                for (int i = 0; i < asset.cellSizes.Length; i++)
                {
                    if (asset.cellSizes[i] / distanceToCamera * pixelsPerMeter >= targetPixelSpacing)
                    {
                        level = i;
                        break;
                    }
                }
            }

            if (level == currentLevel) return;

            currentLevel = level;
            _filter.sharedMesh = asset.levels[level];
            currentPointCount = asset.levelPointCounts[level];
        }

        public static float PixelsPerMeterAt1m(Camera cam) =>
            cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));

        /// <summary>このタイルの中心を、指定した基準点からの相対位置に置く。</summary>
        public void PlaceRelativeTo(double originX, double originY, double originZ)
        {
            if (asset == null) return;

            float dx = (float)(asset.anchorX - originX);
            float dy = (float)(asset.anchorY - originY);
            float dz = (float)(asset.anchorZ - originZ);

            // 頂点と同じ軸の入れ替えを、タイルの位置にも適用する
            transform.localPosition = asset.axisSwapped
                ? new Vector3(dy, dz, dx)
                : new Vector3(dx, dz, dy);
        }

        /// <summary>各段階が、いまの距離で何ピクセル間隔に見えるか。</summary>
        public string DescribeLevels(Camera cam)
        {
            if (asset == null || asset.cellSizes == null) return "アセットがありません";
            if (cam == null) return "カメラが見つかりません";

            float pixelsPerMeter = PixelsPerMeterAt1m(cam);
            float d = Mathf.Max(0.01f, distanceToCamera);

            var sb = new System.Text.StringBuilder();

            for (int i = 0; i < asset.cellSizes.Length; i++)
            {
                float px = asset.cellSizes[i] / d * pixelsPerMeter;
                float switchDistance = asset.cellSizes[i] / targetPixelSpacing * pixelsPerMeter;
                string mark = i == currentLevel ? "  ←" : "";

                sb.AppendLine($"LOD{i}  {asset.cellSizes[i]} m  {asset.levelPointCounts[i]:N0} 点" +
                              $"   {switchDistance:F0} m 以内で使用   いま {px:F2} px{mark}");
            }

            return sb.ToString();
        }
    }

}
