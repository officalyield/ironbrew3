-- Roblox-style call shapes: game/Instance stubs so the fast path markers are exercised
local Instance = {new = function(class, props)
    local obj = {ClassName = class}
    for k, v in pairs(props or {}) do obj[k] = v end
    return obj
end}
local part = Instance.new("Part", {Name = "Baseplate"})
print(part.ClassName, part.Name)
