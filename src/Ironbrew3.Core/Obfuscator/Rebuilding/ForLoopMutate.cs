// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;
using System.Text;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes.Vanilla;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

internal static class ForLoopMutate
{
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);
    private static readonly HashSet<Enum> IllegalInstructions = [
        // TODO : Add all invalid instructions
        Opcode.NOP, Opcode.RETURN, Opcode.RETURN_MULTRET, Opcode.POLYMORPHIC, Opcode.SUPEROP, Opcode.CUSTOM, Opcode.DECODESTRINGS, Opcode.NEWCLOSURE, Opcode.NEWCLOSURENOUPS
    ];
    
    private static int GetAvailableEnum(Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping)
    {
        int number;

        do
        {
            number = Ib3Random.GetInt32(0, Ib3Random.EnumSpace);
        } while (existingEnumMapping.Contains(number));
        existingEnumMapping.Add(number);
            
        return number;
    }

    private static bool IsInstructionValid(Instruction instruction, Instruction endPos)
    {
        return instruction.JumpReference is null &&
               !IllegalInstructions.Contains(instruction.Opcode) && (instruction.BackReferences.Count <= 0 || instruction.BackReferences.Count == 1 && instruction.BackReferences[0] == endPos) &&
               instruction.EnumOverride is null && !instruction.Mutated;
    }
    
    public static void Visit(Module module, List<Virtual> customs, Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping)
    {
        // todo : make this good
        foreach (var prototype in module.Prototypes)
        {
            foreach (var instruction in prototype.Instructions)
            {
                if (instruction.Opcode is Opcode.FORNPREP)
                {
                    var idx = prototype.Instructions.IndexOf(instruction);
                    var exit = instruction.JumpReference;
                    var exitPos = prototype.Instructions.IndexOf(exit!);

                    var fornloop = prototype.Instructions[exitPos - 1];
                    // fornloop should be before the exit, and jumps to the first inst here
                    if (fornloop.Opcode is not Opcode.FORNLOOP || fornloop.JumpReference != prototype.Instructions[idx + 1])
                        continue;
                    
                    var x = prototype.Instructions[idx - 3];
                    var y = prototype.Instructions[idx - 2];
                    var z = prototype.Instructions[idx - 1];

                    /*if (x.Opcode is not Opcode.LOADN || x.Opcode is not Opcode.LOADK || y.Opcode is not Opcode.LOADN || z.Opcode is not Opcode.LOADN)
                    {
                        continue;
                    }*/

                    
                    
                    var instrs = new List<Instruction>();
                    for (var i = idx + 1; i < exitPos - 1; i++)
                    {
                        var inst = prototype.Instructions[i];
                        if (IsInstructionValid(inst, fornloop))
                        {
                            inst.VirtualRef = instructionVirtualMapping[inst.Opcode];
                            instrs.Add(inst);
                        }
                        else
                        {
                            instrs.Clear(); 
                            break;
                        }
                    }
                    
                    if (instrs.Count == 0)
                        continue;


                    //fornloop.Opcode = Opcode.NOP;
                    
                    var @enum = GetAvailableEnum(instructionVirtualMapping, existingEnumMapping);
                    var @virtual = new FORNLOOP_STATIC_MUTATED
                    {
                        Enum = @enum,
                        Instructions = instrs
                    };
                    
                    instruction.EnumOverride = @enum;
                    instruction.Mutated = true;
                    instruction.Opcode = Opcode.FORNLOOP_STATIC_MUTATED;
                    
                    instruction.JumpReference = exit;
                    instruction.D = exitPos;
                    
                    customs.Add(@virtual);
                }
            }
        }

    }
}
