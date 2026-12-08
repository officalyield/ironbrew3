// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
// ReSharper disable InconsistentNaming

using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.IR;
using Ironbrew3.Core.Obfuscator.Rebuilding;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.Builders.Free.Virtuals.Custom;


// Opaque CFO
internal class CFO_JUMP : Virtual
{
    public override Opcode GetOpcode() => Opcode.CFO_JUMP;

    public override StatementListSyntax GetVirtual() => ReadList(@"
pc = OP_D
    ");
}

internal class CFO_JUMP_XOR : Virtual
{
    public override Opcode GetOpcode() => Opcode.CFO_JUMP_XOR;

    public override StatementListSyntax GetVirtual() => ReadList(@"
pc = bit_lib.bxor(OP_D, OP_A)
    ");
}

internal class CFO_OPAQUE_TRUE : Virtual
{
    public override Opcode GetOpcode() => Opcode.CFO_OPAQUE_TRUE;

    public override StatementListSyntax GetVirtual() => ReadList(
        FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_MBA)
            ? MbaRewriter.OpaqueTrue()
            : @"
if (OP_A % (OP_A + 1)) == OP_A then
    pc = OP_D
end
    ");
}

internal class CFO_OPAQUE_FALSE : Virtual
{
    public override Opcode GetOpcode() => Opcode.CFO_OPAQUE_FALSE;

    public override StatementListSyntax GetVirtual() => ReadList(
        FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_MBA)
            ? MbaRewriter.OpaqueFalse()
            : @"
if (OP_A * OP_A) < 0 then
    pc = OP_D
end
    ");
}

// Obfuscation CFO

internal class CFO_STATE_SEED : Virtual
{
    public override Opcode GetOpcode() => Opcode.CFO_STATE_SEED;

    public override StatementListSyntax GetVirtual() => ReadList(@"
vstate = (OP_A * 65536) + OP_D
    ");
}

internal class CFO_STATE_MIX : Virtual
{
    public override Opcode GetOpcode() => Opcode.CFO_STATE_MIX;

    public override StatementListSyntax GetVirtual() => ReadList(
        FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_MBA)
            ? MbaRewriter.StateMix()
            : @"
if OP_B == 0 then
    vstate = (vstate * OP_A + OP_D) % 4294967296
elseif OP_B == 1 then
    vstate = bit_lib.bxor(vstate, OP_D) + OP_A
elseif OP_B == 2 then
    vstate = (vstate + OP_A) * OP_D % 4294967296
else
    vstate = bit_lib.bxor(vstate + OP_A, OP_D)
end
    ");
}

internal class CFO_DISPATCH : Virtual
{
    public override Opcode GetOpcode() => Opcode.CFO_DISPATCH;
    
    public override StatementListSyntax GetVirtual() => ReadList(
        FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_MBA)
            ? MbaRewriter.StateDispatch()
            : @"
local idx = (bit_lib.bxor(vstate, OP_A) % OP_B) + 1
pc = auxValues[idx]
    ");
}