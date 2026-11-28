using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Card.Grid
{
    /// <summary>
    /// A flat platform with a configurable rows x columns grid drawn on top.
    /// Default layout is 5 rows x 6 columns. Cell (0,0) is at the top-left when
    /// looking down from +Y with +Z pointing away from the camera.
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("Card/Grid Board")]
    public class GridBoard : MonoBehaviour
    {
        [Header("Layout")]
        [Min(1)] public int rows = 5;
        [Min(1)] public int columns = 6;
        [Min(0.1f)] public float cellSize = 1f;
        [Min(0f)] public float gap = 0.06f;
        [Min(0f)] public float margin = 0.3f;
        [Min(0.01f)] public float platformThickness = 0.2f;
        [Min(0.001f)] public float cellThickness = 0.02f;
        [Min(0.001f)] public float lineThickness = 0.025f;

        [Header("Materials")]
        public Material platformMaterial;
        public Material cellMaterialA;
        public Material cellMaterialB;
        public Material lineMaterial;

        private bool _rebuilding;
        private Material _fallbackPlatform;
        private Material _fallbackCellA;
        private Material _fallbackCellB;
        private Material _fallbackLine;
        private GameObject[] _cellMasks;
        private Material[] _cellMaskMaterials;
        private Material _cellBorderMaterial;

        private void OnEnable()
        {
#if UNITY_EDITOR
            // 编辑期（含 [ExecuteAlways] 的场景反序列化）不允许在这里立即销毁对象。
            if (!Application.isPlaying)
            {
                ScheduleRebuild();
                return;
            }
#endif
            Rebuild();
        }

        private void OnValidate()
        {
            rows = Mathf.Max(1, rows);
            columns = Mathf.Max(1, columns);
            cellSize = Mathf.Max(0.1f, cellSize);
            gap = Mathf.Max(0f, gap);
            margin = Mathf.Max(0f, margin);
            platformThickness = Mathf.Max(0.01f, platformThickness);
            cellThickness = Mathf.Max(0.001f, cellThickness);
            lineThickness = Mathf.Max(0.001f, lineThickness);
#if UNITY_EDITOR
            // OnValidate 属于 Unity 禁止 DestroyImmediate 的回调之一。
            // 延迟到下一帧的安全时机再重建，避免中断并产生半重建的棋盘。
            if (!Application.isPlaying)
            {
                ScheduleRebuild();
                return;
            }
#endif
            Rebuild();
        }

#if UNITY_EDITOR
        private void ScheduleRebuild()
        {
            EditorApplication.delayCall -= RebuildDelayed;
            EditorApplication.delayCall += RebuildDelayed;
        }

        private void RebuildDelayed()
        {
            // 组件可能已在延迟期间被销毁。
            if (this != null) Rebuild();
        }
#endif

        [ContextMenu("Rebuild Grid Board")]
        public void Rebuild()
        {
            if (_rebuilding) return;
            _rebuilding = true;
            try
            {
                ClearChildren();
                BuildPlatform();
                BuildCells();
                BuildLines();
            }
            finally
            {
                _rebuilding = false;
            }
        }

        /// <summary>World-space center of a cell.</summary>
        public Vector3 GetCellCenter(int row, int column)
        {
            Vector3 local = new Vector3(
                (column - (columns - 1) * 0.5f) * cellSize,
                cellThickness,
                (row - (rows - 1) * 0.5f) * cellSize);
            return transform.TransformPoint(local);
        }

        /// <summary>Resolve a world-space point to a grid cell index.</summary>
        public bool TryGetCellIndex(Vector3 worldPoint, out int row, out int column)
        {
            Vector3 local = transform.InverseTransformPoint(worldPoint);
            column = Mathf.FloorToInt(local.x / cellSize + columns * 0.5f);
            row = Mathf.FloorToInt(local.z / cellSize + rows * 0.5f);
            return row >= 0 && row < rows && column >= 0 && column < columns;
        }

        private void ClearChildren()
        {
            var children = new List<GameObject>();
            foreach (Transform child in transform) children.Add(child.gameObject);
            for (int i = children.Count - 1; i >= 0; i--)
            {
                if (Application.isPlaying) Destroy(children[i]);
                else DestroyImmediate(children[i]);
            }

            if (_cellMaskMaterials != null)
            {
                for (int i = 0; i < _cellMaskMaterials.Length; i++)
                {
                    if (_cellMaskMaterials[i] == null) continue;
                    if (Application.isPlaying) Destroy(_cellMaskMaterials[i]);
                    else DestroyImmediate(_cellMaskMaterials[i]);
                }
            }
            if (_cellBorderMaterial != null)
            {
                if (Application.isPlaying) Destroy(_cellBorderMaterial);
                else DestroyImmediate(_cellBorderMaterial);
            }
            _cellMasks = null;
            _cellMaskMaterials = null;
            _cellBorderMaterial = null;
        }

        /// <summary>显示指定格子的遮罩；颜色 alpha 控制透明度。</summary>
        public void SetCellMask(int row, int column, Color color)
        {
            if (_cellMasks == null || row < 0 || row >= rows || column < 0 || column >= columns)
                return;
            int index = row * columns + column;
            GameObject mask = _cellMasks[index];
            if (mask == null) return;
            mask.SetActive(true);
            SetMaterialColor(_cellMaskMaterials[index], color);
        }

        /// <summary>隐藏所有格子遮罩，保留边框。</summary>
        public void ClearCellMasks()
        {
            if (_cellMasks == null) return;
            for (int i = 0; i < _cellMasks.Length; i++)
                if (_cellMasks[i] != null) _cellMasks[i].SetActive(false);
        }

        private void BuildPlatform()
        {
            float width = columns * cellSize + margin * 2f;
            float depth = rows * cellSize + margin * 2f;
            CreateBlock(
                transform, "Platform",
                new Vector3(0f, -platformThickness * 0.5f, 0f),
                new Vector3(width, platformThickness, depth),
                Resolve(platformMaterial, ref _fallbackPlatform, new Color(0.13f, 0.15f, 0.18f)),
                true);
        }

        private void BuildCells()
        {
            var root = new GameObject("Cells");
            root.transform.SetParent(transform, false);
            float side = Mathf.Max(0.05f, cellSize - gap);
            _cellMasks = new GameObject[rows * columns];
            _cellMaskMaterials = new Material[rows * columns];
            _cellBorderMaterial = CreateFlatMaterial(new Color(0.06f, 0.07f, 0.09f, 1f), false);
            float borderY = cellThickness + lineThickness + 0.006f;
            float maskY = borderY + 0.004f;

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    Vector3 pos = new Vector3(
                        (c - (columns - 1) * 0.5f) * cellSize,
                        cellThickness * 0.5f,
                        (r - (rows - 1) * 0.5f) * cellSize);
                    Material mat = (r + c) % 2 == 0
                        ? Resolve(cellMaterialA, ref _fallbackCellA, new Color(0.88f, 0.90f, 0.93f))
                        : Resolve(cellMaterialB, ref _fallbackCellB, new Color(0.70f, 0.74f, 0.80f));
                    CreateBlock(root.transform, $"Cell_{r}_{c}", pos,
                        new Vector3(side, cellThickness, side), mat, true);

                    // 每格独立边框：四条细边，其次序不影响点击（无碰撞体）。
                    float half = side * 0.5f;
                    float bar = Mathf.Min(0.035f, side * 0.08f);
                    Vector3 borderPos = new Vector3(pos.x, borderY, pos.z);
                    CreateBlock(root.transform, $"Border_{r}_{c}_N",
                        borderPos + new Vector3(0f, 0f, half),
                        new Vector3(side, 0.01f, bar), _cellBorderMaterial, false);
                    CreateBlock(root.transform, $"Border_{r}_{c}_S",
                        borderPos + new Vector3(0f, 0f, -half),
                        new Vector3(side, 0.01f, bar), _cellBorderMaterial, false);
                    CreateBlock(root.transform, $"Border_{r}_{c}_E",
                        borderPos + new Vector3(half, 0f, 0f),
                        new Vector3(bar, 0.01f, side), _cellBorderMaterial, false);
                    CreateBlock(root.transform, $"Border_{r}_{c}_W",
                        borderPos + new Vector3(-half, 0f, 0f),
                        new Vector3(bar, 0.01f, side), _cellBorderMaterial, false);

                    int index = r * columns + c;
                    GameObject mask = CreateBlock(root.transform, $"Mask_{r}_{c}",
                        new Vector3(pos.x, maskY, pos.z),
                        new Vector3(side * 0.94f, 0.008f, side * 0.94f),
                        CreateFlatMaterial(new Color(1f, 1f, 1f, 0f), true), false);
                    mask.SetActive(false);
                    _cellMasks[index] = mask;
                    _cellMaskMaterials[index] = mask.GetComponent<Renderer>().sharedMaterial;
                }
            }
        }

        private void BuildLines()
        {
            var root = new GameObject("GridLines");
            root.transform.SetParent(transform, false);
            Material mat = Resolve(lineMaterial, ref _fallbackLine, new Color(0.10f, 0.11f, 0.13f));
            float width = columns * cellSize;
            float depth = rows * cellSize;
            float y = cellThickness + lineThickness * 0.5f + 0.002f;

            for (int c = 0; c <= columns; c++)
            {
                float x = (c - columns * 0.5f) * cellSize;
                CreateBlock(root.transform, $"VLine_{c}", new Vector3(x, y, 0f),
                    new Vector3(lineThickness, lineThickness, depth), mat, false);
            }

            for (int r = 0; r <= rows; r++)
            {
                float z = (r - rows * 0.5f) * cellSize;
                CreateBlock(root.transform, $"HLine_{r}", new Vector3(0f, y, z),
                    new Vector3(width, lineThickness, lineThickness), mat, false);
            }
        }

        private static GameObject CreateBlock(Transform parent, string name, Vector3 localPosition,
            Vector3 localScale, Material material, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localScale = localScale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null && material != null) renderer.sharedMaterial = material;

            if (!keepCollider)
            {
                Collider collider = go.GetComponent<Collider>();
                // 只禁用，不在 OnValidate 里 DestroyImmediate，否则重建会中断
                if (collider != null) collider.enabled = false;
            }
            return go;
        }

        private static Material CreateFlatMaterial(Color color, bool transparent)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            var mat = new Material(shader) { name = transparent ? "Cell Mask" : "Cell Border" };
            SetMaterialColor(mat, color);
            if (transparent)
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            return mat;
        }

        private static void SetMaterialColor(Material mat, Color color)
        {
            if (mat == null) return;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            else mat.color = color;
        }

        private static Material Resolve(Material assigned, ref Material fallback, Color color)
        {
            if (assigned != null) return assigned;
            if (fallback == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                fallback = new Material(shader) { name = "GridBoard Fallback" };
                fallback.SetColor("_BaseColor", color);
                fallback.SetColor("_Color", color);
            }
            return fallback;
        }
    }
}
