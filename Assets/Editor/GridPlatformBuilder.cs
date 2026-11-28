using System.IO;
using Card.Grid;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Creates the default 5x6 grid platform in the active scene.
/// Menu: Tools > Card > Create 5x6 Grid Platform
/// </summary>
public static class GridPlatformBuilder
{
    private const string BaseFolder = "Assets/Scripts/GridPlatform";
    private const string MaterialFolder = BaseFolder + "/Materials";
    private const string MenuPath = "Tools/Card/Create 5x6 Grid Platform";

    [MenuItem(MenuPath)]
    public static void CreateGridPlatform()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[Card] Exit Play Mode before creating the grid platform.");
            return;
        }

        EnsureFolder("Assets/Scripts");
        EnsureFolder(BaseFolder);
        EnsureFolder(MaterialFolder);

        Material platform = EnsureMaterial("Platform", new Color(0.13f, 0.15f, 0.18f));
        Material cellA = EnsureMaterial("CellA", new Color(0.88f, 0.90f, 0.93f));
        Material cellB = EnsureMaterial("CellB", new Color(0.70f, 0.74f, 0.80f));
        Material line = EnsureMaterial("GridLine", new Color(0.10f, 0.11f, 0.13f));

        GameObject existing = GameObject.Find("GridPlatform");
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        GameObject root = new GameObject("GridPlatform");
        Undo.RegisterCreatedObjectUndo(root, "Create Grid Platform");

        GridBoard board = Undo.AddComponent<GridBoard>(root);
        board.rows = 5;
        board.columns = 6;
        board.cellSize = 1f;
        board.gap = 0.06f;
        board.margin = 0.3f;
        board.platformThickness = 0.2f;
        board.cellThickness = 0.02f;
        board.lineThickness = 0.025f;
        board.platformMaterial = platform;
        board.cellMaterialA = cellA;
        board.cellMaterialB = cellB;
        board.lineMaterial = line;
        board.Rebuild();

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Selection.activeGameObject = root;
        Debug.Log("[Card] Created 5x6 GridPlatform in the active scene.");
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        string name = Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }

    private static Material EnsureMaterial(string name, Color color)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            material = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", color);
        material.SetColor("_Color", color);
        EditorUtility.SetDirty(material);
        return material;
    }
}
