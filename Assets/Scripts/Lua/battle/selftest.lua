-- battle/selftest.lua
-- 纯 Lua 规则自检。可在任意 Lua 5.3+ 解释器运行，也可由 Unity 桥接层调用。

local Types = require("battle.types")
local ManaQueue = require("battle.mana_queue")
local Grid = require("battle.grid_rules")
local Init = require("battle.init")

local M = {}

local function assert_true(condition, message)
    if not condition then error("[BattleSelfTest] " .. message, 2) end
end

function M.check_mana_queue()
    local q = ManaQueue.new(10)
    q:append(Types.ManaColor.Fire)
    q:append(Types.ManaColor.Fire)
    q:append(Types.ManaColor.Water)
    q:append(Types.ManaColor.Fire)
    q:append(Types.ManaColor.Earth)
    q:append(Types.ManaColor.Wind)

    assert_true(q:can_consume(Types.ManaColor.Water, 1), "Mana: water not found.")
    q:consume(Types.ManaColor.Water, 1)
    assert_true(q:count() == 5, "Mana: wrong count after consume.")
    assert_true(not q:can_consume(Types.ManaColor.Fire, 4), "Mana: merged run should be 3.")
    assert_true(q:can_consume(Types.ManaColor.Fire, 3), "Mana: merged run of 3 missing.")
    assert_true(q:can_consume(Types.ManaColor.Wind, 1), "Mana: wind not found.")
end

-- 四色定义、开局 5 个、每回合 +2、上限 10
function M.check_mana_config()
    assert_true(Types.ManaColor.Earth == "earth"
        and Types.ManaColor.Fire == "fire"
        and Types.ManaColor.Wind == "wind"
        and Types.ManaColor.Water == "water",
        "Mana colors: expected earth/fire/wind/water.")
    for _, color in ipairs({ "earth", "fire", "wind", "water" }) do
        local rgb = Types.ManaColorRgb[color]
        assert_true(rgb ~= nil and rgb.r ~= nil and rgb.g ~= nil and rgb.b ~= nil,
            "Mana colors: missing RGB for " .. color)
    end

    local session = Init.new_session()
    local s = session.state
    local blueQ, redQ = s.mana[Types.Team.Blue], s.mana[Types.Team.Red]
    assert_true(s.config.manaCapacity == 10, "Mana config: capacity should be 10.")
    assert_true(s.config.manaPerTurn == 2, "Mana config: should gain 2 per turn.")
    assert_true(blueQ:count() == 5 and redQ:count() == 5,
        "Mana config: both sides should start with 5 balls.")

    -- 蓝方结束回合 -> 红方 +2；红方结束回合 -> 蓝方 +2 且进入第 2 回合
    local function endTurn(team, id)
        local r = session:execute({ commandId = id, team = team,
            expectedVersion = s.version, kind = "end_turn" })
        assert_true(r.success, "Mana config: end_turn rejected for " .. team)
    end
    endTurn(Types.Team.Blue, "mana-end-1")
    assert_true(redQ:count() == 7, "Mana config: red should gain 2 (to 7).")
    endTurn(Types.Team.Red, "mana-end-2")
    assert_true(blueQ:count() == 7, "Mana config: blue should gain 2 (to 7).")
    assert_true(s.round == 2, "Mana config: round should advance to 2.")

    -- 一直补充到上限，验证不会超过 10
    local guard = 0
    while blueQ:count() < 10 and guard < 20 do
        endTurn(Types.Team.Blue, "mana-end-b-" .. guard)
        endTurn(Types.Team.Red, "mana-end-r-" .. guard)
        guard = guard + 1
    end
    assert_true(blueQ:count() == 10 and redQ:count() == 10,
        "Mana config: queues should cap at 10.")
    endTurn(Types.Team.Blue, "mana-end-cap")
    assert_true(blueQ:count() == 10, "Mana config: full queue must not grow past 10.")

    -- 生成的每个球都必须属于四色之一
    local function is_mana_color(c)
        return c == "earth" or c == "fire" or c == "wind" or c == "water"
    end
    for _, q in ipairs({ blueQ, redQ }) do
        local balls = q:snapshot()
        for _, color in ipairs(balls) do
            assert_true(is_mana_color(color), "Mana random: invalid color " .. tostring(color))
        end
    end
end

-- 注入确定性 RNG，验证开局与每回合补充都走随机生成，且四色都可能出
function M.check_mana_random()
    local config = Types.create_config()
    local sequence = { 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4 }
    local index = 0
    config.rng = function(n)
        assert_true(n == 4, "Mana random: pool should have 4 colors.")
        index = index + 1
        return sequence[((index - 1) % #sequence) + 1]
    end

    local session = Init.new_session_with_config(config)
    local state = session.state
    local blueQ, redQ = state.mana[Types.Team.Blue], state.mana[Types.Team.Red]
    -- 开局按「蓝、红」交替取随机数：蓝拿奇数位，红拿偶数位。
    local expectedBlue = { "earth", "wind", "earth", "wind", "earth" }
    local expectedRed = { "fire", "water", "fire", "water", "fire" }
    local function check_balls(q, expected, label)
        local balls = q:snapshot()
        for i = 1, #expected do
            assert_true(balls[i] == expected[i],
                "Mana random: " .. label .. " ball " .. i .. " expected " .. expected[i]
                    .. ", got " .. tostring(balls[i]))
        end
    end
    check_balls(blueQ, expectedBlue, "blue opening")
    check_balls(redQ, expectedRed, "red opening")

    -- 蓝方结束回合 -> 红方随机 +2：sequence 第 11、12 位 = wind, water
    local r = session:execute({ commandId = "mana-rng-blue", team = Types.Team.Blue,
        expectedVersion = state.version, kind = "end_turn" })
    assert_true(r.success, "Mana random: blue end_turn rejected.")
    local redBalls = redQ:snapshot()
    assert_true(redBalls[6] == "wind" and redBalls[7] == "water",
        "Mana random: red refill should use injected rng.")

    -- 红方结束回合 -> 蓝方随机 +2：sequence 第 13、14 位 = earth, fire
    r = session:execute({ commandId = "mana-rng-red", team = Types.Team.Red,
        expectedVersion = state.version, kind = "end_turn" })
    assert_true(r.success, "Mana random: red end_turn rejected.")
    local blueBalls = blueQ:snapshot()
    assert_true(blueBalls[6] == "earth" and blueBalls[7] == "fire",
        "Mana random: blue refill should use injected rng.")
end

function M.check_adjacency()
    local center = Types.coord(3, 3)
    local neighbors = Grid.neighbors(center)
    assert_true(#neighbors == 4, "Adjacency: a cell must have exactly 4 neighbors.")

    local keys = {}
    for i = 1, #neighbors do keys[Types.coord_key(neighbors[i])] = true end
    assert_true(keys["4,3"] and keys["2,3"] and keys["3,4"] and keys["3,2"],
        "Adjacency: neighbors must be up/down/left/right.")

    assert_true(Grid.is_adjacent(center, Types.coord(4, 3)), "Adjacency: right not recognized.")
    assert_true(not Grid.is_adjacent(center, Types.coord(4, 4)),
        "Adjacency: diagonal must NOT be adjacent.")
    assert_true(not Grid.is_adjacent(center, Types.coord(3, 3)),
        "Adjacency: self must not be adjacent.")

    -- 从 (3,3) 到 (5,3) 的直线被挡时，四邻接路径需绕行 4 步；
    -- 对角 (4,4) 只能走 2 步，不能算 1 步。
    local state = Init.new_session().state
    state.units = {
        { unitId = "wall", team = Types.Team.Red, pos = Types.coord(4, 3), hp = 10 },
    }
    assert_true(Grid.path_distance(state, center, Types.coord(5, 3)) == 4,
        "Path: blocked straight line must detour in 4 steps.")
    assert_true(Grid.path_distance(state, center, Types.coord(4, 4)) == 2,
        "Path: diagonal target must take 2 steps, not 1.")
end

function M.check_move_adjacency()
    local state = Init.new_session().state
    local mover = {
        unitId = "mover", team = Types.Team.Blue,
        pos = Types.coord(2, 3), hp = 10, maxHp = 10,
        attack = 1, magicAttack = 0, defense = 0, magicResistance = 0,
        moveRange = 2, attackRange = 2, siegeDamage = 1,
        damageType = Types.DamageType.Physical, isHero = false,
        hasMoved = false, hasActed = false, guarding = false, atpBoost = 0,
        readyRound = 0, slow = 0,
    }
    local wall = { unitId = "wall", team = Types.Team.Red,
        pos = Types.coord(3, 3), hp = 10 }
    state.units = { mover, wall }

    local reach = Grid.move_reachable(state, mover)
    local key = Types.coord_key
    assert_true(reach[key(Types.coord(2, 2))] == 1,
        "Move: orthogonal neighbor should cost 1 step.")
    assert_true(reach[key(Types.coord(3, 3))] == nil,
        "Move: occupied cell should be blocked.")
    assert_true(reach[key(Types.coord(3, 4))] == 2,
        "Move: diagonal target needs 2 steps, not 1.")
    assert_true(reach[key(Types.coord(5, 3))] == nil,
        "Move: wall must force a detour beyond the move budget.")
    assert_true(Grid.path_distance(state, mover.pos, Types.coord(4, 3)) == 4,
        "Path: detour around wall should be 4 steps.")
end

function M.check_siege_dfs()
    local state = Init.new_session().state
    local blue = State_find_unit(state, "u1")
    local red = State_find_unit(state, "u3")
    blue.pos = Types.coord(5, 3)
    red.pos = Types.coord(6, 3)

    assert_true(not Grid.siege_reachable(state, blue, 2), "Siege: range 2 should be blocked.")
    assert_true(Grid.siege_reachable(state, blue, 3), "Siege: range 3 should go around the guard.")
end

function State_find_unit(state, unitId)
    for i = 1, #state.units do
        if state.units[i].unitId == unitId then return state.units[i] end
    end
    return nil
end

function M.check_idempotency()
    local session = Init.new_session()
    local cmd = {
        commandId = "self-test-end-turn",
        team = session.state.turnTeam,
        expectedVersion = session.state.version,
        kind = "end_turn",
    }

    local first = session:execute(cmd)
    local versionAfterFirst = session.state.version
    local second = session:execute(cmd)

    assert_true(first.success and second.success, "Idempotency: command rejected.")
    assert_true(session.state.version == versionAfterFirst,
        "Idempotency: resend changed version.")
end

function M.check_basic_stats()
    local session = Init.new_session()
    local u = session.state.units[1]
    assert_true(u.maxHp == 10, "Stats: HP should be 10.")
    assert_true(u.attack == 1, "Stats: physical attack should be 1.")
    assert_true(u.magicAttack == 0, "Stats: magic attack should be 0.")
    assert_true(u.defense == 0 and u.magicResistance == 0,
        "Stats: defense and magic resistance should be 0.")
    assert_true(u.attackRange == 2, "Stats: attack range should be 2.")
    assert_true(u.moveRange == 2, "Stats: move range should be 2.")
end

function M.check_attack_preview()
    local session = Init.new_session()
    local state = session.state
    local u = state.units[1]
    local p = session:preview({ team = Types.Team.Blue,
        kind = "attack", unitId = u.unitId })
    assert_true(p.success and p.cellCount > 0, "Attack preview: no range cells.")
    for i = 1, p.cellCount do
        assert_true(Grid.manhattan(u.pos, p.cells[i]) <= u.attackRange,
            "Attack preview: cell outside attack range.")
    end
end

function M.check_enemy_ai()
    local session = Init.new_session()
    local state = session.state

    -- 蓝方前压到 (5,3)，另一单位放到远角 (6,5)，确保红方最近目标唯一；
    -- 红方 u3 在 (2,3) 需要移动后才能攻击
    local blue = state.units[1]
    local otherBlue = state.units[2]
    local red = state.units[3]
    local otherRed = state.units[4]
    blue.pos = Types.coord(5, 3)
    otherBlue.pos = Types.coord(6, 5)   -- 远角，确保 u3 的最近目标是 u1
    red.pos = Types.coord(2, 3)
    otherRed.pos = Types.coord(6, 1)    -- 让出 (5,3)，避免与蓝方单位重叠
    blue.hasActed = true
    blue.hasMoved = true

    session:execute({ commandId = "ai-end-turn", team = Types.Team.Blue,
        expectedVersion = 0, kind = "end_turn" })

    local result = session:run_enemy_ai()
    assert_true(result.success, "Enemy AI: should succeed.")
    assert_true(Types.is_alive(red) and not Types.coord_eq(red.pos, Types.coord(2, 3)),
        "Enemy AI: red unit should move toward target.")
    assert_true(Grid.manhattan(red.pos, blue.pos) <= red.attackRange,
        "Enemy AI: should end in attack range.")
    assert_true(blue.hp < 10, "Enemy AI: should attack after moving.")
end

-- 回归测试：敌方 AI 行动后必须把回合交还蓝方，否则第二回合所有指令都会被拒绝。
function M.check_turn_handover()
    local session = Init.new_session()
    local state = session.state

    local first = session:execute({
        commandId = "handover-end-1",
        team = Types.Team.Blue,
        expectedVersion = 0,
        kind = "end_turn",
    })
    assert_true(first.success, "Handover: blue end_turn rejected.")
    assert_true(state.turnTeam == Types.Team.Red, "Handover: red turn not started.")

    local ai = session:run_enemy_ai()
    assert_true(ai.success, "Handover: enemy AI failed.")
    assert_true(state.turnTeam == Types.Team.Blue,
        "Handover: turn was not returned to blue: " .. tostring(state.turnTeam))
    assert_true(state.round == 2, "Handover: round did not advance to 2.")

    local u = state.units[1]
    local preview = session:preview({ team = Types.Team.Blue, kind = "move", unitId = u.unitId })
    assert_true(preview.success and preview.cellCount > 0,
        "Handover: blue cannot preview move in round 2.")

    local second = session:execute({
        commandId = "handover-end-2",
        team = Types.Team.Blue,
        expectedVersion = state.version,
        kind = "end_turn",
    })
    assert_true(second.success,
        "Handover: blue cannot end turn in round 2: " .. tostring(second.error))
end

function M.run()
    M.check_mana_queue()
    M.check_mana_config()
    M.check_mana_random()
    M.check_adjacency()
    M.check_move_adjacency()
    M.check_siege_dfs()
    M.check_idempotency()
    M.check_basic_stats()
    M.check_attack_preview()
    M.check_enemy_ai()
    M.check_turn_handover()
    return "PASS - mana queue(4 colors random, 5 start, +2/turn, cap 10), 4-neighbor adjacency (incl. movement), siege DFS, idempotency, stats, attack preview, enemy AI, turn handover."
end

return M
