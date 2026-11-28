-- battle/battle_rules.lua
-- 核心规则：指令校验、状态变更、伤害、回合、胜负与预览。
-- 纯 Lua，没有 UnityEngine 依赖。

local Types = require("battle.types")
local Grid = require("battle.grid_rules")
local State = require("battle.battle_state")
local Cmd = require("battle.commands")

local M = {}

local function fail(s, message)
    return Cmd.fail(message, s.version)
end

local function compute_damage(attacker, target, tier, isMagic)
    local power = isMagic and Types.effective_magic_attack(attacker)
        or Types.effective_attack(attacker)
    local armor = isMagic and Types.effective_magic_resistance(target)
        or Types.effective_defense(target)
    local raw = power * math.max(1, tier)
    return math.max(1, raw - armor)
end

local function check_victory(s)
    if s.finished then return end
    if s.bases[Types.Team.Red].hp <= 0 then
        s.finished = true
        s.winner = Types.Team.Blue
    elseif s.bases[Types.Team.Blue].hp <= 0 then
        s.finished = true
        s.winner = Types.Team.Red
    end
end

local function apply_wetland_on_attack(s, attacker, target, result)
    local effect = State.find_row_effect(s, target.pos.y)
    if effect == nil or effect.kind ~= "wetland" then return end
    local water = attacker.skillId == "wetland"
        or attacker.damageType == Types.DamageType.Magical
    if not water then return end
    target.slow = 1
    local removed = false
    for i = #s.rowEffects, 1, -1 do
        if s.rowEffects[i] == effect then
            table.remove(s.rowEffects, i)
            removed = true
        end
    end
    if removed then
        result.events[#result.events + 1] = Cmd.event("slow", "Target slowed by wetland",
            target.unitId, target.pos)
    end
end

local function kill_if_dead(s, unit, result)
    if Types.is_alive(unit) then return end
    s.graveyard[unit.team][#s.graveyard[unit.team] + 1] = unit.cardId
    result.events[#result.events + 1] = Cmd.event("death", unit.name .. " died",
        unit.unitId, unit.pos)
end

local function apply_deploy(s, cmd)
    local cfg = s.config
    if s.deployUsed >= cfg.deployPerTurn then return fail(s, "Deploy quota used.") end
    if State.alive_count(s, cmd.team) >= cfg.maxUnitsPerTeam then
        return fail(s, "Unit limit reached.")
    end

    local def = cfg.cards[cmd.cardId]
    if def == nil then return fail(s, "Unknown card.") end
    if def.isHero and State.hero_count(s, cmd.team) >= cfg.maxHeroesPerTeam then
        return fail(s, "Hero limit reached.")
    end

    local hand = s.hand[cmd.team]
    local handIndex = nil
    for i = 1, #hand do
        if hand[i] == cmd.cardId then handIndex = i; break end
    end
    if handIndex == nil then return fail(s, "Card not in hand.") end

    local valid = false
    local cells = Grid.deploy_cells(s, cmd.team)
    for i = 1, #cells do
        if Types.coord_eq(cells[i], cmd.cell) then valid = true; break end
    end
    if not valid then return fail(s, "Cell is not a legal deploy cell.") end

    table.remove(hand, handIndex)
    local u = State.create_unit(s, cmd.team, def, cmd.cell)
    u.readyRound = s.round + 1
    s.units[#s.units + 1] = u
    s.deployUsed = s.deployUsed + 1

    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("deploy", "Deployed " .. def.name, u.unitId, cmd.cell)
    return r
end

local function apply_move(s, cmd)
    local u = State.find_unit(s, cmd.unitId)
    if u == nil or u.team ~= cmd.team or not Types.can_move(u) then
        return fail(s, "Unit cannot move.")
    end
    local reach = Grid.move_reachable(s, u)
    if reach[Types.coord_key(cmd.to)] == nil then
        return fail(s, "Target cell is not reachable.")
    end

    u.pos = { x = cmd.to.x, y = cmd.to.y }
    u.hasMoved = true
    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("move", "Moved to " .. Types.coord_tostring(cmd.to),
        u.unitId, cmd.to)
    return r
end

local function apply_attack(s, cmd)
    local a = State.find_unit(s, cmd.unitId)
    local d = State.find_unit(s, cmd.targetUnitId)
    if a == nil or a.team ~= cmd.team or not Types.can_act(a) then
        return fail(s, "Attacker cannot act.")
    end
    if d == nil or not Types.is_alive(d) or d.team == a.team then
        return fail(s, "Invalid target.")
    end
    if Grid.manhattan(a.pos, d.pos) > a.attackRange then
        return fail(s, "Target out of range.")
    end

    local damage = compute_damage(a, d, 1,
        a.damageType == Types.DamageType.Magical)
    d.hp = math.max(0, d.hp - damage)
    a.hasActed = true
    a.hasMoved = true

    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("attack",
        a.name .. " hits " .. d.name .. " for " .. damage, d.unitId, d.pos, damage)
    apply_wetland_on_attack(s, a, d, r)
    kill_if_dead(s, d, r)
    return r
end

local function apply_siege(s, cmd)
    local u = State.find_unit(s, cmd.unitId)
    if u == nil or u.team ~= cmd.team or not Types.can_act(u) then
        return fail(s, "Unit cannot act.")
    end
    if not Grid.is_enemy_half(s.config, u.team, u.pos.x) then
        return fail(s, "Siege requires being in enemy half.")
    end
    if not Grid.siege_reachable(s, u, u.attackRange) then
        return fail(s, "Base not reachable by DFS.")
    end

    local enemy = Types.opposite(u.team)
    local base = s.bases[enemy]
    base.hp = math.max(0, base.hp - u.siegeDamage)
    u.hasActed = true
    u.hasMoved = true

    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("siege",
        u.name .. " hits enemy base for " .. u.siegeDamage, u.unitId, u.pos, u.siegeDamage)
    return r
end

local function apply_skill(s, cmd)
    local u = State.find_unit(s, cmd.unitId)
    if u == nil or u.team ~= cmd.team or not Types.can_act(u) then
        return fail(s, "Unit cannot act.")
    end
    if u.skillId == nil or u.skillId == "" or u.skillId ~= cmd.skillId then
        return fail(s, "Unit does not know this skill.")
    end
    if cmd.count < 1 or cmd.count > 3 then return fail(s, "Mana tier must be 1-3.") end

    -- 所有会拒绝的校验都放在扣魔源之前
    if cmd.skillId == "wetland" then
        if u.hasMoved then return fail(s, "Wetland requires no move this turn.") end
        if cmd.target.y < s.config.minY or cmd.target.y > s.config.maxY then
            return fail(s, "Invalid row.")
        end
    else
        local targetCheck = State.unit_at(s, cmd.target)
        if targetCheck == nil or targetCheck.team == u.team then
            return fail(s, "Invalid skill target.")
        end
    end

    local q = s.mana[cmd.team]
    if not q:can_consume(cmd.color, cmd.count) then
        return fail(s, "Not enough contiguous mana.")
    end
    q:consume(cmd.color, cmd.count)

    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("mana", "Consumed " .. cmd.count .. " " .. cmd.color,
        u.unitId, u.pos, cmd.count)

    if cmd.skillId == "wetland" then
        State.remove_row_effects(s, cmd.target.y)
        local effect = {
            row = cmd.target.y,
            owner = cmd.team,
            kind = "wetland",
            expireRound = s.round + 1,
        }
        s.rowEffects[#s.rowEffects + 1] = effect
        r.events[#r.events + 1] = Cmd.event("row_effect",
            "Wetland applied to row " .. effect.row, u.unitId, cmd.target)
    elseif cmd.skillId == "fire_arrow" then
        local d = State.unit_at(s, cmd.target)
        local damage = compute_damage(u, d, cmd.count,
            u.damageType == Types.DamageType.Magical)
        d.hp = math.max(0, d.hp - damage)
        r.events[#r.events + 1] = Cmd.event("skill_damage", "Fire arrow " .. damage,
            d.unitId, d.pos, damage)
        if cmd.count == 3 then
            for i = 1, #s.units do
                local other = s.units[i]
                if Types.is_alive(other) and other.team ~= u.team and other.unitId ~= d.unitId
                    and Grid.is_adjacent(other.pos, d.pos) then
                    local splash = math.max(1, math.floor(damage / 2))
                    other.hp = math.max(0, other.hp - splash)
                    r.events[#r.events + 1] = Cmd.event("splash", "Splash " .. splash,
                        other.unitId, other.pos, splash)
                    kill_if_dead(s, other, r)
                end
            end
        end
        kill_if_dead(s, d, r)
    else
        local d = State.unit_at(s, cmd.target)
        local damage = compute_damage(u, d, cmd.count,
            u.damageType == Types.DamageType.Magical)
        d.hp = math.max(0, d.hp - damage)
        r.events[#r.events + 1] = Cmd.event("skill_damage", "Skill damage " .. damage,
            d.unitId, d.pos, damage)
        kill_if_dead(s, d, r)
    end

    u.hasActed = true
    u.hasMoved = true
    return r
end

local function apply_defend(s, cmd)
    local u = State.find_unit(s, cmd.unitId)
    if u == nil or u.team ~= cmd.team or not Types.can_act(u) then
        return fail(s, "Unit cannot act.")
    end
    u.guarding = true
    u.hasActed = true
    u.hasMoved = true

    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("defend", u.name .. " guards.",
        u.unitId, u.pos)
    return r
end

local function apply_atp_boost(s, cmd)
    local u = State.find_unit(s, cmd.unitId)
    if u == nil or u.team ~= cmd.team or not Types.can_act(u) then
        return fail(s, "Unit cannot act.")
    end
    u.atpBoost = (u.atpBoost or 0) + 1
    u.hasActed = true
    u.hasMoved = true

    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("atp_boost", u.name .. " ATP +1.",
        u.unitId, u.pos, u.atpBoost)
    return r
end

local function finish_by_base_ratio(s)
    local blue = s.bases[Types.Team.Blue].hp / s.bases[Types.Team.Blue].maxHp
    local red = s.bases[Types.Team.Red].hp / s.bases[Types.Team.Red].maxHp
    s.finished = true
    if blue > red then s.winner = Types.Team.Blue
    elseif red > blue then s.winner = Types.Team.Red
    else s.winner = nil end
    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("battle_end", "Round limit reached.")
    return r
end

local function apply_end_turn(s)
    local outgoing = s.turnTeam
    for i = 1, #s.units do
        local u = s.units[i]
        if u.team == outgoing and Types.is_alive(u) and u.slow > 0 then
            u.slow = u.slow - 1
        end
    end

    State.remove_expired_effects(s, s.round, outgoing)

    local incoming = Types.opposite(outgoing)
    s.turnTeam = incoming
    if incoming == Types.Team.Blue then
        s.round = s.round + 1
        if s.round > s.config.maxRounds then
            return finish_by_base_ratio(s)
        end
    end

    for i = 1, #s.units do
        local u = s.units[i]
        if u.team == incoming and Types.is_alive(u) then
            u.hasMoved = false
            u.hasActed = false
            u.guarding = false
            u.atpBoost = 0
            u.readyRound = math.max(0, u.readyRound - 1)
        end
    end

    State.draw(incoming, s)
    -- 每回合随机补充魔源（四色等概率）
    for i = 1, s.config.manaPerTurn do
        s.mana[incoming]:append(Types.random_mana_color(s.config))
    end

    s.deployUsed = 0
    s.phase = Types.Phase.Deploy

    local r = Cmd.ok(s.version)
    r.events[#r.events + 1] = Cmd.event("turn_start", "Turn starts for " .. incoming)
    return r
end

function M.apply(s, cmd)
    if s.finished then return fail(s, "Battle already finished.") end
    if cmd == nil then return fail(s, "Null command.") end
    if cmd.team ~= s.turnTeam then return fail(s, "Not this team's turn.") end

    local kind = cmd.kind
    local r
    if kind == "deploy" then r = apply_deploy(s, cmd)
    elseif kind == "move" then r = apply_move(s, cmd)
    elseif kind == "attack" then r = apply_attack(s, cmd)
    elseif kind == "siege" then r = apply_siege(s, cmd)
    elseif kind == "skill" then r = apply_skill(s, cmd)
    elseif kind == "defend" then r = apply_defend(s, cmd)
    elseif kind == "atp_boost" then r = apply_atp_boost(s, cmd)
    elseif kind == "end_turn" then r = apply_end_turn(s)
    else r = fail(s, "Unknown command type.") end

    if r.success then
        s.version = s.version + 1
        r.version = s.version
        check_victory(s)
        if s.finished then
            r.events[#r.events + 1] = Cmd.event("battle_end",
                "Battle finished. Winner: " .. tostring(s.winner))
        end
    end
    r.eventCount = #r.events
    return r
end

function M.preview(s, req)
    if req == nil then return Cmd.preview_fail("Null preview request.", s.version) end
    local p = Cmd.preview_ok(s.version)

    if req.kind == "deploy" then
        local cells = Grid.deploy_cells(s, req.team)
        for i = 1, #cells do p.cells[#p.cells + 1] = cells[i] end
        local hand = s.hand[req.team] or {}
        for i = 1, #hand do p.targets[#p.targets + 1] = hand[i] end
        p.summary = "Legal deploy cells and hand cards."
    elseif req.kind == "move" then
        local u = State.find_unit(s, req.unitId)
        if u == nil or u.team ~= req.team then
            return Cmd.preview_fail("Unit not found.", s.version)
        end
        local reach = Grid.move_reachable(s, u)
        for key, _ in pairs(reach) do
            local x, y = string.match(key, "^(-?%d+),(-?%d+)$")
            p.cells[#p.cells + 1] = Types.coord(tonumber(x), tonumber(y))
        end
        p.summary = "Reachable cells within " .. Types.effective_move_range(u) .. " steps."
    elseif req.kind == "attack" then
        local u = State.find_unit(s, req.unitId)
        if u == nil then return Cmd.preview_fail("Unit not found.", s.version) end
        local cfg = s.config
        for x = cfg.playableMinX, cfg.playableMaxX do
            for y = cfg.minY, cfg.maxY do
                local c = Types.coord(x, y)
                if Grid.manhattan(u.pos, c) <= u.attackRange then
                    p.cells[#p.cells + 1] = c
                end
            end
        end
        for i = 1, #s.units do
            local d = s.units[i]
            if Types.is_alive(d) and d.team ~= u.team
                and Grid.manhattan(u.pos, d.pos) <= u.attackRange then
                p.targets[#p.targets + 1] = d.unitId
            end
        end
        p.summary = "Attack range cells and attackable enemy units."
    elseif req.kind == "siege" then
        local u = State.find_unit(s, req.unitId)
        if u == nil then return Cmd.preview_fail("Unit not found.", s.version) end
        p.siegeReachable = Grid.is_enemy_half(s.config, u.team, u.pos.x)
            and Grid.siege_reachable(s, u, u.attackRange)
        p.summary = p.siegeReachable and "Base reachable." or "Base not reachable."
    elseif req.kind == "skill" then
        local u = State.find_unit(s, req.unitId)
        if u == nil then return Cmd.preview_fail("Unit not found.", s.version) end
        local run = s.mana[req.team]:first_run_count(req.color)
        for i = 1, math.min(3, run) do p.manaTiers[#p.manaTiers + 1] = i end
        for i = 1, #s.units do
            local d = s.units[i]
            if Types.is_alive(d) and d.team ~= u.team then
                p.targets[#p.targets + 1] = d.unitId
            end
        end
        p.summary = "Legal mana tiers and targets."
    else
        return Cmd.preview_fail("Unknown preview type.", s.version)
    end
    p.cellCount = #p.cells
    p.targetCount = #p.targets
    p.manaTierCount = #p.manaTiers
    return p
end

return M
