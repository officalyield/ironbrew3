// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Text;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Multi layer anti-tamper integration.
///
/// The three reference modules (see <see cref="AntiTamperTemplates"/>) are shipped verbatim; this
/// class only decides <em>when</em> each one can run and how a violation is punished:
///
///  * <c>MoonVeil</c> (game / Enum / metatable probing, trace integrity),
///  * <c>LuraphV15</c> (debug.info, xpcall, IEEE-754 precision plus the complete UDim2 / Vector2 /
///    Path2D floating point suite),
///  * <c>LuraphV14.7</c> (builtin pinning, normalized error comparison, task/loadstring checks),
///  * plus host independent IEEE-754 and debug hook probes that run everywhere.
///
/// Plain Luau (the validation host) has no <c>game</c>/<c>Instance</c>/<c>UDim2</c>/<c>Path2D</c>,
/// so the Roblox specific modules are skipped there instead of trapping a legitimate runtime.
/// </summary>
internal static class AntiTamperSuite
{
    public static bool Enabled => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER);

    /// <summary>Number of independent execution points that re-check the environment.</summary>
    public static int CheckpointCount { get; private set; } = 4;

    public static string Build()
    {
        var builder = new StringBuilder();

        builder.Append(@"
local ib_platform_roblox = false
if game ~= nil and Enum ~= nil and Instance ~= nil then
    ib_platform_roblox = true
end

local function ib_terminate()
    local ib_spin = 0
    while true do
        ib_spin = ib_spin + 1
        ib_spin = ib_spin - 1
    end
end
");

        /* Anti-hook / anti-loadstring layer: it refuses to run when the bootstrap's own primitives are
           wrapped. Host independent: a plain Luau host has no loadstring, so the strict path is skipped. */
        builder.Append(HookDefense.Build());
        builder.Append(@"
local ib_hook_ok, ib_hook_clean = pcall(ib_hook_defense)
if not ib_hook_ok or not ib_hook_clean then
    ib_terminate()
end
");

        /* Host independent probes: float precision and debug hooks. */
        builder.Append(AntiTamperTemplates.PrecisionProbe);
        builder.Append(@"
local ib_probe_ok, ib_probe_value = pcall(function()
    return ib_fp_probe() and ib_hook_probe()
end)

if not ib_probe_ok or ib_probe_value ~= true then
    ib_terminate()
end
");

        /* IB3_AT narrows the suite while debugging (probe, m1, m2, m3, all). */
        var parts = (Environment.GetEnvironmentVariable("IB3_AT") ?? "all").ToLowerInvariant();
        var includeModules = parts is "all" or "modules" or "m1" or "m2" or "m3";
        var includeM1 = parts is "all" or "modules" or "m1";
        var includeM2 = parts is "all" or "modules" or "m2";
        var includeM3 = parts is "all" or "modules" or "m3";

        if (!includeModules)
            return builder.ToString();

        /* Roblox only modules. Each runs in its own protected scope; a violation terminates. */
        builder.Append(@"
if ib_platform_roblox then
    local ib_at1_ok = pcall(function()
");
        if (includeM1) builder.Append(AntiTamperTemplates.MoonVeil);
        builder.Append(@"
    end)

    if not ib_at1_ok then
        ib_terminate()
    end

    local ib_at2_ok = pcall(function()
");
        if (includeM2) builder.Append(AntiTamperTemplates.LuraphV15);
        builder.Append(@"
    end)

    if not ib_at2_ok then
        ib_terminate()
    end

    local ib_at3_ok = pcall(function()
");
        if (includeM3) builder.Append(AntiTamperTemplates.LuraphV14);
        builder.Append(@"
    end)

    if not ib_at3_ok then
        ib_terminate()
    end
end
");

        var result = builder.ToString();

        if (Environment.GetEnvironmentVariable("IB3_DUMP_AT") is { Length: > 0 } dumpPath)
            File.WriteAllText(dumpPath, result);

        return result;
    }

    /// <summary>
    /// Cheap environment re-check used at several points inside the dispatch loop, so patching the
    /// startup check out of the script is not enough.
    /// </summary>
    public static string DispatchHook(int interval) => $@"
        ib_at_ticks = ib_at_ticks + 1
        if ib_at_ticks % {interval} == 0 then
            if debug and debug.gethook then
                local ib_hook_ok, ib_hook_value = pcall(debug.gethook)
                if ib_hook_ok and ib_hook_value ~= nil then
                    ib_terminate()
                end
            end
        end
";

    public const string Declarations = @"
local ib_at_ticks = 0
";
}
