using System;
using System.Collections.Generic;
using Card.Grid;
using UnityEngine;
using UnityEngine.UI;
using XLua;

namespace Card.Game.Client
{
    /// <summary>
    /// Unity-side adapter. All battle rules live in Assets/Scripts/Lua/battle;
    /// this class renders Lua snapshots, forwards commands and drives enemy AI.
    /// </summary>
    public sealed class BattleGame : MonoBehaviour
    {
        public GridBoard board;
        public GameObject heroPrefab;
        public GameObject soldierPrefab;
        public Team viewer = Team.Blue;

        private LuaBattleBridge _bridge;
        private LuaBattleSession _session;
        private LuaSnapshot _snapshot;
        private readonly Dictionary<string, GameObject> _views =
            new Dictionary<string, GameObject>();
        private readonly Dictionary<string, GameObject> _hpLabels =
            new Dictionary<string, GameObject>();
        private Canvas _hudCanvas;
        private BattleInteraction _interaction;
        private string _lastMessage = "Ready";
        private Team _lastTurnTeam = Team.Blue;
        private int _lastRound;
        private Texture2D _manaBallTexture;

        private void Awake()
        {
            if (board == null) board = FindFirstObjectByType<GridBoard>();
            EnsureHudCanvas();
            _bridge = new LuaBattleBridge();
            _session = _bridge.CreateSession();
            Refresh();
        }

        private void Start()
        {
            _interaction = gameObject.GetComponent<BattleInteraction>();
            if (_interaction == null) _interaction = gameObject.AddComponent<BattleInteraction>();
            _interaction.game = this;
            _interaction.board = board;
            _interaction.RefreshViews(_views);
        }

        private void OnDestroy()
        {
            ClearViews();
            if (_hudCanvas != null) Destroy(_hudCanvas.gameObject);
            if (_manaBallTexture != null) Destroy(_manaBallTexture);
            if (_bridge != null) _bridge.Dispose();
        }

        private void EnsureHudCanvas()
        {
            if (_hudCanvas != null) return;
            GameObject go = new GameObject("BattleHudCanvas");
            _hudCanvas = go.AddComponent<Canvas>();
            _hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _hudCanvas.sortingOrder = 150;
            go.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            go.AddComponent<GraphicRaycaster>();
        }

        private void LateUpdate()
        {
            if (Camera.main == null) return;
            foreach (var kv in _hpLabels)
            {
                GameObject view;
                if (!_views.TryGetValue(kv.Key, out view) || view == null) continue;
                Vector3 world = view.transform.position + Vector3.up * 1.15f;
                Vector3 screen = Camera.main.WorldToScreenPoint(world);
                RectTransform rect = kv.Value.GetComponent<RectTransform>();
                rect.position = new Vector2(screen.x, screen.y);
                kv.Value.SetActive(screen.z > 0f);
            }
        }

        public bool IsOwnUnit(string unitId)
        {
            if (_snapshot == null) return false;
            for (int i = 0; i < _snapshot.Units.Count; i++)
                if (_snapshot.Units[i].UnitId == unitId)
                    return _snapshot.Units[i].Team == viewer;
            return false;
        }

        /// <summary>规则坐标 (x=1..6, y=1..5) 上的存活单位。</summary>
        public string UnitAtCell(int x, int y)
        {
            if (_snapshot == null) return null;
            for (int i = 0; i < _snapshot.Units.Count; i++)
            {
                LuaUnitView u = _snapshot.Units[i];
                if (u.Hp > 0 && u.Pos.X == x && u.Pos.Y == y) return u.UnitId;
            }
            return null;
        }

        public void Refresh()
        {
            if (_session == null) return;
            _snapshot = _session.GetSnapshot(viewer);
            bool turnChanged = _snapshot.TurnTeam != _lastTurnTeam || _snapshot.Round != _lastRound;
            _lastTurnTeam = _snapshot.TurnTeam;
            _lastRound = _snapshot.Round;

            ClearViews();
            for (int i = 0; i < _snapshot.Units.Count; i++)
                CreateView(_snapshot.Units[i]);
            if (_interaction != null)
            {
                _interaction.RefreshViews(_views);
                // 回合切换后清理上一回合的选中/高亮/轮盘，避免残留状态挡住操作。
                if (turnChanged) _interaction.Deselect();
            }
        }

        private void ClearViews()
        {
            foreach (var kv in _views)
                if (kv.Value != null) Destroy(kv.Value);
            _views.Clear();
            foreach (var kv in _hpLabels)
                if (kv.Value != null) Destroy(kv.Value);
            _hpLabels.Clear();
        }

        private void CreateView(LuaUnitView u)
        {
            if (u.Hp <= 0) return;
            GameObject prefab = u.IsHero ? heroPrefab : soldierPrefab;
            if (prefab == null || board == null) return;

            GameObject go = Instantiate(prefab);
            float prefabY = go.transform.position.y;
            Vector3 cell = board.GetCellCenter(u.Pos.Y - 1, u.Pos.X - 1);
            go.transform.position = new Vector3(cell.x, prefabY, cell.z);
            go.name = u.UnitId + "_" + u.Name;

            SpriteRenderer sr = go.GetComponent<SpriteRenderer>();
            if (sr != null)
                sr.color = u.Team == Team.Blue
                    ? new Color(0.82f, 0.90f, 1f)
                    : new Color(1f, 0.82f, 0.82f);

            _views[u.UnitId] = go;
            CreateHpLabel(u);
        }

        private void CreateHpLabel(LuaUnitView u)
        {
            if (_hudCanvas == null) return;
            GameObject go = new GameObject("HP_" + u.UnitId);
            go.transform.SetParent(_hudCanvas.transform, false);
            Image bg = go.AddComponent<Image>();
            bg.color = new Color(0.07f, 0.09f, 0.13f, 0.85f);
            RectTransform rect = bg.rectTransform;
            rect.sizeDelta = new Vector2(84f, 26f);

            GameObject textObject = new GameObject("Text");
            textObject.transform.SetParent(go.transform, false);
            Text text = textObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 16;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = u.Team == Team.Blue
                ? new Color(0.78f, 0.92f, 1f)
                : new Color(1f, 0.78f, 0.78f);
            text.text = u.Hp + "/" + u.MaxHp;
            RectTransform textRect = text.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            _hpLabels[u.UnitId] = go;
        }

        public LuaCommandResult Submit(string kind, Action<LuaTable> fill)
        {
            string commandId = Guid.NewGuid().ToString("N");
            int version = _snapshot == null ? 0 : _snapshot.Version;
            LuaCommandResult result = _session.Execute(commandId, viewer, version, kind, fill);
            _lastMessage = result.Success
                ? "OK v" + result.Version + " / " + result.Events.Count + " events"
                : "REJECT: " + result.Error;
            Debug.Log("[Battle] " + _lastMessage);
            Refresh();
            return result;
        }

        public List<string> PreviewTargets(string kind, string unitId)
        {
            LuaPreviewResult p = _session.Preview(viewer, kind,
                t => t.Set("unitId", unitId));
            return new List<string>(p.Targets);
        }

        /// <summary>规则坐标上的存活单位，供点击格子攻击使用。</summary>
        public CellCoord? CellOfUnit(string unitId)
        {
            if (_snapshot == null || string.IsNullOrEmpty(unitId)) return null;
            for (int i = 0; i < _snapshot.Units.Count; i++)
            {
                LuaUnitView u = _snapshot.Units[i];
                if (u.UnitId == unitId && u.Hp > 0)
                    return new CellCoord(u.Pos.X, u.Pos.Y);
            }
            return null;
        }

        public List<CellCoord> PreviewCells(string kind, string unitId)
        {
            LuaPreviewResult p = _session.Preview(viewer, kind,
                t => t.Set("unitId", unitId));
            return new List<CellCoord>(p.Cells);
        }

        public void TryMove(string unitId, int x, int y)
        {
            Submit("move", t =>
            {
                t.Set("unitId", unitId);
                t.Set("to", _session.NewCoord(x, y));
            });
        }

        public void TryAttack(string unitId, string targetUnitId)
        {
            Submit("attack", t =>
            {
                t.Set("unitId", unitId);
                t.Set("targetUnitId", targetUnitId);
            });
        }

        public void TrySkill(string unitId)
        {
            LuaSnapshot snap = _session.GetSnapshot(viewer);
            string skillId = null;
            for (int i = 0; i < snap.Units.Count; i++)
                if (snap.Units[i].UnitId == unitId) skillId = snap.Units[i].SkillId;

            if (string.IsNullOrEmpty(skillId))
            {
                _lastMessage = "This unit has no skill.";
                return;
            }

            Submit("skill", t =>
            {
                t.Set("unitId", unitId);
                t.Set("skillId", skillId);
                t.Set("target", _session.NewCoord(1, 1));
                t.Set("color", "fire");
                t.Set("count", 1);
            });
        }

        public void EndTurn()
        {
            LuaCommandResult result = Submit("end_turn", null);
            if (!result.Success) return;

            LuaSnapshot after = _session.GetSnapshot(viewer);
            if (after.TurnTeam == Team.Red)
            {
                LuaCommandResult ai = _session.RunEnemyAI();
                _lastMessage += " | AI " + ai.Events.Count + " actions";
                Debug.Log("[Battle] Enemy AI: " + ai.Events.Count + " actions, v" + ai.Version);
                Refresh();
            }
        }

        /// <summary>魔源颜色 -> 球体颜色：土褐 / 火红 / 风青绿 / 水蓝。</summary>
        private static Color ManaBallColor(string mana)
        {
            switch (mana)
            {
                case "earth": return new Color(0.45f, 0.33f, 0.22f);
                case "fire": return new Color(0.90f, 0.24f, 0.22f);
                case "wind": return new Color(0.20f, 0.78f, 0.62f);
                case "water": return new Color(0.28f, 0.55f, 0.95f);
                default: return new Color(0.35f, 0.35f, 0.35f);
            }
        }

        private Texture2D ManaBallTexture()
        {
            if (_manaBallTexture != null) return _manaBallTexture;
            const int size = 48;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float radius = size * 0.5f - 2f;
            var center = new Vector2(size * 0.5f, size * 0.5f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                    float alpha = d <= radius ? 1f
                        : (d <= radius + 1.5f ? (radius + 1.5f - d) / 1.5f : 0f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            _manaBallTexture = tex;
            return tex;
        }

        /// <summary>屏幕上方中央的可视化魔源队列，最多显示 capacity 个球。</summary>
        private void DrawManaQueue()
        {
            const int capacity = 10;
            const float ballSize = 30f;
            const float gap = 6f;
            const float padX = 14f;
            const float padY = 24f;
            float width = capacity * ballSize + (capacity - 1) * gap + padX * 2f;
            float height = ballSize + padY + 10f;
            float x = (Screen.width - width) * 0.5f;
            float y = 10f;

            GUI.Box(new Rect(x, y, width, height), GUIContent.none);

            int count = _snapshot.Mana == null ? 0 : Mathf.Min(capacity, _snapshot.Mana.Count);
            Texture2D ball = ManaBallTexture();
            for (int i = 0; i < capacity; i++)
            {
                var rect = new Rect(x + padX + i * (ballSize + gap), y + padY, ballSize, ballSize);
                Color previous = GUI.color;
                if (i < count)
                {
                    GUI.color = ManaBallColor(_snapshot.Mana[i]);
                    GUI.DrawTexture(rect, ball);
                    GUI.color = previous;
                }
                else
                {
                    GUI.color = new Color(0.30f, 0.32f, 0.36f, 0.55f);
                    GUI.DrawTexture(rect, ball);
                    GUI.color = previous;
                }
            }

            var labelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.85f, 0.90f, 0.96f) },
            };
            GUI.Label(new Rect(x, y + 3f, width, 18f),
                "魔源  " + count + " / " + capacity + "   (己方)", labelStyle);
        }

        private void OnGUI()
        {
            if (_snapshot == null) return;
            DrawManaQueue();
            GUILayout.BeginArea(new Rect(12f, 12f, 330f, 220f), GUI.skin.box);
            GUILayout.Label("卡牌战棋 · Lua 规则层");
            GUILayout.Label("Round " + _snapshot.Round + "  |  Turn " + _snapshot.TurnTeam
                + "  |  v" + _snapshot.Version);
            GUILayout.Label("Blue base " + _snapshot.BlueBaseHp
                + "  /  Red base " + _snapshot.RedBaseHp);
            GUILayout.Label("HP " + GetFirstUnitHp() + "  |  Range 2  |  " + _lastMessage);
            if (GUILayout.Button("End Turn")) EndTurn();
            GUILayout.EndArea();
        }

        private string GetFirstUnitHp()
        {
            for (int i = 0; i < _snapshot.Units.Count; i++)
                if (_snapshot.Units[i].Team == viewer)
                    return _snapshot.Units[i].Hp + "/" + _snapshot.Units[i].MaxHp;
            return "-";
        }
    }
}
