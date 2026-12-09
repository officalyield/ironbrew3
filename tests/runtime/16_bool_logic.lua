local function classify(x)
    if x and x > 10 or x == -1 then
        return "big"
    elseif not x then
        return "nil"
    end
    return "small"
end
print(classify(20), classify(5), classify(nil), classify(-1))
