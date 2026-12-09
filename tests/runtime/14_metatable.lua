local proto = {greet = function()
    return "hi " .. self.name
end}
local obj = setmetatable({name = "bob"}, {__index = proto})
print(obj.greet())
print(getmetatable(obj).__index == proto)
