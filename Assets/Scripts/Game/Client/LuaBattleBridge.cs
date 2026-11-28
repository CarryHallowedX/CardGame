using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using XLua;

namespace Card.Game.Client
{
    public enum Team { Blue, Red }

    public static class Teams
    {
        public static string ToLua(Team team) { return team == Team.Blue ? "blue" : "red"; }
        public static Team FromLua(string value)
        {
            return value == "red" ? Team.Red : Team.Blue;
        }
    }

    /// <summary>
    /// Thin bridge to the Lua rule layer. No rule logic lives here: it only
    /// loads Lua modules, forwards calls and converts Lua tables to DTOs.
    /// </summary>
    public sealed class LuaBattleBridge : IDisposable
    {
        private readonly LuaEnv _env;
        private readonly LuaFunction _newSession;

        public LuaBattleBridge()
        {
            _env = new LuaEnv();
            _env.AddLoader(LoadLuaModule);
            object[] loaded = _env.DoString("return require('battle.init')", "LuaBattleBridge");
            if (loaded == null || loaded.Length == 0 || !(loaded[0] is LuaTable))
                throw new InvalidOperationException("[Battle] Failed to load battle.init from Lua.");

            LuaTable init = (LuaTable)loaded[0];
            _newSession = init.Get<LuaFunction>("new_session");
            if (_newSession == null)
                throw new InvalidOperationException("[Battle] battle.init has no new_session().");
        }

        private byte[] LoadLuaModule(ref string filepath)
        {
            if (string.IsNullOrEmpty(filepath) || !filepath.StartsWith("battle"))
                return null;

            string relative = filepath.Replace('.', '/');
            string root = Path.Combine(Application.dataPath, "Scripts", "Lua");
            string[] names = { relative + ".lua.txt", relative + ".lua" };
            for (int i = 0; i < names.Length; i++)
            {
                string path = Path.Combine(root, names[i]);
                if (File.Exists(path)) return File.ReadAllBytes(path);
            }
            return null;
        }

        public LuaBattleSession CreateSession()
        {
            object[] result = _newSession.Call();
            if (result == null || result.Length == 0 || !(result[0] is LuaTable))
                throw new InvalidOperationException("[Battle] new_session() returned no table.");
            return new LuaBattleSession(_env, (LuaTable)result[0]);
        }

        public object[] RunSelfTest()
        {
            object[] loaded = _env.DoString("return require('battle.selftest').run()", "LuaSelfTest");
            return loaded;
        }

        public void Dispose()
        {
            if (_env != null) _env.Dispose();
        }
    }

    /// <summary>One authoritative battle session backed by a Lua table.</summary>
    public sealed class LuaBattleSession
    {
        private readonly LuaEnv _env;
        private readonly LuaTable _session;
        private readonly LuaFunction _execute;
        private readonly LuaFunction _preview;
        private readonly LuaFunction _snapshot;
        private readonly LuaFunction _runEnemyAI;

        internal LuaBattleSession(LuaEnv env, LuaTable session)
        {
            _env = env;
            _session = session;
            _execute = session.Get<LuaFunction>("execute");
            _preview = session.Get<LuaFunction>("preview");
            _snapshot = session.Get<LuaFunction>("get_snapshot");
            _runEnemyAI = session.Get<LuaFunction>("run_enemy_ai");
        }

        public LuaCommandResult RunEnemyAI()
        {
            object[] ret = _runEnemyAI.Call(_session);
            return ReadCommandResult(ret.Length > 0 ? ret[0] as LuaTable : null);
        }

        public LuaTable NewCoord(int x, int y)
        {
            LuaTable coord = _env.NewTable();
            coord.Set("x", x);
            coord.Set("y", y);
            return coord;
        }

        public LuaCommandResult Execute(LuaTable command)
        {
            object[] ret = _execute.Call(_session, command);
            return ReadCommandResult(ret.Length > 0 ? ret[0] as LuaTable : null);
        }

        public LuaCommandResult Execute(string commandId, Team team, int version,
            string kind, Action<LuaTable> fill)
        {
            LuaTable cmd = _env.NewTable();
            cmd.Set("commandId", commandId);
            cmd.Set("team", Teams.ToLua(team));
            cmd.Set("expectedVersion", version);
            cmd.Set("kind", kind);
            if (fill != null) fill(cmd);
            return Execute(cmd);
        }

        public LuaPreviewResult Preview(Team team, string kind, Action<LuaTable> fill)
        {
            LuaTable req = _env.NewTable();
            req.Set("team", Teams.ToLua(team));
            req.Set("kind", kind);
            if (fill != null) fill(req);
            object[] ret = _preview.Call(_session, req);
            return ReadPreviewResult(ret.Length > 0 ? ret[0] as LuaTable : null);
        }

        public LuaSnapshot GetSnapshot(Team viewer)
        {
            object[] ret = _snapshot.Call(_session, Teams.ToLua(viewer));
            LuaSnapshot snap = ReadSnapshot(ret.Length > 0 ? ret[0] as LuaTable : null, viewer);
            return snap;
        }

        private static string ReadString(LuaTable t, string key)
        {
            if (t == null) return null;
            string value = t.Get<string>(key);
            return string.IsNullOrEmpty(value) ? null : value;
        }

        private static int ReadInt(LuaTable t, object key, int fallback = 0)
        {
            if (t == null) return fallback;
            object value = t.Get<object>(key);
            if (value == null) return fallback;
            try { return Convert.ToInt32(value); }
            catch (Exception) { return fallback; }
        }

        private static bool ReadBool(LuaTable t, string key)
        {
            if (t == null) return false;
            return t.Get<bool>(key);
        }

        private static LuaCommandResult ReadCommandResult(LuaTable table)
        {
            var result = new LuaCommandResult();
            if (table == null) { result.Error = "Lua returned no result."; return result; }

            result.Success = ReadBool(table, "success");
            result.Error = ReadString(table, "error");
            result.Version = ReadInt(table, "version");

            int count = ReadInt(table, "eventCount");
            LuaTable events = table.Get<LuaTable>("events");
            for (int i = 1; i <= count && events != null; i++)
            {
                LuaTable e = events.Get<LuaTable>(i);
                if (e == null) continue;
                var log = new LuaBattleEvent();
                log.Type = ReadString(e, "type");
                log.Message = ReadString(e, "message");
                log.UnitId = ReadString(e, "unitId");
                log.Value = ReadInt(e, "value");
                LuaTable cell = e.Get<LuaTable>("cell");
                if (cell != null)
                    log.Cell = new CellCoord(ReadInt(cell, "x"), ReadInt(cell, "y"));
                result.Events.Add(log);
            }
            return result;
        }

        private static LuaPreviewResult ReadPreviewResult(LuaTable table)
        {
            var result = new LuaPreviewResult();
            if (table == null) { result.Error = "Lua returned no preview."; return result; }

            result.Success = ReadBool(table, "success");
            result.Error = ReadString(table, "error");
            result.Version = ReadInt(table, "version");
            result.SiegeReachable = ReadBool(table, "siegeReachable");
            result.Summary = ReadString(table, "summary");

            ReadCells(table, "cells", ReadInt(table, "cellCount"), result.Cells);
            ReadStrings(table, "targets", ReadInt(table, "targetCount"), result.Targets);

            LuaTable tiers = table.Get<LuaTable>("manaTiers");
            int tierCount = ReadInt(table, "manaTierCount");
            for (int i = 1; i <= tierCount && tiers != null; i++)
                result.ManaTiers.Add(ReadInt(tiers, i));
            return result;
        }

        private static void ReadCells(LuaTable table, string key, int count, List<CellCoord> output)
        {
            LuaTable cells = table.Get<LuaTable>(key);
            for (int i = 1; i <= count && cells != null; i++)
            {
                LuaTable c = cells.Get<LuaTable>(i);
                if (c == null) continue;
                output.Add(new CellCoord(ReadInt(c, "x"), ReadInt(c, "y")));
            }
        }

        private static void ReadStrings(LuaTable table, string key, int count, List<string> output)
        {
            LuaTable items = table.Get<LuaTable>(key);
            for (int i = 1; i <= count && items != null; i++)
            {
                string value = items.Get<string>(i);
                if (!string.IsNullOrEmpty(value)) output.Add(value);
            }
        }

        private static LuaSnapshot ReadSnapshot(LuaTable table, Team viewer)
        {
            var snap = new LuaSnapshot();
            snap.Viewer = viewer;
            if (table == null) return snap;

            snap.Version = ReadInt(table, "version");
            snap.Round = ReadInt(table, "round");
            string turn = ReadString(table, "turnTeam");
            snap.TurnTeam = Teams.FromLua(turn);
            snap.Phase = ReadString(table, "phase");
            snap.Finished = ReadBool(table, "finished");
            string winner = ReadString(table, "winner");
            if (winner != null) snap.Winner = Teams.FromLua(winner);

            LuaTable units = table.Get<LuaTable>("units");
            int unitCount = ReadInt(table, "unitCount");
            for (int i = 1; i <= unitCount && units != null; i++)
            {
                LuaTable u = units.Get<LuaTable>(i);
                if (u == null) continue;
                var view = new LuaUnitView();
                view.UnitId = ReadString(u, "unitId");
                view.Name = ReadString(u, "name");
                view.SkillId = ReadString(u, "skillId");
                view.Team = Teams.FromLua(ReadString(u, "team"));
                view.IsHero = ReadBool(u, "isHero");
                view.Hp = ReadInt(u, "hp");
                view.MaxHp = ReadInt(u, "maxHp");
                view.Attack = ReadInt(u, "attack");
                view.AttackRange = ReadInt(u, "attackRange", 2);
                view.Guarding = ReadBool(u, "guarding");
                view.AtpBoost = ReadInt(u, "atpBoost");
                LuaTable pos = u.Get<LuaTable>("pos");
                if (pos != null)
                    view.Pos = new CellCoord(ReadInt(pos, "x"), ReadInt(pos, "y"));
                snap.Units.Add(view);
            }

            LuaTable baseHp = table.Get<LuaTable>("baseHp");
            snap.BlueBaseHp = ReadInt(baseHp, Teams.ToLua(Team.Blue));
            snap.RedBaseHp = ReadInt(baseHp, Teams.ToLua(Team.Red));

            snap.Mana = new List<string>();
            // Lua 快照的 mana 是以阵营名为键的表：mana[viewer] = { 球颜色... }
            // 必须按 viewer 的键取出数组再读，直接把 mana 当数组会读到空列表。
            LuaTable manaTable = table.Get<LuaTable>("mana");
            LuaTable viewerMana = manaTable == null ? null : manaTable.Get<LuaTable>(Teams.ToLua(viewer));
            if (viewerMana != null)
            {
                int manaCount = ReadInt(table, "manaCount");
                for (int i = 1; i <= manaCount; i++)
                {
                    string mana = viewerMana.Get<string>(i);
                    if (!string.IsNullOrEmpty(mana)) snap.Mana.Add(mana);
                }
            }

            LuaTable handCount = table.Get<LuaTable>("handCount");
            snap.HandCount = ReadInt(handCount, Teams.ToLua(viewer));
            return snap;
        }
    }

    public struct CellCoord
    {
        public int X;
        public int Y;
        public CellCoord(int x, int y) { X = x; Y = y; }
        public override string ToString() { return "(" + X + "," + Y + ")"; }
    }

    public sealed class LuaBattleEvent
    {
        public string Type;
        public string Message;
        public string UnitId;
        public CellCoord Cell;
        public int Value;
    }

    public sealed class LuaCommandResult
    {
        public bool Success;
        public string Error;
        public int Version;
        public readonly List<LuaBattleEvent> Events = new List<LuaBattleEvent>();
    }

    public sealed class LuaPreviewResult
    {
        public bool Success;
        public string Error;
        public int Version;
        public bool SiegeReachable;
        public string Summary;
        public readonly List<CellCoord> Cells = new List<CellCoord>();
        public readonly List<string> Targets = new List<string>();
        public readonly List<int> ManaTiers = new List<int>();
    }

    public sealed class LuaUnitView
    {
        public string UnitId;
        public string Name;
        public string SkillId;
        public Team Team;
        public bool IsHero;
        public int Hp;
        public int MaxHp;
        public int Attack;
        public int AttackRange;
        public bool Guarding;
        public int AtpBoost;
        public CellCoord Pos;
    }

    public sealed class LuaSnapshot
    {
        public int Version;
        public int Round;
        public Team TurnTeam;
        public string Phase;
        public bool Finished;
        public Team? Winner;
        public Team Viewer = Team.Blue;
        public readonly List<LuaUnitView> Units = new List<LuaUnitView>();
        public int BlueBaseHp;
        public int RedBaseHp;
        public List<string> Mana = new List<string>();
        public int HandCount;
    }
}
