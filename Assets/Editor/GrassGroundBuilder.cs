using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Generates a simple procedural grass texture and places a ground plane
/// underneath the grid platform. Menu: Tools > Card > Create Grass Ground
/// </summary>
public static class GrassGroundBuilder
{
    private const string Folder = "Assets/Art/Ground";
    private const string TexturePath = Folder + "/Grass.png";
    private const string MaterialPath = Folder + "/Grass.mat";
    private const string MenuPath = "Tools/Card/Create Grass Ground";

    [MenuItem(MenuPath)]
    public static void CreateGrassGround()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[Card] Exit Play Mode before creating the grass ground.");
            return;
        }

        EnsureFolder("Assets/Art");
        EnsureFolder(Folder);

        Texture2D texture = EnsureTexture();
        Material material = EnsureMaterial(texture);

        GameObject existing = GameObject.Find("GrassGround");
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        GameObject plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
        plane.name = "GrassGround";
        Undo.RegisterCreatedObjectUndo(plane, "Create Grass Ground");
        plane.transform.position = new Vector3(0f, -0.25f, 0f);
        plane.transform.localScale = new Vector3(3f, 1f, 3f); // 10m plane -> 30m x 30m

        Renderer renderer = plane.GetComponent<Renderer>();
        if (renderer != null) renderer.sharedMaterial = material;

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Selection.activeGameObject = plane;
        Debug.Log("[Card] Created grass ground under the platform.");
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        string name = Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }

    private static Texture2D EnsureTexture()
    {
        if (!File.Exists(Path.GetFullPath(TexturePath))) GenerateGrassTexture();

        TextureImporter importer = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Bilinear;
            importer.anisoLevel = 4;
            importer.maxTextureSize = 1024;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
    }

    private static void GenerateGrassTexture()
    {
        const int size = 512;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
        var pixels = new Color[size * size];

        Color dark = new Color(0.16f, 0.29f, 0.09f);
        Color light = new Color(0.42f, 0.62f, 0.22f);
        Color tuft = new Color(0.56f, 0.72f, 0.29f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float broad = Mathf.PerlinNoise(x * 0.018f, y * 0.018f);
                float fine = Mathf.PerlinNoise(x * 0.12f + 37.1f, y * 0.12f + 91.7f);
                float n = broad * 0.65f + fine * 0.35f;
                Color c = Color.Lerp(dark, light, n);

                float speck = Mathf.PerlinNoise(x * 0.35f + 200f, y * 0.35f + 200f);
                if (speck > 0.72f)
                    c = Color.Lerp(c, tuft, (speck - 0.72f) * 2.5f);

                pixels[y * size + x] = c;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply();
        File.WriteAllBytes(Path.GetFullPath(TexturePath), texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceUpdate);
    }

    private static Material EnsureMaterial(Texture2D texture)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            material = new Material(shader) { name = "Grass" };
            AssetDatabase.CreateAsset(material, MaterialPath);
        }

        material.SetTexture("_BaseMap", texture);
        material.SetTexture("_MainTex", texture);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", 0f);
        material.SetTextureScale("_BaseMap", new Vector2(8f, 8f));
        material.SetTextureScale("_MainTex", new Vector2(8f, 8f));
        EditorUtility.SetDirty(material);
        return material;
    }
}
