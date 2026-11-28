-- battle/battle_session.lua
-- 权威对局会话：指令串行化、版本校验、按 commandId 去重、快照生成。

local Types = require("battle.types")
local State = require("battle.battle_state")
local Rules = require("battle.battle_rules")
local EnemyAI = require("battle.enemy_ai")
local Cmd = require("battle.commands")

local M = {}

local Session = {}
Session.__index = Session

function M.new(config)
    return setmetatable({
        state = State.create(config),
        processed = {},
    }, Session)
end

function Session:execute(cmd)
    if cmd == nil then
        return Cmd.fail("Null command.", self.state.version)
    end
    if cmd.commandId ~= nil and cmd.commandId ~= "" then
        local cached = self.processed[cmd.commandId]
        if cached ~= nil then
            local copy = {}
            for k, v in pairs(cached) do copy[k] = v end
            copy.events = {}
            for i = 1, #cached.events do copy.events[i] = cached.events[i] end
            return copy
        end
    end
    if cmd.expectedVersion ~= self.state.version then
        return Cmd.fail("State version mismatch.", self.state.version)
    end
    if cmd.team ~= self.state.turnTeam then
        return Cmd.fail("Not the acting team.", self.state.version)
    end

    local result = Rules.apply(self.state, cmd)
    if result.success and cmd.commandId ~= nil and cmd.commandId ~= "" then
        self.processed[cmd.commandId] = result
    end
    return result
end

function Session:preview(req)
    if req == nil then
        return Cmd.preview_fail("Null preview request.", self.state.version)
    end
    return Rules.preview(self.state, req)
end

-- 当前行动方是红方时运行敌方行为树；蓝方回合不自动行动。
-- 红方单位行动完毕后必须由规则层自动结束回合，否则 turnTeam 会一直停在 red，
-- 玩家第二回合的所有指令都会被 "Not this team's turn." 拒绝。
function Session:run_enemy_ai()
    if self.state.finished or self.state.turnTeam ~= Types.Team.Red then
        return Cmd.ok(self.state.version)
    end

    local result = EnemyAI.run_team(self.state, Types.Team.Red)
    if not self.state.finished and self.state.turnTeam == Types.Team.Red then
        local endResult = Rules.apply(self.state,
            Cmd.end_turn(nil, Types.Team.Red, self.state.version))
        if endResult.success then
            for i = 1, #endResult.events do
                result.events[#result.events + 1] = endResult.events[i]
            end
            result.eventCount = #result.events
            result.version = endResult.version
        end
    end
    return result
end

function Session:get_snapshot(viewer)
    local s = self.state
    local snap = {
        version = s.version,
        round = s.round,
        turnTeam = s.turnTeam,
        phase = s.phase,
        finished = s.finished,
        winner = s.winner,
        units = {},
        baseHp = {},
        mana = {},
        handCount = {},
        rowEffects = {},
        unitCount = #s.units,
        rowEffectCount = #s.rowEffects,
    }

    for i = 1, #s.units do
        snap.units[i] = State.clone_unit(s.units[i])
    end

    snap.baseHp[Types.Team.Blue] = s.bases[Types.Team.Blue].hp
    snap.baseHp[Types.Team.Red] = s.bases[Types.Team.Red].hp
    snap.mana[viewer] = s.mana[viewer]:snapshot()
    snap.manaCount = #snap.mana[viewer]
    snap.handCount[viewer] = #s.hand[viewer]
    for i = 1, #s.rowEffects do
        local e = s.rowEffects[i]
        snap.rowEffects[i] = {
            row = e.row, owner = e.owner, kind = e.kind, expireRound = e.expireRound,
        }
    end
    return snap
end

-- 本地传输就是 Session 本身：两者共享 execute / preview / get_snapshot 方法名。
-- 未来接 WebSocket 时，只需提供一个实现同样方法名的对象。
M.LocalBattleTransport = M

return M
