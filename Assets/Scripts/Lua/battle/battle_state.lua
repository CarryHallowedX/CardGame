-- battle/battle_state.lua
-- 对局状态：单位、据点、魔源、手牌/牌库、行效果。

local Types = require("battle.types")
local ManaQueue = require("battle.mana_queue")

local M = {}

local function new_base(team, hp)
    return { team = team, hp = hp, maxHp = hp }
end

function M.create(config)
    local s = {
        config = config,
        version = 0,
        round = 1,
        turnTeam = Types.Team.Blue,
        phase = Types.Phase.Deploy,
        finished = false,
        winner = nil,
        deployUsed = 0,
        nextUnitSeq = 1,
        units = {},
        bases = {},
        mana = {},
        deck = {},
        hand = {},
        graveyard = {},
        rowEffects = {},
    }

    s.bases[Types.Team.Blue] = new_base(Types.Team.Blue, config.baseHp)
    s.bases[Types.Team.Red] = new_base(Types.Team.Red, config.baseHp)
    s.mana[Types.Team.Blue] = ManaQueue.new(config.manaCapacity)
    s.mana[Types.Team.Red] = ManaQueue.new(config.manaCapacity)

    local function copy_array(src)
        local out = {}
        for i = 1, #src do out[i] = src[i] end
        return out
    end

    s.deck[Types.Team.Blue] = copy_array(config.blueDeck)
    s.deck[Types.Team.Red] = copy_array(config.redDeck)
    s.hand[Types.Team.Blue] = {}
    s.hand[Types.Team.Red] = {}
    s.graveyard[Types.Team.Blue] = {}
    s.graveyard[Types.Team.Red] = {}

    for _ = 1, 4 do
        M.draw(Types.Team.Blue, s)
        M.draw(Types.Team.Red, s)
    end

    -- 开局各 5 个魔源，四色随机生成；之后每回合按 manaPerTurn 随机补充。
    local initialMana = config.manaInitialCount or config.manaPerTurn
    for i = 1, initialMana do
        s.mana[Types.Team.Blue]:append(Types.random_mana_color(config))
        s.mana[Types.Team.Red]:append(Types.random_mana_color(config))
    end

    M.place_starting_units(s, Types.Team.Blue, config.blueStart, 2)
    M.place_starting_units(s, Types.Team.Red, config.redStart, 5)
    return s
end

function M.place_starting_units(s, team, cards, x)
    local y = 1
    for i = 1, #cards do
        local def = s.config.cards[cards[i]]
        if def ~= nil then
            local unit = M.create_unit(s, team, def, Types.coord(x, y))
            s.units[#s.units + 1] = unit
            y = y + 2
        end
    end
end

function M.create_unit(s, team, def, pos)
    local unitId = "u" .. s.nextUnitSeq
    s.nextUnitSeq = s.nextUnitSeq + 1
    return {
        unitId = unitId,
        cardId = def.id,
        name = def.name,
        team = team,
        pos = { x = pos.x, y = pos.y },
        hp = def.maxHp,
        maxHp = def.maxHp,
        attack = def.attack,
        magicAttack = def.magicAttack or 0,
        defense = def.defense,
        magicResistance = def.magicResistance or 0,
        moveRange = def.moveRange,
        attackRange = def.attackRange,
        siegeDamage = def.siegeDamage,
        damageType = def.damageType,
        isHero = def.isHero,
        skillId = def.skillId,
        hasMoved = false,
        hasActed = false,
        guarding = false,
        atpBoost = 0,
        readyRound = 0,
        slow = 0,
    }
end

function M.draw(team, s)
    local deck = s.deck[team]
    if #deck == 0 then return false end
    local cardId = table.remove(deck, 1)
    s.hand[team][#s.hand[team] + 1] = cardId
    return true
end

function M.find_unit(s, unitId)
    for i = 1, #s.units do
        if s.units[i].unitId == unitId then return s.units[i] end
    end
    return nil
end

function M.unit_at(s, c)
    for i = 1, #s.units do
        local u = s.units[i]
        if Types.is_alive(u) and Types.coord_eq(u.pos, c) then return u end
    end
    return nil
end

function M.alive_count(s, team)
    local n = 0
    for i = 1, #s.units do
        local u = s.units[i]
        if Types.is_alive(u) and u.team == team then n = n + 1 end
    end
    return n
end

function M.hero_count(s, team)
    local n = 0
    for i = 1, #s.units do
        local u = s.units[i]
        if Types.is_alive(u) and u.team == team and u.isHero then n = n + 1 end
    end
    return n
end

function M.find_row_effect(s, row)
    for i = #s.rowEffects, 1, -1 do
        if s.rowEffects[i].row == row then return s.rowEffects[i] end
    end
    return nil
end

-- 按 row 移除全部行效果；返回是否移除了至少一个
function M.remove_row_effects(s, row)
    local removed = false
    for i = #s.rowEffects, 1, -1 do
        if s.rowEffects[i].row == row then
            table.remove(s.rowEffects, i)
            removed = true
        end
    end
    return removed
end

-- 移除过期且属于指定阵营的行效果
function M.remove_expired_effects(s, round, owner)
    for i = #s.rowEffects, 1, -1 do
        local e = s.rowEffects[i]
        if e.expireRound <= round and e.owner == owner then
            table.remove(s.rowEffects, i)
        end
    end
end

function M.clone_unit(u)
    local out = {}
    for k, v in pairs(u) do out[k] = v end
    out.pos = { x = u.pos.x, y = u.pos.y }
    return out
end

return M
