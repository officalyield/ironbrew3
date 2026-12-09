// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
// ReSharper disable InconsistentNaming

using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.IR;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes.Vanilla;
internal class FORGLOOP : Virtual
{
	public override Opcode GetOpcode() => Opcode.FORGLOOP;

	public override StatementListSyntax GetVirtual() => ReadList(@"
local res = auxValues[1]

-- register layout: A = generator, A+1 = state, A+2 = index, A+3.. = loop variables
top = OP_A + 2 + res

local it = stack[OP_A]

if ttisfunction(it) then 
	local vals = { it(stack[OP_A + 1], stack[OP_A + 2]) }
	table_move(vals, 1, res, OP_A + 3, stack)

	if stack[OP_A + 3] ~= nil then
		stack[OP_A + 2] = stack[OP_A + 3]
		pc = OP_D
	end
else
	local ok, vals = coro_resume(generalized_iterators[inst], it, stack[OP_A + 1], stack[OP_A + 2])
	if not ok then
		error(vals)
	end
	if vals == -2 then 
		generalized_iterators[inst] = nil
	else
		table_move(vals, 1, res, OP_A + 3, stack)

		stack[OP_A + 2] = stack[OP_A + 3]
		pc = OP_D
	end
end
    ");
}

// Todo fix these
/*internal class FORGLOOP_DEFAULT : Virtual
{
	public override Opcode GetOpcode() => Opcode.FORGLOOP_DEFAULT;

	public override StatementListSyntax GetVirtual() => ReadList(@"
local aux = auxValues[1];
top = OP_A + 6;
local it = stack[OP_A];
local vals = {
	stack[OP_A](stack[OP_A + 1], stack[OP_A + 2])
};

table_move(vals, 1, aux, OP_A + 3, stack);

if stack[OP_A + 3] ~= nil then
	stack[OP_A + 2] = stack[OP_A + 3];
	pc = OP_D;
end;
    ");
}

internal class FORGLOOP_GENERIC : Virtual
{
	public override Opcode GetOpcode() => Opcode.FORGLOOP_GENERIC;

	public override StatementListSyntax GetVirtual() => ReadList(@"
local aux = auxValues[1];
top = OP_A + 6;
local it = stack[OP_A];
local errored, vals = coro_resume(generalized_iterators[inst]);

if vals ~= -1 then
	table_move(vals, 1, aux, OP_A + 3, stack);

	stack[OP_A + 2] = stack[OP_A + 3];
	pc = OP_D;
else 
	pc = pc + 1
end;
    ");
}*/

internal class FORGPREP : Virtual
{
	public override Opcode GetOpcode() => Opcode.FORGPREP;

	public override StatementListSyntax GetVirtual() => ReadList(@"
local iterator = stack[OP_A]

if not ttisfunction(iterator) then
	local loopInstruction = instructions[OP_D]
	if generalized_iterators[loopInstruction] == nil then 
		local function gen_iterator(...)
			for r1, r2, r3, r4, r5, r6, r7, r8, r9, r10, r11, r12, r13, r14, r15, r16, r17, r18, r19, r20, r21, r22, r23, r24, r25, r26, r27, r28, r29, r30, r31, r32, r33, r34, r35, r36, r37, r38, r39, r40, r41, r42, r43, r44, r45, r46, r47, r48, r49, r50, r51, r52, r53, r54, r55, r56, r57, r58, r59, r60, r61, r62, r63, r64, r65, r66, r67, r68, r69, r70, r71, r72, r73, r74, r75, r76, r77, r78, r79, r80, r81, r82, r83, r84, r85, r86, r87, r88, r89, r90, r91, r92, r93, r94, r95, r96, r97, r98, r99, r100, r101, r102, r103, r104, r105, r106, r107, r108, r109, r110, r111, r112, r113, r114, r115, r116, r117, r118, r119, r120, r121, r122, r123, r124, r125, r126, r127, r128, r129, r130, r131, r132, r133, r134, r135, r136, r137, r138, r139, r140, r141, r142, r143, r144, r145, r146, r147, r148, r149, r150, r151, r152, r153, r154, r155, r156, r157, r158, r159, r160, r161, r162, r163, r164, r165, r166, r167, r168, r169, r170, r171, r172, r173, r174, r175, r176, r177, r178, r179, r180, r181, r182, r183, r184, r185, r186, r187, r188, r189, r190 in ... do 
				coro_yield({r1, r2, r3, r4, r5, r6, r7, r8, r9, r10, r11, r12, r13, r14, r15, r16, r17, r18, r19, r20, r21, r22, r23, r24, r25, r26, r27, r28, r29, r30, r31, r32, r33, r34, r35, r36, r37, r38, r39, r40, r41, r42, r43, r44, r45, r46, r47, r48, r49, r50, r51, r52, r53, r54, r55, r56, r57, r58, r59, r60, r61, r62, r63, r64, r65, r66, r67, r68, r69, r70, r71, r72, r73, r74, r75, r76, r77, r78, r79, r80, r81, r82, r83, r84, r85, r86, r87, r88, r89, r90, r91, r92, r93, r94, r95, r96, r97, r98, r99, r100, r101, r102, r103, r104, r105, r106, r107, r108, r109, r110, r111, r112, r113, r114, r115, r116, r117, r118, r119, r120, r121, r122, r123, r124, r125, r126, r127, r128, r129, r130, r131, r132, r133, r134, r135, r136, r137, r138, r139, r140, r141, r142, r143, r144, r145, r146, r147, r148, r149, r150, r151, r152, r153, r154, r155, r156, r157, r158, r159, r160, r161, r162, r163, r164, r165, r166, r167, r168, r169, r170, r171, r172, r173, r174, r175, r176, r177, r178, r179, r180, r181, r182, r183, r184, r185, r186, r187, r188, r189, r190})
			end

			coro_yield(-2)
		end

		generalized_iterators[loopInstruction] = coro_create(gen_iterator)
	end
end

pc = OP_D
    ");
}

internal class FORGPREP_INEXT : Virtual
{
	public override Opcode GetOpcode() => Opcode.FORGPREP_INEXT;

	public override StatementListSyntax GetVirtual() => ReadList(@"
-- FORGPREP_INEXT
if not ttisfunction(stack[OP_A]) then
	error(string_format('attempt to iterate over a %s value', type(stack[OP_A]))) -- FORGPREP_INEXT encountered non-function value
end

pc = OP_D
    ");
}

internal class FORGPREP_NEXT : Virtual
{
	public override Opcode GetOpcode() => Opcode.FORGPREP_NEXT;

	public override StatementListSyntax GetVirtual() => ReadList(@" 
-- FORGPREP_NEXT
if not ttisfunction(stack[OP_A]) then
	error(string_format('attempt to iterate over a %s value', type(stack[OP_A]))) -- FORGPREP_NEXT encountered non-function value
end

pc = OP_D
	");
}