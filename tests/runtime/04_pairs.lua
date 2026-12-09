local t = {a = 1, b = 2, c = 3}
local keys = {}
for k, v in pairs(t) do
    keys[#keys + 1] = k
end
table.sort(keys)
print(table.concat(keys, ","))
