-- battle/mana_queue.lua
-- 有序魔源队列。
-- 消耗规则：找到第一个指定颜色的球，只移除从那里开始的连续同色段；
-- 移除中间段后两侧自动相邻，同色段自然合并。

local M = {}

local Queue = {}
Queue.__index = Queue

function M.new(capacity)
    return setmetatable({ items = {}, capacity = capacity }, Queue)
end

function Queue:append(color)
    if #self.items >= self.capacity then return false end
    self.items[#self.items + 1] = color
    return true
end

-- 返回 1 基下标；未找到返回 0
function Queue:find_first(color)
    for i = 1, #self.items do
        if self.items[i] == color then return i end
    end
    return 0
end

function Queue:first_run_count(color)
    local start = self:find_first(color)
    if start == 0 then return 0 end
    local count = 0
    for i = start, #self.items do
        if self.items[i] ~= color then break end
        count = count + 1
    end
    return count
end

function Queue:can_consume(color, count)
    return count > 0 and self:first_run_count(color) >= count
end

function Queue:consume(color, count)
    local start = self:find_first(color)
    if start == 0 or count <= 0 then return false end
    if self:first_run_count(color) < count then return false end
    for _ = 1, count do
        table.remove(self.items, start)
    end
    return true
end

function Queue:clear()
    self.items = {}
end

function Queue:snapshot()
    local out = {}
    for i = 1, #self.items do
        out[i] = self.items[i]
    end
    return out
end

function Queue:count()
    return #self.items
end

return M
