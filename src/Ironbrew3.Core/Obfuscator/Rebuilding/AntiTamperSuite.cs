// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Text;
using Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Multi layer anti-tamper integration.
///
/// The three reference modules (see <see cref="AntiTamperTemplates"/>) are shipped inside the entry
/// closure; this class only decides <em>when</em> each one can run and how a violation is punished:
///
///  * <c>MoonVeil</c> (game / Enum / metatable probing, trace integrity),
///  * <c>LuraphV15</c> (debug.info, xpcall, IEEE-754 precision plus the complete UDim2 / Vector2 /
///    Path2D floating point suite),
///  * <c>LuraphV14.7</c> (builtin pinning, normalized error comparison, task/loadstring checks),
///  * plus host independent IEEE-754 and debug hook probes that run everywhere,
///  * plus a Luraph style builtin pinning table: the host functions the bootstrap trusts are captured
///    once and their identity is re-checked at every checkpoint.
///
/// Punishment is silent, as Luraph does it (<c>while true do</c>) but without freezing the host: a
/// violation only raises the closure scoped poison flag. The dispatcher sees it on its next tick and
/// derails with a corrupted opcode key / constant pool, returning nothing. No error text, no traceback,
/// no "Ironbrew" banner is ever produced for a reverse engineer to read.
///
/// Plain Luau (the validation host) has no <c>game</c>/<c>Instance</c>/<c>UDim2</c>/<c>Path2D</c>,
/// so the Roblox specific modules are skipped there instead of trapping a legitimate runtime.
/// </summary>
internal static class AntiTamperSuite
{
    public static bool Enabled => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER);

    /// <summary>Number of independent execution points that re-check the environment.</summary>
    public static int CheckpointCount { get; private set; } = 4;

    /// <summary>Host functions pinned at load time and re-verified at every checkpoint.</summary>
    private static readonly string[] PinnedBuiltins =
    [
        "pcall", "xpcall", "error", "setmetatable", "getmetatable", "rawget", "rawset", "rawequal",
        "select", "tonumber", "tostring", "type", "next", "pairs", "ipairs", "unpack",
        "string.byte", "string.char", "string.sub", "string.find", "string.format", "string.gsub",
        "table.insert", "table.concat", "table.unpack", "math.floor", "coroutine.resume", "coroutine.yield"
    ];

    /// <summary>
    /// Name of the resolver that turns a byte-escaped name into the host function it names.
    /// Emitted at the top of the prologue so the pin tables below do not spell out
    /// <c>pcall, xpcall, string.byte, coroutine.yield, ...</c> for a reader.
    /// </summary>
    private const string Resolver = "ib_env_get";

    private static string ResolverSource() => $@"
local function {Resolver}(s)
    local v = (getfenv and getfenv()) or _G
    local i = 1
    while true do
        local d = s:find('.', i, true)
        local k = s:sub(i, d and d - 1)
        v = v and v[k]
        if not d then break end
        i = d + 1
    end
    return v
end
";

    private static string PinTable(string name, string indent)
    {
        var builder = new StringBuilder();
        builder.Append(indent).Append("local ").Append(name).Append(" = { ");
        for (var i = 0; i < PinnedBuiltins.Length; i++)
        {
            if (i > 0) builder.Append(", ");
            builder.Append($"{Resolver}({StringLiteralEscaper.Escape(PinnedBuiltins[i])})");
        }
        builder.Append(" }\n");
        return builder.ToString();
    }

    public static string Build(string trapName, string trapFunction)
    {
        var builder = new StringBuilder();

        /* The poison primitive. It only flips the closure scoped flag the dispatcher reads; nothing is
           printed and nothing is thrown, so a hooked pcall/error never sees a message. */
        var pinTable = Ib3Random.RandomIdentifier(4);
        var pinCheck = Ib3Random.RandomIdentifier(4);
        var pinNow = Ib3Random.RandomIdentifier(3);
        var pinIndex = Ib3Random.RandomIdentifier(1);
        var platform = Ib3Random.RandomIdentifier(4);

        builder.Append($@"
local function {trapFunction}()
    {trapName} = ({trapName} or 0) + 1
end
");
        builder.Append(ResolverSource());

        /* Builtin pinning (Luraph V14.7): capture the host functions once, compare identity later. */
        builder.Append(PinTable(pinTable, ""));
        builder.Append($@"
local function {pinCheck}()
{PinTable(pinNow, "    ")}
    for {pinIndex} = 1, #{pinTable} do
        if {pinNow}[{pinIndex}] ~= {pinTable}[{pinIndex}] then
            {trapFunction}()
            return false
        end
    end
    return true
end
");

        builder.Append($@"
local {platform} = false
if game ~= nil and Enum ~= nil and Instance ~= nil then
    {platform} = true
end
");

        /* Anti-hook / anti-loadstring layer: it reports a dirty environment. Host independent: a plain
           Luau host has no loadstring, so the strict path is skipped.

           The definition lives here, in the prologue, because the prologue is attached after every
           AST rewriter. The dispatcher's periodic re-check does not call this function (an upvalue that
           far out is not stable through the Modulizer); it runs a compact global-only probe instead
           (HookDefense.DispatchHook). */
        builder.Append(HookDefense.Build());
        builder.Append($@"
if not {pinCheck}() then
    {trapFunction}()
end

local ib_hook_ok, ib_hook_clean = pcall(ib_hook_defense)
if not ib_hook_ok or not ib_hook_clean then
    {trapFunction}()
end
");

        /* Host independent probes: float precision and debug hooks. */
        builder.Append(AntiTamperTemplates.PrecisionProbe);
        builder.Append($@"
local ib_probe_ok, ib_probe_value = pcall(function()
    return ib_fp_probe() and ib_hook_probe()
end)

if not ib_probe_ok or ib_probe_value ~= true then
    {trapFunction}()
end
");

        /* IB3_AT narrows the suite while debugging (probe, m1, m2, m3, all). */
        var parts = (Environment.GetEnvironmentVariable("IB3_AT") ?? "all").ToLowerInvariant();
        var includeModules = parts is "all" or "modules" or "m1" or "m2" or "m3";
        var includeM1 = parts is "all" or "modules" or "m1";
        var includeM2 = parts is "all" or "modules" or "m2";
        var includeM3 = parts is "all" or "modules" or "m3";

        if (!includeModules)
            return Emit(builder.ToString(), trapFunction);

        /* Roblox only modules. Each runs in its own protected scope; a violation poisons silently. */
        builder.Append($@"
if {platform} then
    local ib_at1_ok = pcall(function()
");
        if (includeM1) builder.Append(AntiTamperTemplates.MoonVeil);
        builder.Append($@"
    end)

    if not ib_at1_ok then
        {trapFunction}()
    end

    local ib_at2_ok = pcall(function()
");
        if (includeM2) builder.Append(AntiTamperTemplates.LuraphV15);
        builder.Append($@"
    end)

    if not ib_at2_ok then
        {trapFunction}()
    end

    local ib_at3_ok = pcall(function()
");
        if (includeM3) builder.Append(AntiTamperTemplates.LuraphV14);
        builder.Append($@"
    end)

    if not ib_at3_ok then
        {trapFunction}()
    end
end
");

        return Emit(builder.ToString(), trapFunction);
    }

    private static string Emit(string body, string trapFunction)
    {
        /* The modules carry {TRAP} where the reference samples raised a descriptive error; every one
           of them becomes the silent poison primitive. */
        var result = body.Replace("{TRAP}", trapFunction + "()");

        if (Environment.GetEnvironmentVariable("IB3_DUMP_AT") is { Length: > 0 } dumpPath)
            File.WriteAllText(dumpPath, result);

        return result;
    }

    /// <summary>
    /// Cheap environment re-check used at several points inside the dispatch loop, so patching the
    /// startup check out of the script is not enough. A violation raises the poison flag the
    /// dispatcher reads on the same tick; nothing is printed.
    /// </summary>
    public static string DispatchHook(int interval, string trapName) => $@"
        ib_at_ticks = ib_at_ticks + 1
        if ib_at_ticks % {interval} == 0 then
            if debug and debug.gethook then
                local ib_hook_ok, ib_hook_value = pcall(debug.gethook)
                if ib_hook_ok and ib_hook_value ~= nil then
                    {trapName} = ({trapName} or 0) + 1
                end
            end
        end
";

    public const string Declarations = @"
local ib_at_ticks = 0
";
}
