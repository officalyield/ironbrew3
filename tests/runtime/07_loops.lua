local total = 0
for i = 1, 10 do
    if i % 2 == 0 then
        total = total + i
    else
        total = total - 1
    end
end
local n = 0
while n < 5 do
    n = n + 1
end
repeat
    n = n - 1
until n == 0
print(total, n)
