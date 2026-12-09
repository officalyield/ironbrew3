// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Text;
using System.Runtime.CompilerServices;

using Ironbrew3.Core.Compilation;
using Ironbrew3.Core.Compilation.IR;

using Ironbrew3.Core.Obfuscator.IR;

using Instruction = Ironbrew3.Core.Obfuscator.IR.Instruction;

// ReSharper disable InconsistentNaming

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

internal static class Rebuilder
{
    private const int LUA_MULTRET = -1;
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);

    private static void RebuildInstructions(SoftModule sourceModule, SoftPrototype sourcePrototype, Module module, Prototype prototype)
    {
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        int GetOrEmitConstant(Constant original)
        {
            var data = original.GetObject();
            Context = $"constant {original}";

            switch (data)
            {
                case LuaNil when module.NilConstantIndex is { } i:
                {
                    return i;
                }
                case true or false or double when module.ConstantsMap.TryGetValue(data, out var loc):
                {
                    return loc;
                }
                case LuaNil:
                {
                    module.Constants.Add(new LuaNil());
                    module.NilConstantIndex = module.Constants.Count-1;
                    return module.Constants.Count-1;
                }
                case true or false or double:
                {
                    module.Constants.Add(original);
                    module.ConstantsMap.Add(data, module.Constants.Count-1);
                    return module.Constants.Count-1;
                }
                case StringRef stringref:
                {
                    Context = $"stringref {stringref.Ref} of {sourceModule.StringList.Count}";
                    var @string = sourceModule.StringList[stringref.Ref - 1];
                    if (module.ConstantsMap.TryGetValue(@string, out var loc))
                        return loc;

                    var encoded = LuaEncoding.GetBytes(@string);
                    module.Constants.Add(new LuaString(encoded));
                    module.ConstantsMap.Add(@string, module.Constants.Count-1);
                    
                    return module.Constants.Count-1;
                }
                case ImportRef importref:
                {
                    // Do importref.GetImport(sourceModule); if this aint working
                    var @string = sourceModule.StringList[(int)(importref.Ref - 1)];
                    if (module.ConstantsMap.TryGetValue(@string, out var loc))
                        return loc;

                    module.Constants.Add(new LuaString(LuaEncoding.GetBytes(@string)));
                    module.ConstantsMap.Add(data, module.Constants.Count-1);
                    return module.Constants.Count-1;
                }

                case ClosureRef closureref:
                {
                    return closureref.Ref;
                }
                
                // ye.
                /*case LuaString luaString:
                    module.Constants.Add(luaString);
                    module.ConstantsMap.Add(luaString, module.Constants.Count-1);
                    return module.Constants.Count-1;*/
                default:
                {
                    throw new Exception($"Invalid constant emitted {original} {data}");
                }
            }
        }

        /* The lifter can drop a constant (DUPTABLE folds into NEWTABLE and removes its table
           constant), which shifts every later index in ConstantList. The live object each instruction
           resolved in BuildReferences (ConstantReference / ConstantImports) is authoritative; the
           numeric index is only a fallback for instructions that never got one. Re-indexing by the
           stale B/C/D field was what threw ArgumentOutOfRangeException on the second (double VM)
           pass. */
        Constant Resolve(Constant? reference, Func<Constant> fallback) => reference ?? fallback();

        var newInstructions = prototype.Instructions;

        for (var i = 0; i < sourcePrototype.InstructionList.Count; i++)
        {
            newInstructions!.Add(new Instruction());
        }

        for (var index = 0; index < sourcePrototype.InstructionList.Count; index++)
        {
            var newInstruction = newInstructions![index];
            var source = sourcePrototype.InstructionList[index];
            if (source.JumpReference is { } instruction)
            {
                var referenceIndex = sourcePrototype.InstructionList.IndexOf(instruction);
                if (referenceIndex < 0 || referenceIndex >= newInstructions.Count)
                    throw new ArgumentOutOfRangeException(nameof(instruction),
                        $"lifter left a jump reference outside the instruction list (instruction {index} {source.Opcode} -> {referenceIndex}, count {sourcePrototype.InstructionList.Count})");

                var reference = newInstructions[referenceIndex];
                newInstruction.JumpReference = reference;
                reference.BackReferences.Add(newInstruction);
            }
        }

        for (var index = 0; index < newInstructions!.Count; index++)
        {
            var newInstruction = newInstructions[index];
            var instruction = sourcePrototype.InstructionList[index];
            Context = $"instruction {index}/{newInstructions.Count} {instruction.Opcode}";

            switch (instruction.Opcode)
            {
                case Opcode.NOP:
                {
                    break; // NOP case exists so we can safely process other opcodes
                }

                case Opcode.JUMPTARGET:
                {
                    newInstruction.Opcode = Opcode.JUMPTARGET;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.A;
                    newInstruction.A = 0;
                    
                    break;
                }

                // A, No Aux, No Constant
                case Opcode.NEWTABLE:
                case Opcode.CLOSEUPVALS:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.A;
                    newInstruction.A = instruction.A;
                    
                    break;
                }

                // AB, No Aux, No Constant
                case Opcode.MOVE:
                case Opcode.NOT:
                case Opcode.MINUS:
                case Opcode.LENGTH:
                case Opcode.GETUPVAL:
                case Opcode.SETUPVAL:
                case Opcode.GETVARARGS:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AB;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
                    
                    break;
                }

                // ABC, No Aux, No Constant
                case Opcode.ADD:
                case Opcode.SUB:
                case Opcode.MUL:
                case Opcode.DIV:
                case Opcode.MOD:
                case Opcode.POW:
                case Opcode.AND:
                case Opcode.OR:
                case Opcode.GETTABLE:
                case Opcode.SETTABLE:
                case Opcode.SETTABLEN:
                case Opcode.GETTABLEN:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.ABC;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
                    newInstruction.C = instruction.C;
                    if (instruction.Opcode is Opcode.SETTABLEN or Opcode.GETTABLEN)
                        newInstruction.C += 1;
                    
                    break;
                }

                // AD, No Aux, No Constant
                case Opcode.LOADN:
                case Opcode.LOADNIL:
                case Opcode.FORNPREP:
                case Opcode.FORNLOOP:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    
                    break;
                }

                // AB, Aux, String Constant
                case Opcode.NAMECALL:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AB;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
                    newInstruction.AuxValues = new List<AuxValue>
                    {
                        new((uint)GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[(int)instruction.AuxValues![0].Value])))
                    };
                    
                    break;
                }

                // ABC, No Aux, String Constant
                case Opcode.GETTABLEKS:
                case Opcode.SETTABLEKS:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.ABC;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
                    newInstruction.AuxValues = new List<AuxValue>
                    {
                        new((uint)GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[(int)instruction.AuxValues![0].Value])))
                    };

                    break;
                }
                
                // ABC, No Aux, Any Constant
                case Opcode.SUBRK:
                case Opcode.DIVRK:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.ABC;
                    newInstruction.A = instruction.A;
                    newInstruction.B = GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[instruction.B]));
                    newInstruction.C = instruction.C;
                    
                    break;
                }
                // --..-- ^
                case Opcode.ADDK:
                case Opcode.SUBK:
                case Opcode.MULK:
                case Opcode.DIVK:
                case Opcode.MODK:
                case Opcode.POWK:
                case Opcode.ANDK:
                case Opcode.ORK: 
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.ABC;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
                    newInstruction.C = GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[instruction.C]));
                    
                    break;
                }

                // A, Aux, String Constant
                case Opcode.GETGLOBAL:
                case Opcode.SETGLOBAL:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[(int)instruction.AuxValues![0].Value]));
                    
                    break;
                }

                case Opcode.JUMP:
                case Opcode.JUMPBACK:
                {
                    newInstruction.Opcode = Opcode.JUMP;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.D;
                    newInstruction.D = instruction.D;
                    
                    break;
                }

                case Opcode.JUMPIF:
                case Opcode.JUMPIFNOT:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    
                    break;
                }

                case Opcode.JUMPIFEQ:
                case Opcode.JUMPIFLE:
                case Opcode.JUMPIFLT:
                case Opcode.JUMPIFNOTEQ:
                case Opcode.JUMPIFNOTLE:
                case Opcode.JUMPIFNOTLT:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    newInstruction.AuxValues = instruction.AuxValues;
                    
                    break;
                }

                case Opcode.JUMPXEQKNIL:
                {
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    newInstruction.Opcode = instruction.AuxValues![0].Value >> 31 == 0 ? Opcode.JUMPXEQKNIL_0 : Opcode.JUMPXEQKNIL_1;

                    break;
                }
                case Opcode.JUMPXEQKB:
                {
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    newInstruction.Opcode = (instruction.AuxValues![0].Value, instruction.AuxValues[1].Value) switch
                    {
                        (0, 0) => Opcode.JUMPXEQKB_0_0,
                        (0, 1) => Opcode.JUMPXEQKB_0_1,
                        (1, 0) => Opcode.JUMPXEQKB_1_0,
                        (1, 1) => Opcode.JUMPXEQKB_1_1,
                        _ => newInstruction.Opcode
                    };

                    break;
                }

                case Opcode.JUMPXEQKN:
                {
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    newInstruction.AuxValues = new List<AuxValue>
                    {
                        new((uint)GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[(int)instruction.AuxValues![0].Value])))
                    };
                    newInstruction.Opcode = instruction.AuxValues![1].Value == 0 ? Opcode.JUMPXEQKN_0 : Opcode.JUMPXEQKN_1;
                    break;
                }

                case Opcode.JUMPXEQKS:
                {
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    newInstruction.AuxValues = new List<AuxValue>
                    {
                        new((uint)GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[(int)instruction.AuxValues![0].Value])))
                    };
                    newInstruction.Opcode = instruction.AuxValues![1].Value == 0 ? Opcode.JUMPXEQKN_0 : Opcode.JUMPXEQKN_1;
                    
                    break;
                }
                
                // TODO: Emit constants for GETIMPORT
                case Opcode.GETIMPORT:
                {
                    newInstruction.A = instruction.A;

                    var count = instruction.AuxValues![0].Value;

                    switch (count)
                    {
                        case 1:
                        {
                            newInstruction.Opcode = Opcode.GETGLOBAL;
                            newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                            newInstruction.D = GetOrEmitConstant(Resolve(instruction.ConstantImports?[0], () => sourcePrototype.ConstantList[(int)instruction.AuxValues[1].Value]));
                            break;
                        }
                        case 2:
                        {
                            newInstruction.Opcode = Opcode.GETIMPORT_2;
                            newInstruction.WriteOverride = SoftInstruction.WriteType.A;

                            newInstruction.AuxValues = new List<AuxValue>
                            {
                                new((uint)GetOrEmitConstant(Resolve(instruction.ConstantImports?[0], () => sourcePrototype.ConstantList[(int)instruction.AuxValues[1].Value]))),
                                new((uint)GetOrEmitConstant(Resolve(instruction.ConstantImports?[1], () => sourcePrototype.ConstantList[(int)instruction.AuxValues[2].Value])))
                            };

                            break;
                        }
                        case 3:
                        {
                            newInstruction.Opcode = Opcode.GETIMPORT_3;
                            newInstruction.WriteOverride = SoftInstruction.WriteType.A;

                            newInstruction.AuxValues = new List<AuxValue>
                            {
                                new((uint)GetOrEmitConstant(Resolve(instruction.ConstantImports?[0], () => sourcePrototype.ConstantList[(int)instruction.AuxValues[1].Value]))),
                                new((uint)GetOrEmitConstant(Resolve(instruction.ConstantImports?[1], () => sourcePrototype.ConstantList[(int)instruction.AuxValues[2].Value]))),
                                new((uint)GetOrEmitConstant(Resolve(instruction.ConstantImports?[2], () => sourcePrototype.ConstantList[(int)instruction.AuxValues[3].Value])))
                            };

                            break;
                        }
                    }

                    break;
                }
                case Opcode.NEWCLOSURE:
                {
                    newInstruction.Opcode = Opcode.NEWCLOSURE;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.AuxValues = instruction.AuxValues;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    
                    break;
                }
                
                case Opcode.NEWCLOSURENOUPS:
                {
                    newInstruction.Opcode = Opcode.NEWCLOSURENOUPS;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.AuxValues = instruction.AuxValues;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    
                    break;
                }
                // TODO: The call and return register might not be correctly calculated after being converted to just top from N - (top - N)
                case Opcode.CALL:
                {
                    switch (instruction)
                    {
                        case { B: 0, C: 0 }:
                        {
                            newInstruction.Opcode = Opcode.CALL_MULTRET;
                            newInstruction.WriteOverride = SoftInstruction.WriteType.A;
                            newInstruction.A = instruction.A;
                            newInstruction.B = 0;
                            newInstruction.C = 0;
                            // Both registers do nothing cause they rely on top
                            break;
                        }
                        case { B: 0 }:
                        {
                            newInstruction.Opcode = Opcode.CALL_MULTPARAMS;
                            newInstruction.WriteOverride = SoftInstruction.WriteType.AB;
                            newInstruction.A = instruction.A;
                            newInstruction.B = instruction.C - 1;
                            // We can set C to B because this sets parameters to top
                            break;
                        }
                        case { C: 0 }:
                        {
                            newInstruction.Opcode = Opcode.CALL_MULTRETURN;
                            newInstruction.WriteOverride = SoftInstruction.WriteType.AB;
                            newInstruction.A = instruction.A;
                            newInstruction.B = instruction.B;
                            // We can set C to 0 because it sets it to the returned amount

                            break;
                        }
                        default:
                        {
                            newInstruction.Opcode = Opcode.CALL;
                            newInstruction.WriteOverride = SoftInstruction.WriteType.ABC;
                            newInstruction.A = instruction.A;
                            newInstruction.B = instruction.B - 1;
                            newInstruction.C = instruction.C - 1;
                            // -1 on these registers is safe because it no longer checks top
                            break;
                        }
                    }

                    break;
                }
                case Opcode.RETURN:
                {
                    newInstruction.Opcode = Opcode.RETURN;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
            
                    
                    // todo - actually make this work (yall are retarded lmao)
                    /*if (instruction.B ==  LUA_MULTRET)
                    {
                        newInstruction.Opcode = Opcode.RETURN_MULTRET;
                        newInstruction.WriteOverride = SoftInstruction.WriteType.AB;
                        newInstruction.B = instruction.A + instruction.B; 
                    }
                    else
                    {
                        newInstruction.Opcode = Opcode.RETURN;
                        newInstruction.WriteOverride = SoftInstruction.WriteType.AB;
                        newInstruction.B = instruction.A + instruction.B;
                    }*/

                    break;
                }
                case Opcode.CONCAT:
                {
                    if (instruction.B == instruction.C - 1)
                    {
                        newInstruction.Opcode = Opcode.CONCAT_SINGULAR;
                        newInstruction.WriteOverride = SoftInstruction.WriteType.AB;
                        newInstruction.A = instruction.A;
                        newInstruction.B = instruction.B;
                    }
                    else
                    {
                        newInstruction.Opcode = Opcode.CONCAT;
                        newInstruction.WriteOverride = SoftInstruction.WriteType.ABC;
                        newInstruction.A = instruction.A;
                        newInstruction.B = instruction.B;
                        newInstruction.C = instruction.C;
                    }

                    break;
                }
                case Opcode.LOADKX:
                {
                    newInstruction.Opcode = Opcode.LOADK;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[(int)instruction.AuxValues![0].Value]));
                    
                    break;
                }
                case Opcode.JUMPX:
                {
                    newInstruction.Opcode = Opcode.JUMP;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = 0;
                    newInstruction.D = instruction.D;
                    
                    break;
                }
                case Opcode.SETLIST:
                {
                    newInstruction.Opcode = Opcode.SETLIST;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.ABC;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
                    newInstruction.C = instruction.C;
                    newInstruction.AuxValues = instruction.AuxValues;


                    /* TODO - fix cus of retarded setlist shit, yall are stupid asf
                     This is most likely incorrect, but fuck you, fix it yourself
                     */
                    /*if (instruction.C - 2 == LUA_MULTRET)
                    {
                        newInstruction.Opcode = Opcode.SETLIST_MULTRET;
                        newInstruction.C = 0;
                    }
                    else
                    {
                        newInstruction.Opcode = Opcode.SETLIST;
                        newInstruction.C = instruction.C - 1;
                        // -1 because it no longer checks LUA_MULTRET
                    }*/

                    break;
                }
                
                case Opcode.FORGLOOP_DEFAULT:
                {
                    throw new NotSupportedException();
                }
                    
                case Opcode.FORGLOOP:
                {
                    newInstruction.Opcode = Opcode.FORGLOOP;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    newInstruction.AuxValues = instruction.AuxValues;

                    // Todo fix this shit
                    // Introduces a brand new structure for FORGLOOP that creates 2 branches for default and generic
                    /*if (instruction.PreprocessForLoopForFunction)
                    {
                        var newForGLoopGeneric = newInstructions[index];
                        newForGLoopGeneric.Opcode = Opcode.FORGLOOP_DEFAULT;
                        newForGLoopGeneric.WriteOverride = SoftInstruction.WriteType.AD;
                        newForGLoopGeneric.A = instruction.A;
                        newForGLoopGeneric.D = instruction.D;
                        newForGLoopGeneric.AuxValues = instruction.AuxValues;
                    }
                    else
                    {
                        var newForGLoopGeneric = newInstructions[index];

                        var forgprepEnd = newInstructions[index - 1];
                        var forgprep = newInstructions[instruction.D];
                        var forgloopDefault = newInstructions[index + 1];

                        forgprepEnd.Opcode = Opcode.FORGPREP_END;
                        forgprepEnd.WriteOverride = SoftInstruction.WriteType.A;
                        forgprepEnd.A = forgprep.A;

                        newForGLoopGeneric.Opcode = Opcode.FORGLOOP_GENERIC;
                        newForGLoopGeneric.WriteOverride = SoftInstruction.WriteType.AD;
                        newForGLoopGeneric.A = instruction.A;
                        newForGLoopGeneric.D = instruction.D;
                        newForGLoopGeneric.AuxValues = instruction.AuxValues;

                        forgloopDefault.Opcode = Opcode.FORGLOOP_DEFAULT;
                        forgloopDefault.WriteOverride = SoftInstruction.WriteType.AD;
                        forgloopDefault.A = instruction.A;
                        forgloopDefault.D = instruction.D;
                        forgloopDefault.AuxValues = instruction.AuxValues;
                    }*/
                    
                    break;
                }
                // TODO: These two special cases
                case Opcode.FORGPREP_FUNCTION:
                {
                    newInstruction.Opcode = Opcode.FORGPREP_FUNCTION;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    
                    break;
                }
                
                case Opcode.FORGPREP_INEXT:
                {
                    newInstruction.Opcode = Opcode.FORGPREP_INEXT;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    break;
                }

                case Opcode.FORGPREP_NEXT:
                {
                    newInstruction.Opcode = Opcode.FORGPREP_NEXT;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    break;
                }
                
                case Opcode.FORGPREP:
                {
                    newInstruction.Opcode = Opcode.FORGPREP;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = instruction.D;
                    
                    break;
                }
                case Opcode.LOADK:
                {
                    newInstruction.Opcode = instruction.Opcode;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AD;
                    newInstruction.A = instruction.A;
                    newInstruction.D = GetOrEmitConstant(Resolve(instruction.ConstantReference, () => sourcePrototype.ConstantList[instruction.D]));

                    break;
                }
                case Opcode.LOADB:
                {
                    newInstruction.A = instruction.A;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.A;
                    newInstruction.Opcode = instruction.C switch
                    {
                        0 => instruction.B == 1 ? Opcode.LOADB_TRUE : Opcode.LOADB_FALSE,
                        1 => instruction.B == 1 ? Opcode.JUMPLOADB_TRUE : Opcode.JUMPLOADB_FALSE,
                        _ => throw new ArgumentOutOfRangeException()
                    };

                    break;
                }
                
                case Opcode.CAPTURE:
                    newInstruction.Opcode = Opcode.NOP;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.AB;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
                    break;
                
                /*case Opcode.FASTCALL3:
                    
                    newInstruction.Opcode = Opcode.FASTCALL3;
                    newInstruction.WriteOverride = SoftInstruction.WriteType.ABC;
                    newInstruction.A = instruction.A;
                    newInstruction.B = instruction.B;
                    newInstruction.C = instruction.C;
                    newInstruction.AuxValues = instruction.AuxValues;
                    break;*/

                default:
                {
                    throw new ArgumentOutOfRangeException($"Encountered unsupported opcode in rebuilder: {instruction.Opcode}");
                }
            }
        }

        foreach (var instruction in newInstructions)
        {
            if (!module.AllOpcodes.Contains(instruction.Opcode))
                module.AllOpcodes.Add(instruction.Opcode);

            switch (instruction.Opcode)
            {
                // Prototype reference D
                // NEWCLOSURENOUPS can be here now (maybe?)
                case Opcode.NEWCLOSURENOUPS:
                case Opcode.NEWCLOSURE:
                {
                    instruction.PrototypeReference = module.Prototypes[instruction.D];
                    break;
                }
                
                // Constant reference D
                case Opcode.GETGLOBAL:
                case Opcode.SETGLOBAL:
                case Opcode.LOADK:
                {
                    instruction.ConstantReference = module.Constants[instruction.D];
                    break;
                }

                
                case Opcode.GETTABLEKS:
                case Opcode.SETTABLEKS:
                case Opcode.NAMECALL:
                {
                    instruction.ConstantReference = module.Constants[(int)instruction.AuxValues![0].Value];
                    break;
                }

                // Constant Reference B
                case Opcode.SUBRK:
                case Opcode.DIVRK:
                {
                    instruction.ConstantReference = module.Constants[instruction.B];
                    break;
                }
                
                // Constant Reference C
                case Opcode.ADDK:
                case Opcode.SUBK:
                case Opcode.MULK:
                case Opcode.DIVK:
                case Opcode.MODK:
                case Opcode.POWK:
                case Opcode.ANDK:
                case Opcode.ORK:
                {
                    instruction.ConstantReference = module.Constants[instruction.C];
                    break;
                }
                
                case Opcode.GETIMPORT_2:
                {
                    instruction.ConstantImports = new List<Constant>
                    {
                        module.Constants[(int)instruction.AuxValues![0].Value],
                        module.Constants[(int)instruction.AuxValues![1].Value]
                    };
                    break;
                }

                case Opcode.GETIMPORT_3:
                {
                    instruction.ConstantImports = new List<Constant>
                    {
                        module.Constants[(int)instruction.AuxValues![0].Value],
                        module.Constants[(int)instruction.AuxValues![1].Value],
                        module.Constants[(int)instruction.AuxValues![2].Value]
                    };
                    break;
                }

                // Constant/Register aux jump D instruction
                case Opcode.JUMPXEQKN_0:
                case Opcode.JUMPXEQKN_1:
                case Opcode.JUMPXEQKS_0:
                case Opcode.JUMPXEQKS_1:
                {
                    instruction.ConstantReference = module.Constants[(int)instruction.AuxValues![0].Value];
                    break;
                }
            }
        }
    }

    /// <summary>Last rebuild step executed, so a failing build names the instruction instead of a bare index.</summary>
    [ThreadStatic] private static string? Context;

    private static Prototype RebuildPrototype(Module newModule, SoftModule sourceModule, SoftPrototype sourcePrototype, List<Instruction> allInstructions)
    {
        var newPrototype = new Prototype(true, sourcePrototype.Name)
        {
            ParameterCount = sourcePrototype.ParameterCount
        };

        Context = $"prototype '{sourcePrototype.Name}' ({sourcePrototype.InstructionList.Count} instructions)";

        try
        {
            RebuildInstructions(sourceModule, sourcePrototype, newModule, newPrototype);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ArgumentOutOfRangeException(nameof(sourcePrototype), ex,
                $"rebuild failed at {Context}");
        }
        allInstructions.AddRange(newPrototype.Instructions!);
        
        return newPrototype;
    }

    private static Module RebuildModule(SoftModule sourceModule)
    {
        var newModule = new Module();
        var allInstructions = new List<Instruction>();
        
        foreach (var prototype in sourceModule.PrototypeList)
        {
            newModule.Prototypes.Add(RebuildPrototype(newModule, sourceModule, prototype, allInstructions));
        }
        
        newModule.EntryPoint = sourceModule.EntryPoint;

        foreach (var instruction in allInstructions.Where(instruction => instruction.Opcode is Opcode.NEWCLOSURE))
        {
            instruction.PrototypeReference = newModule.Prototypes[instruction.D];
        }
        
        return newModule;
    }

    public static Module Rebuild(SoftModule luauModule)
    {
        foreach (var prototype in luauModule.PrototypeList)
        {
            Lifter.BuildReferences(luauModule, prototype);
            Lifter.RemoveJunkInstructions(luauModule, prototype);
            Lifter.RebuildReferenceInstructions(luauModule, prototype);
            Lifter.FixInvalidJumpReferences(luauModule, prototype);
            Lifter.UpdateReferences(luauModule, prototype);
            Lifter.ProcessInstructionsForRebuilding(luauModule, prototype);
            Lifter.UpdateReferences(luauModule, prototype);
            
        }

        return RebuildModule(luauModule);
    }
}