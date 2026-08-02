using UnityEditor;
using UnityEngine;
using Seikyo.PointCloud;

namespace Seikyo.PointCloud.Editor
{

    [CustomEditor(typeof(PointCloudTile))]
    public class PointCloudTileEditor : UnityEditor.Editor
    {
        // 実行中の状態は保存されないので、Inspectorを毎回描き直して見せる。
        public override bool RequiresConstantRepaint() => true;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var tile = (PointCloudTile)target;
            if (tile.asset == null) return;

            Camera cam = Camera.main;
            if (SceneView.lastActiveSceneView != null && SceneView.lastActiveSceneView.camera != null)
                cam = SceneView.lastActiveSceneView.camera;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("いまの状態", EditorStyles.boldLabel);

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.IntField("使用中のLOD", tile.currentLevel);
                EditorGUILayout.IntField("表示中の点数", tile.currentPointCount);
                EditorGUILayout.FloatField("カメラまでの距離", tile.distanceToCamera);
                EditorGUILayout.TextField("判定に使ったカメラ", tile.cameraInUse ?? "-");
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(tile.DescribeLevels(cam), MessageType.None);
        }
    }

}
