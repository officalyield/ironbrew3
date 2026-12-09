local function mk(n)
    return function(x)
        return x + n
    end
end
local add5 = mk(5)
print(add5(10))
print(mk(2)(3))
