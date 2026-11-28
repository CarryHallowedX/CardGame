using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Generates a solid blue-gray 3:2 sprite and creates the block_test prefab.
/// Menu: Tools > Card > Create block_test Prefab
/// </summary>
public static class ColorBlockPrefabBuilder
{
    private const string TextureFolder = "Assets/Art/Props";
    private const string SpritePath = TextureFolder + "/BlueGrayBlock.png";
    private const string PrefabFolder = "Assets/Prefabs";
    private const string PrefabPath = PrefabFolder + "/block_test.prefab";
    private const string MenuPath = "Tools/Card/Create block_test Prefab";

    private static readonly Color BlockColor = new Color(0.36f, 0.43f, 0.50f, 1f);

    [MenuItem(MenuPath)]
    public static void Create()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[Card] Exit Play Mode before creating the block prefab.");
            return;
        }

        EnsureFolder(TextureFolder);
        EnsureFolder(PrefabFolder);
        if (!File.Exists(Path.GetFullPath(SpritePath))) GenerateBlockTexture();
        ConfigureSpriteImporter();

        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
        if (sprite == null)
        {
            Debug.LogError("[Card] Import failed: no Sprite asset at " + SpritePath);
            return;
        }

        GameObject existing = GameObject.Find("block_test");
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        GameObject go = new GameObject("block_test");
        Undo.RegisterCreatedObjectUndo(go, "Create block_test");
        go.transform.localScale = new Vector3(0.15f, 0.15f, 1f);

        float height = sprite.bounds.size.y * go.transform.localScale.y;
        go.transform.position = new Vector3(0.5f, height * 0.5f + 0.01f, 0f);

        SpriteRenderer renderer = Undo.AddComponent<SpriteRenderer>(go);
        renderer.sprite = sprite;
        renderer.color = Color.white;
        renderer.sortingOrder = 10;

        BoxCollider2D collider = Undo.AddComponent<BoxCollider2D>(go);
        collider.size = new Vector2(
            sprite.bounds.size.x * 0.9f,
            sprite.bounds.size.y * 0.9f);

        PrefabUtility.SaveAsPrefabAssetAndConnect(go, PrefabPath, InteractionMode.UserAction);

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Selection.activeGameObject = go;
        Debug.Log("[Card] Created prefab " + PrefabPath + " with 3:2 sprite.");
    }

    private static void GenerateBlockTexture()
    {
        const int width = 600;
        const int height = 400; // 3:2
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
        var pixels = new Color[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = BlockColor;
        texture.SetPixels(pixels);
        texture.Apply();
        File.WriteAllBytes(Path.GetFullPath(SpritePath), texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(SpritePath, ImportAssetOptions.ForceUpdate);
    }

    private static void ConfigureSpriteImporter()
    {
        TextureImporter importer = AssetImporter.GetAtPath(SpritePath) as TextureImporter;
        if (importer == null) return;

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 100f;
        importer.alphaIsTransparency = false;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Point;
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
