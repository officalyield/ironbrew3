local t = {3, 1, 2}
table.sort(t)
table.insert(t, 4)
table.insert(t, 1, 0)
print(table.concat(t, " "))
print(#t, t[5])
print(table.unpack(t))
