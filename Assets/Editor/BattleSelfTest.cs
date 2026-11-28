using Card.Game.Client;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Runs the Lua rule self-test. The actual assertions live in
/// Assets/Scripts/Lua/battle/selftest.lua and are shared with any
/// non-Unity Lua host.
/// </summary>
public static class BattleSelfTest
{
    [MenuItem("Tools/Card/Run Battle Self Test")]
    public static void Run()
    {
        using (var bridge = new LuaBattleBridge())
        {
            object[] result = bridge.RunSelfTest();
            string message = result != null && result.Length > 0
                ? result[0].ToString()
                : "no result";

            // 跨语言桥接烟测：Lua table -> C# DTO
            LuaBattleSession session = bridge.CreateSession();
            LuaSnapshot snapshot = session.GetSnapshot(Team.Blue);
            if (snapshot.Version != 0 || snapshot.Round != 1 || snapshot.Units.Count != 4)
                throw new System.Exception("[BattleSelfTest] Snapshot bridge mismatch: "
                    + "v=" + snapshot.Version + " round=" + snapshot.Round
                    + " units=" + snapshot.Units.Count);
            if (snapshot.BlueBaseHp != 100 || snapshot.RedBaseHp != 100)
                throw new System.Exception("[BattleSelfTest] Base HP bridge mismatch.");

            // 魔源是 mana[viewer] 形式的表，桥接必须按 viewer 键取数组。
            if (snapshot.Mana.Count != 5)
                throw new System.Exception("[BattleSelfTest] Mana bridge mismatch: expected 5, got "
                    + snapshot.Mana.Count);
            // 魔源是随机生成的，只校验每个颜色都属于四色之一。
            string[] manaColors = { "earth", "fire", "wind", "water" };
            for (int i = 0; i < snapshot.Mana.Count; i++)
            {
                bool known = System.Array.IndexOf(manaColors, snapshot.Mana[i]) >= 0;
                if (!known)
                    throw new System.Exception("[BattleSelfTest] Mana color bridge mismatch at "
                        + i + ": unknown color " + snapshot.Mana[i]);
            }

            LuaCommandResult endTurn = session.Execute("selftest-end-turn", Team.Blue, 0,
                "end_turn", null);
            if (!endTurn.Success || endTurn.Version != 1 || endTurn.Events.Count < 1)
                throw new System.Exception("[BattleSelfTest] Command bridge mismatch: "
                    + "success=" + endTurn.Success + " v=" + endTurn.Version
                    + " events=" + endTurn.Events.Count);

            Debug.Log("[BattleSelfTest] PASS - " + message + " + C#/Lua bridge smoke test.");
        }
    }
}
