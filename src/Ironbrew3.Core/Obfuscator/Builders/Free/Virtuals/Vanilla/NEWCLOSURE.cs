// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
// ReSharper disable InconsistentNaming

using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.IR;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes.Vanilla;

/// <summary>
/// Closure creation. The upvalue capture descriptors are part of the instruction payload (packed by
/// the lifter), so the handler never reads neighbouring instructions:
///
/// <code>
/// aux[1]          = upvalue count
/// aux[2 + i]      = capture type (high 16 bits) | source index (low 16 bits)
/// </code>
///
/// Capture types are Luau's: 0 = value copy, 1 = reference to an open register, 2 = parent upvalue.
/// </summary>
internal class NEWCLOSURE : Virtual
{
	public override Opcode GetOpcode() => Opcode.NEWCLOSURE;

	public override StatementListSyntax GetVirtual() => ReadList(@"
local newPrototype = module[PROTOLIST_INDEX][OP_D];
local upvalues = {};

local upvalueCount = auxValues[1]

stack[OP_A] = wrapClosure(module, newPrototype, upvalues);
for i = 1, upvalueCount do
	local descriptor = auxValues[i + 1]
	local type = math_floor(descriptor / 65536)
	local source = descriptor % 65536

	if type == 0 then
		local upvalue = {
			[UPVALUEVALUE_INDEX] = stack[source],
			[UPVALUEINDEX_INDEX] = UPVALUEVALUE_INDEX
		}
		upvalue[UPVALUESTORE_INDEX] = upvalue
		upvalues[i] = upvalue
	elseif type == 1 then
		local prev = open_upvalues[source];
		if prev == nil then
			prev = {
				[UPVALUEINDEX_INDEX] = source,
				[UPVALUESTORE_INDEX] = stack
			};
			open_upvalues[source] = prev;
		end;
		upvalues[i] = prev;
	else
		upvalues[i] = upvals[source + 1];
	end;
end;
    ");
}

internal class NEWCLOSURENOUPS : Virtual
{
	public override Opcode GetOpcode() => Opcode.NEWCLOSURENOUPS;

	/* DUPCLOSURE: the prototype comes from the constant table, but the closure can still capture
	   upvalues (a recursive local function captures itself), so it runs the exact same capture
	   lowering as NEWCLOSURE. */
	public override StatementListSyntax GetVirtual() => ReadList(@"
local newPrototype = module[PROTOLIST_INDEX][OP_D];
local upvalues = {};

local upvalueCount = auxValues[1]

stack[OP_A] = wrapClosure(module, newPrototype, upvalues);
for i = 1, upvalueCount do
	local descriptor = auxValues[i + 1]
	local type = math_floor(descriptor / 65536)
	local source = descriptor % 65536

	if type == 0 then
		local upvalue = {
			[UPVALUEVALUE_INDEX] = stack[source],
			[UPVALUEINDEX_INDEX] = UPVALUEVALUE_INDEX
		}
		upvalue[UPVALUESTORE_INDEX] = upvalue
		upvalues[i] = upvalue
	elseif type == 1 then
		local prev = open_upvalues[source];
		if prev == nil then
			prev = {
				[UPVALUEINDEX_INDEX] = source,
				[UPVALUESTORE_INDEX] = stack
			};
			open_upvalues[source] = prev;
		end;
		upvalues[i] = prev;
	else
		upvalues[i] = upvals[source + 1];
	end;
end;
    ");
}
