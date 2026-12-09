local modules = {
    utils = {double = function(x) return x * 2 end},
}
local function require(name) return modules[name] end
print(require("utils").double(21))
