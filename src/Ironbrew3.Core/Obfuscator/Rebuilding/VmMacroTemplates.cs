// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Text;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Lua fragments that make the generated VM polymorphic.
///
/// Each block is a complete statement sequence, so it can be dropped into the script at a fixed
/// point and validated offline (<c>tools/static_check.py</c>).
/// </summary>
internal static class VmMacroTemplates
{
    /// <summary>
    /// Decoder for the dynamic key schedule. Every hex pair is un-rotated with the same key table the
    /// C# side used in <see cref="PolymorphicVm.RekeyHex"/>.
    /// </summary>
    public static string DynamicDecoder(int[] keys)
    {
        var builder = new StringBuilder();
        builder.Append("local ib_keys = { ");
        for (var i = 0; i < keys.Length; i++)
        {
            if (i > 0) builder.Append(", ");
            builder.Append(keys[i]);
        }
        builder.Append(" }\n");

        builder.Append(@"
local ib_key_index = 0

local bytecode = string_gsub(BYTECODE_STRING, '..', function(d)
    ib_key_index = ib_key_index + 1
    local ib_key = ib_keys[((ib_key_index - 1) % #ib_keys) + 1]
    local ib_value = bitwise_xor(to_number(d, 16), ib_key)
    ib_value = ib_value - bitwise_and(ib_value, 4294967040)
    return character_set[ib_value]
end)
");

        return builder.ToString();
    }

    /// <summary>Bytecode integrity guard. Returns the recomputed checksum of the loaded image.</summary>
    public static string IntegrityGuard(int expected) => $@"
local function ib_integrity()
    local ib_sum = 17
    for ib_i = 1, #ib_image do
        ib_sum = (ib_sum * 31 + string_byte(ib_image, ib_i)) % 2147483647
    end
    if ib_sum ~= {expected} then
        while true do
            ib_sum = ib_sum
        end
    end
    return ib_sum
end

ib_integrity()
";

    /// <summary>
    /// Hook placed inside the dispatch loop: a cheap counter that re-runs the integrity guard at
    /// several points of execution instead of only once at startup.
    /// </summary>
    public static string IntegrityHook(int expected) => $@"
        ib_ticks = ib_ticks + 1
        if ib_ticks == 1 or ib_ticks % 65536 == 0 then
            local ib_sum = 17
            for ib_i = 1, #bytecode do
                ib_sum = (ib_sum * 31 + string_byte(bytecode, ib_i)) % 2147483647
            end
            if ib_sum ~= {expected} then
                while true do
                    ib_sum = ib_sum
                end
            end
        end
";

    /// <summary>Declaration that must accompany <see cref="IntegrityHook"/>.</summary>
    public const string IntegrityDeclarations = @"
local ib_ticks = 0
local ib_traps = 0
";

    /// <summary>
    /// Mutated entry shell: the exposed value is a locked metatable object whose <c>__call</c> runs
    /// the VM, instead of the classic bare <c>return (function() ... end)()</c> shape that every
    /// Ironbrew signature matcher looks for.
    /// </summary>
    public static string OuterShell(string entry) => $@"
local function ib_shell()
    local ib_entry = {entry}
    local ib_carrier = {{}}
    local ib_meta = {{
        __metatable = 'ironbrew',
        __call = function(ib_self, ...)
            return ib_entry(...)
        end,
        __index = function(ib_self, ib_key)
            if ib_key == 'run' then
                return ib_entry
            end
            return nil
        end,
        __newindex = function(ib_self, ib_key, ib_value)
            if ib_key == nil then
                return
            end
            rawset(ib_self, ib_key, ib_value)
        end,
        __tostring = function(ib_self)
            return 'ironbrew'
        end,
        __len = function(ib_self)
            return 0
        end
    }}
    return setmetatable(ib_carrier, ib_meta)
end

return ib_shell()(...)
";

    /// <summary>Classic entry, kept for the standard preset.</summary>
    public static string PlainEntry(string entry) => $"return {entry}()\n";
}
