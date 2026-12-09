local ok, err = pcall(function()
    error("boom")
end)
print(ok, tostring(err):match("boom") ~= nil)
