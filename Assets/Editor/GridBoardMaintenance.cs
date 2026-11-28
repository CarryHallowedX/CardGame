using Card.Grid;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Card.Editor
{
    /// <summary>
    /// 清理编辑期重建遗留的孤立 Platform/Cells/GridLines，并原位重建棋盘。
    /// 保留原来的 GridPlatform 对象，避免 GameSystem 的引用失效。
    /// </summary>
    public static class GridBoardMaintenance
    {
        [MenuItem("Tools/Card/Cleanup Grid Board")]
        public static void Cleanup()
        {
            Scene scene = SceneManager.GetActiveScene();
            GameObject[] roots = scene.GetRootGameObjects();

            GameObject boardRoot = null;
            foreach (GameObject go in roots)
            {
                if (go.name == "GridPlatform" && boardRoot == null)
                {
                    boardRoot = go;
                    continue;
                }
                bool orphan = go.name == "Platform" || go.name == "Cells"
                    || go.name == "GridLines" || go.name == "GridPlatform";
                if (orphan) Object.DestroyImmediate(go);
            }

            if (boardRoot == null)
            {
                Debug.LogWarning("[GridBoardMaintenance] No GridPlatform root found.");
                return;
            }

            // 清掉棋盘对象里所有旧的子节点，随后一次性重建
            var children = new System.Collections.Generic.List<GameObject>();
            foreach (Transform child in boardRoot.transform) children.Add(child.gameObject);
            for (int i = children.Count - 1; i >= 0; i--)
                Object.DestroyImmediate(children[i]);

            GridBoard board = boardRoot.GetComponent<GridBoard>();
            if (board != null) board.Rebuild();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveOpenScenes();
            Debug.Log("[GridBoardMaintenance] Grid board cleaned and rebuilt.");
        }
    }
}
