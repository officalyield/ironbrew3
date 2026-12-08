// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
// ReSharper disable InconsistentNaming

using System.Text;
using IronBrew3.Core.Obfuscator.Builders;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.IR;
using Ironbrew3.Core.Obfuscator.Rebuilding;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;

/// <summary>
/// Fused super opcode.
///
/// The instruction owns a packed payload in its aux list (see
/// <see cref="SuperInstructionTemplates"/>); this handler unpacks each fused instruction's operands
/// into the usual <c>OP_A..OP_D</c> locals and inlines the original handler body. Nothing about the
/// fused instructions remains in the instruction stream, so a decompiler sees one opcode where the
/// source had two or three.
/// </summary>
internal class SUPEROP : Virtual
{
    public override Opcode GetOpcode() => Opcode.SUPEROP;

    public List<Instruction> Instructions = new();

    /// <summary>Per build constant mixed into the packed aux words.</summary>
    public int PayloadSalt;

    public Prototype? RootPrototype = null;

    public override StatementListSyntax GetVirtual()
    {
        var builder = new StringBuilder();

        var offset = 1;

        foreach (var instruction in Instructions)
        {
            if (instruction.VirtualRef is not { } @virtual)
                continue;

            var prologue = SuperInstructionTemplates.Prologue(offset, instruction, PayloadSalt, out var next);
            offset = next;

            var body = @virtual.GetVirtual().ToFullString();

            builder.Append("do\n");
            builder.Append(prologue);
            builder.Append(body);
            builder.Append("\nend\n");
        }

        return ReadList(builder.ToString());
    }
}
