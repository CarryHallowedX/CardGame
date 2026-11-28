using Card.Game.Client;
using Card.Grid;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Creates the game system root and wires it to the existing grid + prefabs.
/// Menu: Tools > Card > Create Game System Root
/// </summary>
public static class GameSystemBuilder
{
    private const string MenuPath = "Tools/Card/Create Game System Root";

    [MenuItem(MenuPath)]
    public static void Create()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[Card] Exit Play Mode before creating the game system.");
            return;
        }

        GameObject existing = GameObject.Find("GameSystem");
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        GameObject root = new GameObject("GameSystem");
        Undo.RegisterCreatedObjectUndo(root, "Create Game System");
        BattleGame game = Undo.AddComponent<BattleGame>(root);

        GameObject platform = GameObject.Find("GridPlatform");
        if (platform != null) game.board = platform.GetComponent<GridBoard>();
        game.heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/char_test.prefab");
        game.soldierPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/block_test.prefab");

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Selection.activeGameObject = root;
        Debug.Log("[Card] Created GameSystem root backed by Lua battle rules.");
    }
}
