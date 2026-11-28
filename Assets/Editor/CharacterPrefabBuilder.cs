using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Imports the adventurer PNG as a Sprite and creates the char_test prefab.
/// Menu: Tools > Card > Create char_test Prefab
/// </summary>
public static class CharacterPrefabBuilder
{
    private const string PrefabFolder = "Assets/Prefabs";
    private const string PrefabPath = PrefabFolder + "/char_test.prefab";
    private const string SpritePath = "Assets/Art/Characters/qwen21_adventurer_rpg_alpha_00004_.png";
    private const string MenuPath = "Tools/Card/Create char_test Prefab";

    [MenuItem(MenuPath)]
    public static void Create()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[Card] Exit Play Mode before creating the prefab.");
            return;
        }

        if (!File.Exists(Path.GetFullPath(SpritePath)))
        {
            Debug.LogError("[Card] Sprite not found: " + SpritePath);
            return;
        }

        EnsureFolder(PrefabFolder);
        ConfigureSpriteImporter();

        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
        if (sprite == null)
        {
            Debug.LogError("[Card] Import failed: no Sprite asset at " + SpritePath);
            return;
        }

        GameObject existing = GameObject.Find("char_test");
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        GameObject go = new GameObject("char_test");
        Undo.RegisterCreatedObjectUndo(go, "Create char_test");
        go.transform.localScale = new Vector3(0.12f, 0.12f, 1f);

        float height = sprite.bounds.size.y * go.transform.localScale.y;
        go.transform.position = new Vector3(-0.5f, height * 0.5f + 0.01f, 0f);

        SpriteRenderer renderer = Undo.AddComponent<SpriteRenderer>(go);
        renderer.sprite = sprite;
        renderer.color = Color.white;
        renderer.sortingOrder = 10;

        BoxCollider2D collider = Undo.AddComponent<BoxCollider2D>(go);
        collider.size = new Vector2(
            sprite.bounds.size.x * 0.85f,
            sprite.bounds.size.y * 0.85f);

        PrefabUtility.SaveAsPrefabAssetAndConnect(go, PrefabPath, InteractionMode.UserAction);

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Selection.activeGameObject = go;
        Debug.Log("[Card] Created prefab " + PrefabPath);
    }

    private static void ConfigureSpriteImporter()
    {
        TextureImporter importer = AssetImporter.GetAtPath(SpritePath) as TextureImporter;
        if (importer == null) return;

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 100f;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Bilinear;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.sRGBTexture = true;
        importer.SaveAndReimport();
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        string name = Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}
