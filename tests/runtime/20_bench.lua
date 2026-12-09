local function work(n)
    local acc = 0
    for i = 1, n do
        acc = acc + (i * 3) % 7
    end
    return acc
end
print(work(1000))
