// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

internal static class SuperOperator
{
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);
    private static readonly HashSet<Enum> IllegalInstructions = [
        // TODO : Add all invalid instructions
        Opcode.NOP, Opcode.RETURN, Opcode.RETURN_MULTRET, Opcode.POLYMORPHIC, Opcode.SUPEROP, Opcode.CUSTOM, Opcode.DECODESTRINGS,
        Opcode.CFO_JUMP, Opcode.CFO_JUMP_XOR, Opcode.CFO_OPAQUE_TRUE, Opcode.CFO_OPAQUE_FALSE,
        Opcode.CFO_STATE_SEED, Opcode.CFO_STATE_MIX, Opcode.CFO_DISPATCH
    ];
    
    private static int GetAvailableEnum(Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping)
    {
        int number;

        do
        {
            number = RandomNumberGenerator.GetInt32(0, 250);
        } while (existingEnumMapping.Contains(number));
        existingEnumMapping.Add(number);
            
        return number;
    }

    private static bool IsInstructionValid(Instruction instruction)
    {
        return SelectiveVirtualization.AllowsFusion(instruction) &&
               instruction.JumpReference is null &&
               !IllegalInstructions.Contains(instruction.Opcode) && instruction.BackReferences.Count <= 0 &&
               instruction.EnumOverride is null && !instruction.Mutated;
    }
    
    public static void Visit(Module module, List<Virtual> customs, Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping)
    {
        // todo : make this good
        var totalSuperops = 0;
        var superOps = new List<SUPEROP>();
        var instructions = new List<Instruction>();
        
        foreach (var prototype in module.Prototypes)
        {
            if (totalSuperops > 10)
                break;

            instructions.Clear();
            
            var totalInPrototype = 0;
            foreach (var instruction in prototype.Instructions!)
            {
                if (totalInPrototype > 3)
                    break;
                
                var isInstructionValid = IsInstructionValid(instruction);
                if (isInstructionValid == false && instructions.Count < 6)
                {
                    instructions.Clear();
                    continue;
                }

                if (isInstructionValid == false || instructions.Count > 10)
                {
                    totalSuperops++;
                    totalInPrototype++;
                    
                    var @enum = GetAvailableEnum(instructionVirtualMapping, existingEnumMapping);
                    var @virtual = new SUPEROP
                    {
                        Enum = @enum,
                        Instructions = instructions,
                        RootPrototype = prototype
                    };
                    
                    superOps.Add(@virtual);
                    instructions = [];
                    
                    continue;
                }
                
                instructions.Add(instruction);
            }
        }
        

        foreach (var @virtual in superOps)
        {
            Debug.Assert(@virtual.RootPrototype != null, "@virtual.RootPrototype is null");
            
            foreach (var v in @virtual.Instructions)
            {
                v.EnumOverride = RandomNumberGenerator.GetInt32(0, 200);
                v.VirtualRef = instructionVirtualMapping[v.Opcode];
                v.Mutated = true;
            }
            
            var superOpInst = new Instruction
            {
                Opcode = Opcode.SUPEROP,
                EnumOverride = @virtual.Enum,
                Mutated = true,
                VirtualRef = @virtual,
            };
            
            #if DEBUG
            Console.WriteLine("Added SUPER_OPERATOR :" + @virtual.Enum);
            #endif
            @virtual.RootPrototype.Instructions!.Insert(@virtual.RootPrototype.Instructions.IndexOf(@virtual.Instructions.First()), superOpInst);
            
            customs.Add(@virtual);
        }
    }
}