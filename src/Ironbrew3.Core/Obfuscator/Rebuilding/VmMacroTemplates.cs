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

    /// <summary>
    /// Image decoders.
    ///
    /// The image travels as a hex string (a Lua string literal cannot carry bytes above 0x7F: they are
    /// re-escaped as UTF-8, which changes the byte length). Decoding goes through a 256 entry lookup
    /// table built once, so per byte the work is one string_sub and one table index. The old version ran
    /// a string_gsub callback per byte, which dominated the bootstrap and became a second interpreted
    /// pass inside a double VM.
    ///
    /// Both decoders are a single <c>local x = (function() ... end)()</c> statement on purpose: the AST
    /// flatteners rewrite top level statements, and a bare <c>for</c> loop at the top level was being
    /// split across state machine cases (producing scripts that do not even parse).
    /// </summary>
    public static string ByteDecoder() => @"
local bytecode = (function()
    local lookup = {}
    for code = 0, 255 do
        lookup[string_format('%02X', code)] = string_char(code)
    end
    local parts = {}
    local count = #ib_image / 2
    for index = 1, count do
        local at = index * 2 - 1
        parts[index] = lookup[string_sub(ib_image, at, at + 1)]
    end
    return table_concat(parts)
end)()
";

    /// <summary>Image decoder that also undoes the per-build key rotation.</summary>
    public static string DynamicByteDecoder(int[] keys)
    {
        var builder = new StringBuilder();
        builder.Append("local keys = { ");
        for (var i = 0; i < keys.Length; i++)
        {
            if (i > 0) builder.Append(", ");
            builder.Append(keys[i]);
        }
        builder.Append(" }\n");
        builder.Append(@"
local bytecode = (function()
    local lookup = {}
    for code = 0, 255 do
        lookup[string_format('%02X', code)] = string_char(code)
    end
    local parts = {}
    local keyCount = #keys
    local count = #ib_image / 2
    for index = 1, count do
        local at = index * 2 - 1
        local value = string_byte(lookup[string_sub(ib_image, at, at + 1)])
        parts[index] = string_char(bitwise_xor(value, keys[((index - 1) % keyCount) + 1]))
    end
    return table_concat(parts)
end)()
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
    /// Hook placed inside the dispatch loop.
    ///
    /// The first tick runs the full checksum once. Every later checkpoint only verifies the image
    /// length and a handful of sampled windows: a full hash over a 100 KB image every few thousand
    /// instructions made long runs quadratic (a 46 KB VM script went from 0.3 s to 57 s), and a patch
    /// that survives the length check still has to keep every sampled window intact.
    /// </summary>
    public static string IntegrityHook(int expected, int expectedLength, int[] sampleOffsets, int sampleChecksum) => $@"
        ib_ticks = ib_ticks + 1
        if ib_ticks == 1 then
            local ib_sum = 17
            for ib_i = 1, #bytecode do
                ib_sum = (ib_sum * 31 + string_byte(bytecode, ib_i)) % 2147483647
            end
            if ib_sum ~= {expected} then
                while true do
                    ib_sum = ib_sum
                end
            end
        elseif ib_ticks % 65536 == 0 then
            if #bytecode ~= {expectedLength} then
                while true do
                    ib_sum = 0
                end
            end
            local ib_sum = 17
            for ib_i = 1, {sampleOffsets.Length} do
                local ib_off = ib_offsets[ib_i]
                for ib_k = 0, 7 do
                    ib_sum = (ib_sum * 31 + string_byte(bytecode, ib_off + ib_k)) % 2147483647
                end
            end
            if ib_sum ~= {sampleChecksum} then
                while true do
                    ib_sum = ib_sum
                end
            end
        end
";

    /// <summary>Declaration of the sampled integrity windows used by <see cref="IntegrityHook"/>.</summary>
    public static string IntegritySampleTable(int[] sampleOffsets)
    {
        var builder = new StringBuilder("local ib_offsets = { ");
        for (var i = 0; i < sampleOffsets.Length; i++)
        {
            if (i > 0) builder.Append(", ");
            builder.Append(sampleOffsets[i]);
        }
        builder.Append(" }\n");
        return builder.ToString();
    }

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
