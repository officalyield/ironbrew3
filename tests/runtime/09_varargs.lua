local function count(...)
    return select('#', ...)
end
local function sum(...)
    local t = {...}
    local s = 0
    for i = 1, #t do s = s + t[i] end
    return s
end
print(count(1, nil, 3), sum(1, 2, 3, 4))
