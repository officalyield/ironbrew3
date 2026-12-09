// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Text;
using Ironbrew3.Core;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Anti-hook / anti-<c>loadstring</c> layer.
///
/// The classic way to attack a virtualised script is to hook the functions its bootstrap trusts: wrap
/// <c>loadstring</c> or <c>load</c> so the decrypted chunk can be read, wrap <c>pcall</c>/<c>xpcall</c> to
/// see the VM's internal errors, or install a <c>debug</c> hook to sample the dispatcher. This module
/// makes the bootstrap refuse to run when any of that is in place.
///
/// Every check is written so that a plain Luau host still passes:
/// <list type="bullet">
/// <item>a function that does not exist on this host is skipped, never treated as an anomaly,</item>
/// <item>identity checks only compare against what the host should provide, and every probe runs inside
///   <c>pcall</c> so an unusual host raises a "unknown" result, not a violation,</item>
/// <item>the strict path (loadstring must be a C closure with no upvalues) activates only when
///   <c>loadstring</c>/<c>load</c> actually exists, which is Roblox and executor territory.</item>
/// </list>
/// </summary>
internal static class HookDefense
{
    public static bool Enabled => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER);

    /// <summary>
    /// Startup probe. Returns a Lua chunk that defines <c>ib_hook_defense()</c>, a function returning
    /// <c>true</c> when the environment looks clean.
    /// </summary>
    public static string Build()
    {
        var builder = new StringBuilder();

        builder.Append(@"
local function ib_is_c_function(fn)
    if type(fn) ~= 'function' then
        return nil
    end
    local ok, source = pcall(debug.info, fn, 's')
    if not ok then
        return nil
    end
    return source == '[C]'
end

local function ib_upvalue_count(fn)
    local ok, count = pcall(debug.info, fn, 'u')
    if ok and type(count) == 'number' then
        return count
    end
    return nil
end

local function ib_is_lua_closure(fn)
    -- A Lua closure reports its chunk as its source; a builtin reports '[C]'.
    local ok, source = pcall(debug.info, fn, 's')
    if not ok or type(source) ~= 'string' then
        return nil
    end
    return source ~= '[C]'
end

local function ib_hook_defense()
    -- 1. Executor / script-hub function hooks: their presence alone is the anomaly.
    local hookNames = {
        'hookfunction', 'hookfunc', 'replaceclosure', 'newcclosure', 'getrawmetatable',
        'setreadonly', 'checkcaller', 'isexecutorclosure', 'iscclosure', 'getnamecallmethod',
        'hookmetamethod', 'clonefunction', 'getscriptclosure'
    }

    for _, hookName in hookNames do
        if getfenv and getfenv()[hookName] ~= nil then
            return false
        elseif _G and _G[hookName] ~= nil then
            return false
        end
    end

    -- 2. loadstring / load: the exact target of the attack this module is named after.
    local loaders = { ib_env_get(""\108\111\097\100\115\116\114\105\110\103""), ib_env_get(""\108\111\097\100"") }

    for _, loader in loaders do
        if loader ~= nil then
            if type(loader) ~= 'function' then
                return false
            end

            -- A wrapped loadstring is a Lua closure; the builtin is a C closure.
            if ib_is_lua_closure(loader) == true then
                return false
            end

            -- The builtin has no upvalues; a closure produced by newcclosure/closure wrapping does.
            local upvalues = ib_upvalue_count(loader)
            if upvalues ~= nil and upvalues > 0 then
                return false
            end

            local text = tostring(loader)
            if type(text) == 'string' and string.find(text, 'builtin') == nil and ib_is_c_function(loader) ~= true then
                return false
            end
        end
    end

    -- 3. Interpreter primitives the bootstrap depends on must still be the host's builtins.
    local primitives = { ib_env_get(""\112\099\097\108\108""), ib_env_get(""\120\112\099\097\108\108""), ib_env_get(""\103\101\116\102\101\110\118""), ib_env_get(""\115\101\116\102\101\110\118""), ib_env_get(""\100\101\098\117\103\046\105\110\102\111""), ib_env_get(""\099\111\114\111\117\116\105\110\101\046\119\114\097\112"") }

    for _, primitive in pairs(primitives) do
        if primitive ~= nil and type(primitive) == 'function' then
            if ib_is_lua_closure(primitive) == true then
                return false
            end
        end
    end

    -- 4. Metatable locking must still be honoured. Same idea as the Luraph V14.7 probe on Instances:
    --    an environment that ignores __metatable is an environment that can patch our carrier.
    local probeMeta = {}
    if getmetatable(setmetatable({}, { __metatable = probeMeta })) ~= probeMeta then
        return false
    end

    -- 5. A debug hook means someone is sampling our dispatcher.
    if debug and debug.gethook then
        local ok, hook = pcall(debug.gethook)
        if ok and hook ~= nil then
            return false
        end
    end

    return true
end
");

        return builder.ToString();
    }

    /// <summary>
    /// Cheap re-check placed in the dispatch loop. It must not depend on any outer local: the
    /// Modulizer hoists the entry body into its own function, so a probe declared there is invisible
    /// from the dispatcher (the earlier `pcall(ib_hook_defense)` resolved nil, pcall(nil) returns false
    /// and every build poisoned itself at the first re-check). Globals resolve everywhere, so the
    /// probe is written against globals only and inlines the two cheapest checks.
    /// </summary>
    public static string DispatchHook(int interval, string trapName) => $@"
        ib_hook_ticks = (ib_hook_ticks or 0) + 1
        if ib_hook_ticks % {interval} == 0 then
            if debug and debug.gethook then
                local ib_hook_ok, ib_hook_value = pcall(debug.gethook)
                if ib_hook_ok and ib_hook_value ~= nil then
                    {trapName} = ({trapName} or 0) + 1
                end
            end
            if getfenv then
                local ib_hook_ok, ib_hook_env = pcall(getfenv)
                if ib_hook_ok and type(ib_hook_env) == 'table' then
                    if ib_hook_env.hookfunction or ib_hook_env.newcclosure or ib_hook_env.replaceclosure then
                        {trapName} = ({trapName} or 0) + 1
                    end
                end
            end
        end
";

    public const string Declarations = @"
local ib_hook_ticks = 0
";
}
