-- battle/enemy_ai.lua
-- 敌方单位行为树：
--   Selector
--     ├─ Sequence[ 攻击范围内有目标, 攻击 ]
--     └─ Sequence[ DFS 找最近目标, 规划刚好能打到目标的位置, 移动, 攻击 ]
-- 所有决策都走 BattleRules，保证与玩家指令同一套校验。

local Types = require("battle.types")
local Grid = require("battle.grid_rules")
local State = require("battle.battle_state")
local Rules = require("battle.battle_rules")
local Cmd = require("battle.commands")

local M = {}

local SUCCESS, FAILURE = true, false

-- 行为树节点构造器
local function condition(fn)
    return { kind = "condition", tick = fn }
end

local function action(fn)
    return { kind = "action", tick = fn }
end

local function sequence(children)
    return {
        kind = "sequence",
        tick = function(ctx)
            for i = 1, #children do
                if not children[i].tick(ctx) then return FAILURE end
            end
            return SUCCESS
        end,
    }
end

local function selector(children)
    return {
        kind = "selector",
        tick = function(ctx)
            for i = 1, #children do
                if children[i].tick(ctx) then return SUCCESS end
            end
            return FAILURE
        end,
    }
end

-- 攻击范围内是否有敌方目标
local function has_target_in_range(ctx)
    local u = ctx.unit
    for i = 1, #ctx.state.units do
        local d = ctx.state.units[i]
        if Types.is_alive(d) and d.team ~= u.team
            and Grid.manhattan(u.pos, d.pos) <= u.attackRange then
            ctx.target = d
            return SUCCESS
        end
    end
    ctx.target = nil
    return FAILURE
end

-- 执行攻击指令
local function attack(ctx)
    if ctx.target == nil then return FAILURE end
    local result = Rules.apply(ctx.state, Cmd.attack(nil, ctx.unit.team,
        ctx.state.version, ctx.unit.unitId, ctx.target.unitId))
    if not result.success then return FAILURE end
    ctx:emit(result)
    return SUCCESS
end

-- DFS 查找距离自己最近的目标（只用 Grid.neighbors 的四邻接，对角不算相邻；
-- 按可通行格的路径距离，而非直线距离）
local function find_nearest_target(ctx)
    local u = ctx.unit
    local occupied = Grid.occupancy(ctx.state)
    local bestDist = {}
    local stack = { u.pos }
    local startKey = Types.coord_key(u.pos)
    bestDist[startKey] = 0
    local nearest = nil
    local nearestDist = math.huge
    local range = 12

    while #stack > 0 do
        local cur = table.remove(stack)
        local dist = bestDist[Types.coord_key(cur)]
        if dist < range then
            local nextCells = Grid.neighbors(cur)
            for i = 1, #nextCells do
                local c = nextCells[i]
                local key = Types.coord_key(c)
                local occupant = occupied[key]
                if occupant ~= nil and occupant.team ~= u.team then
                    local d = dist + 1
                    if d < nearestDist then
                        nearestDist = d
                        nearest = occupant
                    end
                elseif Grid.is_playable(ctx.state.config, c) and occupant == nil then
                    local d = dist + 1
                    if bestDist[key] == nil or bestDist[key] > d then
                        bestDist[key] = d
                        stack[#stack + 1] = c
                    end
                end
            end
        end
    end

    if nearest == nil then return FAILURE end
    ctx.target = nearest
    return SUCCESS
end

-- 在可达格里找"刚好能攻击到目标"的位置：优先射程内且离目标最近，
-- 其次移动步数最少（避免无意义乱走）。
local function plan_attack_position(ctx)
    local u = ctx.unit
    local target = ctx.target
    if target == nil then return FAILURE end

    local reach = Grid.move_reachable(ctx.state, u)
    local bestCell = nil
    local bestSteps = math.huge
    local bestDist = math.huge

    local function consider(cell, steps)
        local dist = Grid.manhattan(cell, target.pos)
        if dist <= u.attackRange then
            if dist < bestDist or (dist == bestDist and steps < bestSteps) then
                bestDist = dist
                bestSteps = steps
                bestCell = cell
            end
        end
    end

    consider(u.pos, 0)
    for key, steps in pairs(reach) do
        local x, y = string.match(key, "^(-?%d+),(-?%d+)$")
        if x ~= nil then consider(Types.coord(tonumber(x), tonumber(y)), steps) end
    end

    if bestCell == nil then return FAILURE end
    ctx.moveCell = bestCell
    return SUCCESS
end

-- 移动到规划位置（原地已有目标时不消耗行动）
local function move_to_attack_position(ctx)
    if ctx.moveCell == nil then return FAILURE end
    if Types.coord_eq(ctx.moveCell, ctx.unit.pos) then return SUCCESS end

    local result = Rules.apply(ctx.state, Cmd.move(nil, ctx.unit.team,
        ctx.state.version, ctx.unit.unitId, ctx.moveCell))
    if not result.success then return FAILURE end
    ctx:emit(result)
    return SUCCESS
end

local root = selector({
    sequence({ condition(has_target_in_range), action(attack) }),
    sequence({
        action(find_nearest_target),
        action(plan_attack_position),
        action(move_to_attack_position),
        condition(has_target_in_range),
        action(attack),
    }),
})

-- 对单个敌方单位运行行为树
function M.run_unit(state, unit, resultSink)
    if unit == nil or not Types.can_act(unit) then return false end

    local ctx = {
        state = state,
        unit = unit,
        target = nil,
        moveCell = nil,
        emit = function(self, result)
            if resultSink ~= nil then resultSink(result) end
        end,
    }
    return root.tick(ctx)
end

-- 运行指定阵营全部可行动单位（按 unitId 顺序）
function M.run_team(state, team)
    local combined = Cmd.ok(state.version)
    combined.success = true
    combined.error = nil

    local function collect(result)
        for i = 1, result.eventCount do
            combined.events[#combined.events + 1] = result.events[i]
        end
    end

    for i = 1, #state.units do
        local u = state.units[i]
        if Types.is_alive(u) and u.team == team and Types.can_act(u) then
            M.run_unit(state, u, collect)
        end
    end

    combined.version = state.version
    combined.eventCount = #combined.events
    return combined
end

return M
