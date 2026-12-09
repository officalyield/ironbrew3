local function outer()
    local out = 0
    local function inner()
        out = out + 1
        return out
    end
    return inner
end
local f = outer()
print(f(), f())
