-- battle/grid_rules.lua
-- 棋盘几何与可达性：占位、BFS 移动、DFS 攻城、部署区。
-- 全游戏唯一的相邻定义：上下左右四格。对角格不算相邻；
-- 所有寻路 / BFS / DFS 都必须通过 M.neighbors，不得自行扩展方向。

local Types = require("battle.types")

local M = {}

local NEIGHBOR_OFFSETS = { { 1, 0 }, { -1, 0 }, { 0, 1 }, { 0, -1 } }

function M.neighbors(c)
    local out = {}
    for i = 1, #NEIGHBOR_OFFSETS do
        local d = NEIGHBOR_OFFSETS[i]
        out[i] = Types.coord(c.x + d[1], c.y + d[2])
    end
    return out
end

function M.is_adjacent(a, b)
    if a == nil or b == nil then return false end
    for i = 1, #NEIGHBOR_OFFSETS do
        local d = NEIGHBOR_OFFSETS[i]
        if b.x - a.x == d[1] and b.y - a.y == d[2] then return true end
    end
    return false
end

function M.is_playable(config, c)
    return c.x >= config.playableMinX and c.x <= config.playableMaxX
        and c.y >= config.minY and c.y <= config.maxY
end

function M.is_base_cell(config, c)
    return (c.x == config.playableMinX - 1 or c.x == config.playableMaxX + 1)
        and c.y >= config.minY and c.y <= config.maxY
end

function M.enemy_base_x(config, attacker)
    if attacker == Types.Team.Blue then return config.playableMaxX + 1 end
    return config.playableMinX - 1
end

-- 四邻接 BFS 求最短路径步数；默认占用格不可穿越。
-- opts.passable(cell, occupant) 可自定义可穿越条件。
-- 找不到路径返回 nil。
function M.path_distance(state, from, to, opts)
    if from == nil or to == nil then return nil end
    local occupied = M.occupancy(state)
    local seen = { [Types.coord_key(from)] = true }
    local queue = { { pos = from, dist = 0 } }
    local head = 1

    while head <= #queue do
        local cur = queue[head]
        head = head + 1
        if Types.coord_eq(cur.pos, to) then return cur.dist end
        local nextCells = M.neighbors(cur.pos)
        for i = 1, #nextCells do
            local c = nextCells[i]
            local key = Types.coord_key(c)
            if not seen[key]
                and (M.is_playable(state.config, c) or M.is_base_cell(state.config, c)) then
                local blocker = occupied[key]
                local passable
                if opts ~= nil and opts.passable ~= nil then
                    passable = opts.passable(c, blocker)
                else
                    passable = blocker == nil
                end
                if passable then
                    seen[key] = true
                    queue[#queue + 1] = { pos = c, dist = cur.dist + 1 }
                end
            end
        end
    end
    return nil
end

-- 四邻接步数（无障碍时等于 path_distance）；对角格按两步计算。
function M.manhattan(a, b)
    return math.abs(a.x - b.x) + math.abs(a.y - b.y)
end

-- 返回 [coord_key] = unit，仅含存活单位
function M.occupancy(state)
    local map = {}
    for i = 1, #state.units do
        local u = state.units[i]
        if Types.is_alive(u) then
            map[Types.coord_key(u.pos)] = u
        end
    end
    return map
end

-- 四邻接 BFS：从起点沿相邻格逐层扩展，直到移动预算耗尽。
-- 返回 [coord_key] = 最短步数，不含起点；占用格不可进入。
function M.move_reachable(state, unit)
    local result = {}
    if unit == nil or not Types.can_move(unit) then return result end

    local occupied = M.occupancy(state)
    local range = Types.effective_move_range(unit)
    local best = {}
    local queue = { unit.pos }
    local head = 1
    local startKey = Types.coord_key(unit.pos)
    best[startKey] = range

    while head <= #queue do
        local cur = queue[head]
        head = head + 1
        local remaining = best[Types.coord_key(cur)]
        if remaining > 0 then
            local nextCells = M.neighbors(cur)
            for i = 1, #nextCells do
                local c = nextCells[i]
                local key = Types.coord_key(c)
                if M.is_playable(state.config, c) and occupied[key] == nil then
                    local after = remaining - 1
                    if best[key] == nil or best[key] < after then
                        best[key] = after
                        result[key] = range - after
                        queue[#queue + 1] = c
                    end
                end
            end
        end
    end
    return result
end

-- 四向 DFS，带射程预算。友军格与空格可穿越，敌军格不可穿越；
-- 踏入敌方据点列消耗 1 点射程，攻击者留在原地。
function M.siege_reachable(state, unit, range)
    if unit == nil or not Types.can_act(unit) or range <= 0 then return false end

    local occupied = M.occupancy(state)
    local baseX = M.enemy_base_x(state.config, unit.team)
    local best = {}
    local stack = { unit.pos }
    best[Types.coord_key(unit.pos)] = range

    while #stack > 0 do
        local cur = table.remove(stack)
        local remaining = best[Types.coord_key(cur)]
        if remaining > 0 then
            local nextCells = M.neighbors(cur)
            for i = 1, #nextCells do
                local c = nextCells[i]
                if c.x == baseX and c.y >= state.config.minY and c.y <= state.config.maxY then
                    return true
                end
                if M.is_playable(state.config, c) then
                    local key = Types.coord_key(c)
                    local blocker = occupied[key]
                    if blocker == nil or blocker.team == unit.team then
                        local after = remaining - 1
                        if best[key] == nil or best[key] < after then
                            best[key] = after
                            stack[#stack + 1] = c
                        end
                    end
                end
            end
        end
    end
    return false
end

function M.is_own_half(config, team, x)
    local mid = math.floor((config.playableMinX + config.playableMaxX) / 2)
    if team == Types.Team.Blue then
        return x <= mid
    end
    return x > mid
end

function M.is_enemy_half(config, team, x)
    return not M.is_own_half(config, team, x)
end

local function add_if_open(result, seen, occupied, config, team, c)
    if not M.is_playable(config, c) then return end
    if not M.is_enemy_half(config, team, c.x) then return end
    local key = Types.coord_key(c)
    if occupied[key] ~= nil or seen[key] then return end
    seen[key] = true
    result[#result + 1] = c
end

-- 己方半场：从最靠前单位向后开放，底线列始终开放；
-- 敌方半场：只在已过中线的己方单位侧后方开放。
function M.deploy_cells(state, team)
    local result = {}
    local seen = {}
    local occupied = M.occupancy(state)
    local config = state.config
    local baselineX = team == Types.Team.Blue
        and config.playableMinX or config.playableMaxX

    local frontX = baselineX
    local found = false
    for i = 1, #state.units do
        local u = state.units[i]
        if Types.is_alive(u) and u.team == team then
            if not found then
                frontX = u.pos.x
                found = true
            elseif (team == Types.Team.Blue and u.pos.x > frontX)
                or (team == Types.Team.Red and u.pos.x < frontX) then
                frontX = u.pos.x
            end
        end
    end
    local frontInEnemyHalf = found and M.is_enemy_half(config, team, frontX)

    for x = config.playableMinX, config.playableMaxX do
        if M.is_own_half(config, team, x) then
            local open = x == baselineX or frontInEnemyHalf
                or (team == Types.Team.Blue and x <= frontX)
                or (team == Types.Team.Red and x >= frontX)
            if open then
                for y = config.minY, config.maxY do
                    local c = Types.coord(x, y)
                    local key = Types.coord_key(c)
                    if occupied[key] == nil and not seen[key] then
                        seen[key] = true
                        result[#result + 1] = c
                    end
                end
            end
        end
    end

    for i = 1, #state.units do
        local u = state.units[i]
        if Types.is_alive(u) and u.team == team
            and M.is_enemy_half(config, team, u.pos.x) then
            local backX = team == Types.Team.Blue and u.pos.x - 1 or u.pos.x + 1
            add_if_open(result, seen, occupied, config, team, Types.coord(backX, u.pos.y))
            add_if_open(result, seen, occupied, config, team, Types.coord(u.pos.x, u.pos.y - 1))
            add_if_open(result, seen, occupied, config, team, Types.coord(u.pos.x, u.pos.y + 1))
        end
    end
    return result
end

return M
