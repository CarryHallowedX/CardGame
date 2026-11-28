-- battle/init.lua
-- 规则层统一入口。require("battle.init") 后即可 new_session()。

local M = {
    types = require("battle.types"),
    manaQueue = require("battle.mana_queue"),
    gridRules = require("battle.grid_rules"),
    state = require("battle.battle_state"),
    commands = require("battle.commands"),
    rules = require("battle.battle_rules"),
    enemyAI = require("battle.enemy_ai"),
    session = require("battle.battle_session"),
}

function M.new_session()
    return M.session.new(M.types.create_config())
end

function M.new_session_with_config(config)
    return M.session.new(config)
end

return M
