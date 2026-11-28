-- battle/commands.lua
-- 指令构造与结果/事件工厂。协议字段与 C# 版保持一致，
-- 便于未来 WebSocket 直接传 JSON 映射。

local M = {}

local function base(cmdId, team, expectedVersion, kind)
    return {
        commandId = cmdId,
        team = team,
        expectedVersion = expectedVersion,
        kind = kind,
    }
end

function M.deploy(cmdId, team, version, cardId, cell)
    local c = base(cmdId, team, version, "deploy")
    c.cardId = cardId
    c.cell = { x = cell.x, y = cell.y }
    return c
end

function M.move(cmdId, team, version, unitId, to)
    local c = base(cmdId, team, version, "move")
    c.unitId = unitId
    c.to = { x = to.x, y = to.y }
    return c
end

function M.attack(cmdId, team, version, unitId, targetUnitId)
    local c = base(cmdId, team, version, "attack")
    c.unitId = unitId
    c.targetUnitId = targetUnitId
    return c
end

function M.siege(cmdId, team, version, unitId)
    local c = base(cmdId, team, version, "siege")
    c.unitId = unitId
    return c
end

function M.skill(cmdId, team, version, unitId, skillId, target, color, count)
    local c = base(cmdId, team, version, "skill")
    c.unitId = unitId
    c.skillId = skillId
    c.target = { x = target.x, y = target.y }
    c.color = color
    c.count = count
    return c
end

function M.defend(cmdId, team, version, unitId)
    local c = base(cmdId, team, version, "defend")
    c.unitId = unitId
    return c
end

function M.atp_boost(cmdId, team, version, unitId)
    local c = base(cmdId, team, version, "atp_boost")
    c.unitId = unitId
    return c
end

function M.end_turn(cmdId, team, version)
    return base(cmdId, team, version, "end_turn")
end

function M.event(typ, message, unitId, cell, value)
    return {
        type = typ,
        message = message,
        unitId = unitId,
        cell = cell,
        value = value or 0,
    }
end

function M.ok(version)
    return { success = true, version = version, events = {}, eventCount = 0 }
end

function M.fail(error, version)
    return { success = false, error = error, version = version, events = {}, eventCount = 0 }
end

function M.preview_request(team, kind, fields)
    local r = { team = team, kind = kind }
    if fields ~= nil then
        for k, v in pairs(fields) do r[k] = v end
    end
    return r
end

function M.preview_ok(version)
    return {
        success = true,
        version = version,
        cells = {},
        targets = {},
        manaTiers = {},
        cellCount = 0,
        targetCount = 0,
        manaTierCount = 0,
        siegeReachable = false,
        summary = "",
    }
end

function M.preview_fail(error, version)
    return { success = false, error = error, version = version }
end

return M
