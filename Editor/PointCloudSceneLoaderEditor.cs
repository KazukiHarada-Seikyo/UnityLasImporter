using UnityEditor;
using UnityEngine;
using Seikyo.PointCloud;

namespace Seikyo.PointCloud.Editor
{

    [CustomEditor(typeof(PointCloudSceneLoader))]
    public class PointCloudSceneLoaderEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            EditorGUILayout.Space();
            if (GUILayout.Button("並べ直す"))
                ((PointCloudSceneLoader)target).Build();
        }
    }

}
