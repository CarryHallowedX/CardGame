using System;
using System.Collections.Generic;
using Card.Grid;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Card.Game.Client
{
    /// <summary>
    /// Click-to-select with a right-side semicircular radial menu.
    /// Selection state lives here; rule actions are forwarded to BattleGame.
    /// </summary>
    public sealed class BattleInteraction : MonoBehaviour
    {
        public BattleGame game;
        public GridBoard board;

        private Camera _cam;
        private Canvas _canvas;
        private GameObject _wheelRoot;
        private readonly Dictionary<string, GameObject> _unitViews =
            new Dictionary<string, GameObject>();
        private readonly List<GameObject> _highlights = new List<GameObject>();

        private string _selectedUnitId;
        private Vector2 _selectedScreenPos;
        private bool _targetingMove;
        private bool _targetingAttack;
        private readonly List<CellCoord> _targetCells = new List<CellCoord>();
        private readonly List<string> _targetUnits = new List<string>();

        private static readonly Color MoveGold = new Color(1f, 0.84f, 0.25f, 0.45f);
        private static readonly Color AttackGreen = new Color(0.25f, 0.9f, 0.35f, 0.38f);
        private static readonly Color EnemyRed = new Color(1f, 0.25f, 0.25f, 0.58f);

        private void Awake()
        {
            if (game == null) game = GetComponent<BattleGame>();
            if (board == null) board = FindFirstObjectByType<GridBoard>();
            _cam = Camera.main;

            EnsureEventSystem();
            BuildCanvas();
        }

        private void OnDestroy()
        {
            if (_wheelRoot != null) Destroy(_wheelRoot);
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        private void Update()
        {
            if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return;

            Vector2 screen = Mouse.current.position.ReadValue();
            string hitUnit = RaycastUnit(screen);
            Vector3? worldPoint = ScreenToBoard(screen);
            bool onBoard = worldPoint.HasValue && board != null
                && board.TryGetCellIndex(worldPoint.Value, out _, out _);

            if (_targetingMove || _targetingAttack)
            {
                HandleTargetClick(hitUnit, worldPoint);
                return;
            }

            if (hitUnit != null && IsOwnUnit(hitUnit))
            {
                SelectUnit(hitUnit, screen);
            }
            else if (onBoard || hitUnit == null)
            {
                Deselect();
            }
        }

        /// <summary>Rebind view objects after BattleGame refreshes snapshots.</summary>
        public void RefreshViews(Dictionary<string, GameObject> views)
        {
            _unitViews.Clear();
            foreach (var kv in views) _unitViews[kv.Key] = kv.Value;
            if (_selectedUnitId != null && !_unitViews.ContainsKey(_selectedUnitId))
                Deselect();
        }

        private bool IsOwnUnit(string unitId)
        {
            return game != null && game.IsOwnUnit(unitId);
        }

        private string RaycastUnit(Vector2 screen)
        {
            Vector3? point = ScreenToBoard(screen);
            if (!point.HasValue || board == null || game == null) return null;
            int row, column;
            if (!board.TryGetCellIndex(point.Value, out row, out column)) return null;
            return game.UnitAtCell(column + 1, row + 1);
        }

        private Vector3? ScreenToBoard(Vector2 screen)
        {
            if (_cam == null) return null;
            Ray ray = _cam.ScreenPointToRay(screen);
            Plane plane = new Plane(Vector3.up, Vector3.zero);
            float distance;
            if (!plane.Raycast(ray, out distance)) return null;
            return ray.GetPoint(distance);
        }

        private void SelectUnit(string unitId, Vector2 screen)
        {
            _selectedUnitId = unitId;
            _selectedScreenPos = screen;
            CancelTargeting();
            ShowWheel();
        }

        public void Deselect()
        {
            _selectedUnitId = null;
            CancelTargeting();
            HideWheel();
        }

        private void HandleTargetClick(string hitUnit, Vector3? point)
        {
            if (_targetingMove && point.HasValue && board != null)
            {
                int row, column;
                if (board.TryGetCellIndex(point.Value, out row, out column))
                {
                    var cell = new CellCoord(column + 1, row + 1);
                    for (int i = 0; i < _targetCells.Count; i++)
                    {
                        if (_targetCells[i].X == cell.X && _targetCells[i].Y == cell.Y)
                        {
                            game.TryMove(_selectedUnitId, cell.X, cell.Y);
                            Deselect();
                            return;
                        }
                    }
                }
            }
            else if (_targetingAttack && point.HasValue && board != null)
            {
                int row, column;
                if (board.TryGetCellIndex(point.Value, out row, out column))
                {
                    string cellUnit = hitUnit ?? game.UnitAtCell(column + 1, row + 1);
                    for (int i = 0; i < _targetUnits.Count; i++)
                    {
                        if (_targetUnits[i] == cellUnit)
                        {
                            game.TryAttack(_selectedUnitId, cellUnit);
                            Deselect();
                            return;
                        }
                    }
                }
            }
            Deselect();
        }

        private void CancelTargeting()
        {
            _targetingMove = false;
            _targetingAttack = false;
            _targetCells.Clear();
            _targetUnits.Clear();
            ClearHighlights();
        }

        private void ClearHighlights()
        {
            for (int i = 0; i < _highlights.Count; i++)
                if (_highlights[i] != null) Destroy(_highlights[i]);
            _highlights.Clear();
            if (board != null) board.ClearCellMasks();
        }

        private void HighlightCells(List<CellCoord> cells, Color color)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                Vector3 center = board.GetCellCenter(cells[i].Y - 1, cells[i].X - 1);
                GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                marker.name = "TargetHighlight";
                marker.transform.position = new Vector3(center.x, center.y + 0.02f, center.z);
                marker.transform.localScale = new Vector3(0.8f, 0.01f, 0.8f);
                Collider c = marker.GetComponent<Collider>();
                if (c != null) Destroy(c);
                Renderer r = marker.GetComponent<Renderer>();
                Material mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Unlit/Color"));
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
                else mat.color = color;
                r.material = mat;
                _highlights.Add(marker);
            }
        }

        private void ActionAttack()
        {
            var cells = game.PreviewCells("attack", _selectedUnitId);
            var targets = game.PreviewTargets("attack", _selectedUnitId);
            CancelTargetingKeepFlag(true, false);
            _targetUnits.AddRange(targets);

            if (board != null)
            {
                for (int i = 0; i < cells.Count; i++)
                    board.SetCellMask(cells[i].Y - 1, cells[i].X - 1, AttackGreen);
                // 敌方所在格覆盖成红色，点这些格子即可攻击
                for (int i = 0; i < targets.Count; i++)
                {
                    CellCoord? pos = game.CellOfUnit(targets[i]);
                    if (pos.HasValue)
                        board.SetCellMask(pos.Value.Y - 1, pos.Value.X - 1, EnemyRed);
                }
            }
            HideWheel();
        }

        private void ActionMove()
        {
            var cells = game.PreviewCells("move", _selectedUnitId);
            CancelTargetingKeepFlag(false, true);
            _targetCells.AddRange(cells);
            if (board != null)
                for (int i = 0; i < cells.Count; i++)
                    board.SetCellMask(cells[i].Y - 1, cells[i].X - 1, MoveGold);
            HideWheel();
        }

        private void CancelTargetingKeepFlag(bool attack, bool move)
        {
            _targetCells.Clear();
            _targetUnits.Clear();
            ClearHighlights();
            _targetingAttack = attack;
            _targetingMove = move;
        }

        private void HighlightUnits(List<string> unitIds, Color color)
        {
            for (int i = 0; i < unitIds.Count; i++)
            {
                GameObject go;
                if (!_unitViews.TryGetValue(unitIds[i], out go) || go == null) continue;
                SpriteRenderer sr = go.GetComponent<SpriteRenderer>();
                if (sr == null) continue;
                GameObject marker = new GameObject("UnitHighlight");
                marker.transform.SetParent(go.transform, false);
                marker.transform.localScale = new Vector3(1.15f, 1.15f, 1f);
                SpriteRenderer mr = marker.AddComponent<SpriteRenderer>();
                mr.sprite = sr.sprite;
                mr.color = color;
                mr.sortingOrder = sr.sortingOrder - 1;
                _highlights.Add(marker);
            }
        }

        private void ActionSkill()
        {
            game.TrySkill(_selectedUnitId);
            Deselect();
        }

        private void ActionDefend()
        {
            game.Submit("defend", t => t.Set("unitId", _selectedUnitId));
            Deselect();
        }

        private void ActionAtp()
        {
            game.Submit("atp_boost", t => t.Set("unitId", _selectedUnitId));
            Deselect();
        }

        private void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            GameObject go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        }

        private void BuildCanvas()
        {
            GameObject go = new GameObject("BattleRadialCanvas");
            _canvas = go.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 200;
            go.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            go.AddComponent<GraphicRaycaster>();
        }

        private void ShowWheel()
        {
            HideWheel();
            _wheelRoot = new GameObject("RadialWheel");
            _wheelRoot.transform.SetParent(_canvas.transform, false);

            // 半透明底图：右侧半圆
            GameObject disc = new GameObject("WheelDisc");
            disc.transform.SetParent(_wheelRoot.transform, false);
            Image discImage = disc.AddComponent<Image>();
            discImage.sprite = MakeSemicircleSprite(128, new Color(0.08f, 0.12f, 0.18f, 0.72f));
            discImage.type = Image.Type.Simple;
            RectTransform discRect = discImage.rectTransform;
            discRect.sizeDelta = new Vector2(220, 220);
            discRect.position = _selectedScreenPos + new Vector2(118, 0);

            string[] labels = { "攻击", "移动", "技能", "防御", "ATP提升" };
            Action[] actions = { ActionAttack, ActionMove, ActionSkill, ActionDefend, ActionAtp };
            float[] angles = { 60f, 30f, 0f, -30f, -60f };

            for (int i = 0; i < labels.Length; i++)
            {
                CreateWheelButton(labels[i], actions[i], angles[i], discRect.position);
            }
        }

        private void CreateWheelButton(string label, Action action, float angle, Vector2 center)
        {
            GameObject buttonObject = new GameObject("Wheel_" + label);
            buttonObject.transform.SetParent(_wheelRoot.transform, false);
            Image image = buttonObject.AddComponent<Image>();
            image.color = new Color(0.18f, 0.27f, 0.4f, 0.92f);
            Button button = buttonObject.AddComponent<Button>();
            button.onClick.AddListener(() => action());

            RectTransform rect = image.rectTransform;
            rect.sizeDelta = new Vector2(84, 34);
            float rad = angle * Mathf.Deg2Rad;
            rect.position = center + new Vector2(Mathf.Cos(rad) * 62f, Mathf.Sin(rad) * 62f);

            GameObject textObject = new GameObject("Label");
            textObject.transform.SetParent(buttonObject.transform, false);
            Text text = textObject.AddComponent<Text>();
            text.text = label;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 15;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            RectTransform textRect = text.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;
        }

        private static Sprite MakeSemicircleSprite(int size, Color color)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[size * size];
            float radius = size * 0.48f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - size * 0.5f;
                    float dy = y - size * 0.5f;
                    bool inside = dx >= -0.5f && dx * dx + dy * dy <= radius * radius;
                    pixels[y * size + x] = inside ? color : Color.clear;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private void HideWheel()
        {
            if (_wheelRoot != null) Destroy(_wheelRoot);
            _wheelRoot = null;
        }
    }
}
