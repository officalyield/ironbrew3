// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>
/// Mixed Boolean-Arithmetic building blocks, emitted into the generated VM.
///
/// Every identity here is exact over the unsigned 32 bit ring the VM already uses via
/// <c>bit32</c>/<c>bit</c>, so an expression can be rewritten without changing a single result:
///
/// <code>
/// a + b == (a xor b) + 2 * (a and b)
/// a - b == (a xor b) - 2 * ((not a) and b)
/// a xor b == a + b - 2 * (a and b)
/// </code>
///
/// The C# mirror of these formulas lives in <see cref="MbaObfuscator"/>; both sides must stay in
/// sync, which is what the numbers in the CFF state machine depend on.
/// </summary>
internal static class MbaRewriter
{
    /// <summary>Placeholder replaced inside <c>ScriptParts.AuxRead</c>.</summary>
    public const string AuxDecodePlaceholder = "AUXDECODE";

    public const string InlineAuxDecodeExpression = "read_unsigned_integer()";

    public static string AuxDecodeExpression(int key) => "ib_aux_decode(read_unsigned_integer())";

    /// <summary>
    /// Helper block. Emitted once per build, right after the top level locals, so every later stage
    /// (aux decoding, string keys, CFF state) can use the identities. Only <c>bit_lib.band</c> is
    /// borrowed from the VM; the XOR is derived from the MBA identity itself, which keeps the block
    /// usable even when the host Lua has no bit library.
    /// </summary>
    public static string Declarations(int key) => $@"
local function ib_u32(v)
    return v % 4294967296
end

local function ib_band(x, y)
    if bit_lib then
        return bit_lib.band(x, y)
    end
    x = ib_u32(x)
    y = ib_u32(y)
    local result, place = 0, 1
    while x > 0 and y > 0 do
        local xa, ya = x % 2, y % 2
        if xa + ya > 1 then
            result = result + place
        end
        x = (x - xa) / 2
        y = (y - ya) / 2
        place = place * 2
    end
    return result
end

local function ib_mba_xor(x, y)
    x = ib_u32(x)
    y = ib_u32(y)
    return ib_u32(x + y - 2 * ib_band(x, y))
end

local function ib_mba_add(x, y)
    x = ib_u32(x)
    y = ib_u32(y)
    return ib_u32(ib_mba_xor(x, y) + 2 * ib_band(x, y))
end

local function ib_mba_sub(x, y)
    x = ib_u32(x)
    y = ib_u32(y)
    return ib_u32(ib_mba_xor(x, y) - 2 * ib_band(4294967295 - x, y))
end

local function ib_aux_decode(v)
    return ib_mba_sub(v, {key})
end
";

    /// <summary>MBA form of the string/XOR key mixer used by <c>bitwise_xor_string</c>.</summary>
    public static string BitwiseXorMba() => @"
local bitwise_xor = function(a, b)
    a = ib_u32(a)
    b = ib_u32(b)
    return ib_u32(a + b - 2 * bitwise_and(a, b))
end
";

    /// <summary>CFO state transition, MBA form. Mirrors <see cref="MbaObfuscator.Mix"/>.</summary>
    public static string StateMix() => @"
if OP_B == 0 then
    vstate = ib_mba_add(bitwise_and(vstate * OP_A, 4294967295), OP_D)
elseif OP_B == 1 then
    vstate = ib_mba_add(ib_mba_xor(vstate, OP_D), OP_A)
elseif OP_B == 2 then
    vstate = bitwise_and(ib_mba_add(vstate, OP_A) * OP_D, 4294967295)
else
    vstate = ib_mba_xor(ib_mba_add(vstate, OP_A), OP_D)
end
";

    /// <summary>CFO dispatch slot selection, MBA form. Mirrors the C# slot verification.</summary>
    public static string StateDispatch() => @"
local idx = (ib_mba_xor(vstate, OP_A) % OP_B) + 1
pc = auxValues[idx]
";

    /// <summary>Opaque predicate that is always true but not obviously so.</summary>
    public static string OpaqueTrue() => @"
if ib_mba_add(OP_A, 1) - ib_mba_add(OP_A, 1) == 0 then
    pc = OP_D
end
";

    /// <summary>Opaque predicate that is always false.</summary>
    public static string OpaqueFalse() => @"
if ib_mba_sub(OP_A, OP_A) ~= 0 then
    pc = OP_D
end
";
}
