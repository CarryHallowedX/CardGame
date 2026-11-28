-- battle/types.lua
-- 纯 Lua 战斗规则：枚举、坐标工具、配置与卡牌定义。
-- 不依赖 UnityEngine，可直接运行在任何 Lua 5.3+ 解释器上。

local M = {}

M.Team = { Blue = "blue", Red = "red" }
-- 四种魔源：土(褐) / 火(红) / 风(青绿) / 水(蓝)
M.ManaColor = {
    Earth = "earth",
    Fire = "fire",
    Wind = "wind",
    Water = "water",
}

-- 魔源颜色对应的球体颜色，供 UI 层取色（纯数据，不依赖 UnityEngine）
M.ManaColorRgb = {
    earth = { r = 0.45, g = 0.33, b = 0.22 },  -- 褐
    fire = { r = 0.90, g = 0.24, b = 0.22 },   -- 红
    wind = { r = 0.20, g = 0.78, b = 0.62 },   -- 青绿
    water = { r = 0.28, g = 0.55, b = 0.95 },  -- 蓝
}

-- 随机生成候选池：四色等概率
M.ManaColorList = {
    M.ManaColor.Earth, M.ManaColor.Fire, M.ManaColor.Wind, M.ManaColor.Water,
}

-- 从候选池随机取一个颜色。
-- config.rng(n) 可注入返回 1..n 的随机函数（用来自检复现），默认 math.random。
function M.random_mana_color(config)
    local pool = (config ~= nil and config.manaColors) or M.ManaColorList
    local rng = (config ~= nil and config.rng) or math.random
    return pool[rng(#pool)]
end
M.Phase = { Deploy = "deploy", FreeAction = "free_action", Ended = "ended" }
M.DamageType = { Physical = "physical", Magical = "magical" }

function M.opposite(team)
    if team == M.Team.Blue then return M.Team.Red end
    return M.Team.Blue
end

function M.coord(x, y)
    return { x = x, y = y }
end

function M.coord_eq(a, b)
    return a ~= nil and b ~= nil and a.x == b.x and a.y == b.y
end

function M.coord_key(c)
    return tostring(c.x) .. "," .. tostring(c.y)
end

function M.coord_tostring(c)
    return "(" .. c.x .. "," .. c.y .. ")"
end

function M.is_alive(u)
    return u ~= nil and u.hp > 0
end

function M.can_act(u)
    return M.is_alive(u) and u.readyRound <= 0 and not u.hasActed
end

function M.can_move(u)
    return M.is_alive(u) and u.readyRound <= 0 and not u.hasMoved and not u.hasActed
end

function M.effective_move_range(u)
    return math.max(0, u.moveRange - u.slow)
end

-- 当前生效物攻：基础物攻 + ATP 提升
function M.effective_attack(u)
    return u.attack + (u.atpBoost or 0)
end

-- 当前生效防御：基础防御 + 防御姿态
function M.effective_defense(u)
    return u.defense + (u.guarding and 1 or 0)
end

function M.effective_magic_attack(u)
    return u.magicAttack + (u.atpBoost or 0)
end

function M.effective_magic_resistance(u)
    return u.magicResistance + (u.guarding and 1 or 0)
end

local function card(id, name, isHero, skillId)
    return {
        id = id,
        name = name,
        isHero = isHero,
        -- 暂定数值：全角色 10 血 / 1 物攻 / 0 魔攻 / 0 防御 / 0 魔抗
        maxHp = 10,
        attack = 1,
        magicAttack = 0,
        defense = 0,
        magicResistance = 0,
        moveRange = 2,
        attackRange = 2,
        siegeDamage = 1,
        damageType = M.DamageType.Physical,
        skillId = skillId,
    }
end

function M.create_config()
    local c = {
        playableMinX = 1,
        playableMaxX = 6,
        minY = 1,
        maxY = 5,
        baseHp = 100,
        -- 魔源队列：上限 10；开局 5 个；之后每回合 +2
        manaCapacity = 10,
        manaInitialCount = 5,
        manaPerTurn = 2,
        maxUnitsPerTeam = 5,
        maxHeroesPerTeam = 1,
        deployPerTurn = 1,
        maxRounds = 10,
        -- 魔源随机生成：四色等概率，开局 5 个、每回合 +2
        manaColors = M.ManaColorList,
        cards = {},
        blueDeck = {},
        redDeck = {},
        blueStart = {},
        redStart = {},
    }

    c.cards.shield = card("shield", "盾兵", false)
    c.cards.spear = card("spear", "枪兵", false)
    c.cards.archer = card("archer", "弩兵", false)
    c.cards.scout = card("scout", "斥候", false)
    c.cards.water_hero = card("water_hero", "水系英雄", true, "wetland")
    c.cards.fire_hero = card("fire_hero", "火系英雄", true, "fire_arrow")
    c.cards.earth_charm = card("earth_charm", "土系护符", false, "add_earth")

    local deck = { "shield", "shield", "spear", "scout", "archer",
        "water_hero", "fire_hero", "earth_charm" }
    for i = 1, #deck do
        c.blueDeck[i] = deck[i]
        c.redDeck[i] = deck[i]
    end

    c.blueStart = { "shield", "spear" }
    c.redStart = { "shield", "archer" }
    return c
end

return M
