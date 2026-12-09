// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Diagnostics.CodeAnalysis;
using Ironbrew3.Core.Compilation.IR;

namespace Ironbrew3.Core.Obfuscator.IR;

internal class Prototype
{
    public string DebugName;
    public bool IsVirtual;

    /* Virtual Prototype */
    [MemberNotNullWhen(true, nameof(IsVirtual))]
    public int? ParameterCount { get; set; }

    [MemberNotNullWhen(true, nameof(IsVirtual))]
    public int? UpvalueCount { get; set; }

    [MemberNotNullWhen(true, nameof(IsVirtual))]
    public List<Instruction> Instructions { get; }

    /* Ignored Prototype (nothing yet) */

    public Prototype(bool isVirtual, string debugName)
    {
        DebugName = debugName;
        IsVirtual = isVirtual;
        Instructions = new();
    }

    // TODO: Implement
    private int CurrentOffset = 0;
    private int CurrentParamOffset = 0;
    
    public int StackSize;

    public int Rebase(int offset, int paramOffset = 0)
    {
        if (IsVirtual)
            return -1;
        
        offset -= CurrentOffset;
        paramOffset -= CurrentParamOffset;

        CurrentOffset += offset;
        CurrentParamOffset += paramOffset;

        StackSize += offset;

        var @params = ParameterCount - 1;
        for (int index = 0; index < Instructions.Count; index++) // test
        {
            var instruction = Instructions[index];

            switch (instruction.Opcode)
            {
                // Only A
                case Opcode.LOADNIL:
                case Opcode.LOADB:
                case Opcode.LOADN:
                case Opcode.LOADK:
                case Opcode.GETGLOBAL:
                case Opcode.SETGLOBAL:
                case Opcode.GETUPVAL:
                case Opcode.SETUPVAL:
                case Opcode.GETIMPORT_2:
                case Opcode.GETIMPORT_3:
                case Opcode.CALL:
                case Opcode.CALL_MULTPARAMS:
                case Opcode.CALL_MULTRETURN:
                case Opcode.CALL_MULTRET:
                case Opcode.JUMPIF:
                case Opcode.JUMPIFNOT:
                case Opcode.NEWTABLE:
                case Opcode.FORNPREP:
                case Opcode.FORNLOOP:
                case Opcode.FORGLOOP: // might remove?
                case Opcode.FORGLOOP_DEFAULT:
                case Opcode.FORGLOOP_GENERIC:
                case Opcode.FORGPREP_INEXT:
                case Opcode.FORGPREP_NEXT:
                case Opcode.LOADKX:
                case Opcode.FORGPREP:
                case Opcode.FORGPREP_END:
                case Opcode.JUMPXEQKNIL_0:
                case Opcode.JUMPXEQKNIL_1:
                case Opcode.JUMPXEQKB_0_0:
                case Opcode.JUMPXEQKB_0_1:
                case Opcode.JUMPXEQKB_1_0:
                case Opcode.JUMPXEQKB_1_1:
                case Opcode.JUMPXEQKN_0:
                case Opcode.JUMPXEQKN_1:
                case Opcode.JUMPXEQKS_0:
                case Opcode.JUMPXEQKS_1:
                case Opcode.SETLIST:
                case Opcode.SETLIST_MULTRET:
                {
                    instruction.A += instruction.A > @params ? offset : paramOffset;
                    break;
                }
                
                // Only AB
                case Opcode.MOVE:
                case Opcode.GETTABLEKS:
                case Opcode.SETTABLEKS:
                case Opcode.GETTABLEN:
                case Opcode.SETTABLEN:
                case Opcode.ADDK:
                case Opcode.SUBK:
                case Opcode.MULK:
                case Opcode.DIVK:
                case Opcode.MODK:
                case Opcode.POWK:
                case Opcode.ANDK:
                case Opcode.ORK:
                case Opcode.NOT:
                case Opcode.MINUS:
                case Opcode.LENGTH:
                case Opcode.NAMECALL:
                {
                    instruction.A += instruction.A > @params ? offset : paramOffset;
                    instruction.B += instruction.B > @params ? offset : paramOffset;
                    break;
                }
                
                // Only AC
                case Opcode.DIVRK:
                case Opcode.SUBRK:
                {
                    instruction.A += instruction.A > @params ? offset : paramOffset;
                    instruction.C += instruction.C > @params ? offset : paramOffset;
                    break;
                }
                    
                // Only ABC
                case Opcode.ADD:
                case Opcode.SUB:
                case Opcode.MUL:
                case Opcode.DIV:
                case Opcode.MOD:
                case Opcode.POW:
                case Opcode.AND:
                case Opcode.OR:
                case Opcode.CONCAT:
                case Opcode.CONCAT_SINGULAR:
                case Opcode.GETTABLE:
                case Opcode.SETTABLE:
                {
                    instruction.A += instruction.A > @params ? offset : paramOffset;
                    instruction.B += instruction.B > @params ? offset : paramOffset;
                    instruction.C += instruction.C > @params ? offset : paramOffset;
                    break;
                }
                
                // bla bla
                case Opcode.RETURN:
                case Opcode.RETURN_MULTRET:
                {
                    if (instruction is not { A: 0, B: 1, C: 0 })
                        instruction.A += instruction.A > @params ? offset : paramOffset;

                    break;
                }

                case Opcode.NEWCLOSURE: // i think this is not right, someone take a look at this
                {
                    instruction.A += instruction.A > @params ? offset : paramOffset;

                    var prototype = instruction.PrototypeReference!;

                    for (var i2 = 0; i2 < prototype.UpvalueCount; i2++)
                    {
                        var cInst = Instructions[index + i2 + 1];

                        if (cInst.Opcode != Opcode.MOVE)
                            continue;

                        cInst.B += cInst.B > @params ? offset : paramOffset;
                    }

                    index += (int)prototype.UpvalueCount!;

                    break;
                }
            }
        }

        return (int)ParameterCount!;
    }

    public string ToString(bool isEntry)
    {
        var functionName = isEntry ? "entry" : "anonymous";
        const string isVararg = "...)";

        var parameters = "(";

        for (var i = 0; i < ParameterCount; i++)
        {
            parameters += $"p{i}, ";
        }

        parameters += isVararg;

        var instructions = "";

        for (var index = 0; index < Instructions!.Count; index++)
        {
            var i = Instructions[index];
            
            var writeType = i.WriteOverride
                             ?? (SoftInstruction.TypeMapping.TryGetValue(i.Opcode, out var opcodeData)
                                 ? opcodeData.OpMode
                                 : SoftInstruction.WriteType.ABC);

            var jumpReference = "";

            if (i.JumpReference is { } jump)
            {
                jumpReference = $"; jump to {Instructions.IndexOf(jump)}";
            }

            switch (writeType)
            {
                case SoftInstruction.WriteType.NONE:
                    instructions +=
                        $"\t\r\t[{index}]: Opcode: {i.Opcode} NOP Auxes: {i.AuxValues?.Count ?? 0} {jumpReference}\n";
                    break;
                case SoftInstruction.WriteType.A:
                    instructions +=
                        $"\t\r\t[{index}]: Opcode: {i.Opcode} A: {i.A} Auxes: {i.AuxValues?.Count ?? 0} {jumpReference}\n";
                    break;
                case SoftInstruction.WriteType.AB:
                    instructions +=
                        $"\t\r\t[{index}]: Opcode: {i.Opcode} A: {i.A} B: {i.B} Auxes: {i.AuxValues?.Count ?? 0} {jumpReference}\n";
                    break;
                case SoftInstruction.WriteType.ABC:
                    instructions +=
                        $"\t\r\t[{index}]: Opcode: {i.Opcode} A: {i.A} B: {i.B} C: {i.C} Auxes: {i.AuxValues?.Count ?? 0} {jumpReference}\n";
                    break;
                case SoftInstruction.WriteType.AD:
                    instructions +=
                        $"\t\r\t[{index}]: Opcode: {i.Opcode} A: {i.A} D: {i.D} Auxes: {i.AuxValues?.Count ?? 0} {jumpReference}\n";
                    break;
                default:
                {
                    instructions +=
                        $"\t\r\t[{index}]: Opcode: {i.Opcode} UNHANDLED A: {i.A} B: {i.B} C: {i.C} D: {i.D} Auxes: {i.AuxValues?.Count ?? 0} {jumpReference}\n";
                    break;
                }
            }

            if (i.AuxValues is not { } aux) continue;

            for (var index1 = 0; index1 < aux.Count; index1++)
            {
                var value = aux[index1];
                instructions += $"\t\r\t    [{index1}]: AUX Data: {value.Value} Enum {value.Value & 0xFF}\n";
            }
        }

        return @$"
function [{functionName}] {parameters}
{instructions}end";
    }
}