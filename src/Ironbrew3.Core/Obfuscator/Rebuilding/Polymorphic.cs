// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;
using System.Text;
using Ironbrew3.Core.Obfuscator.Analysis;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

internal static class Polymorphic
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

    private static bool IsInstructionValid(Instruction instruction) =>
        SelectiveVirtualization.AllowsReDispatch(instruction) &&
        instruction.JumpReference is null && !IllegalInstructions.Contains(instruction.Opcode) &&
        instruction.BackReferences.Count <= 0 && instruction.EnumOverride is null && instruction.Mutated == false;

    public static void Visit(Module module, List<Virtual> customs, Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping)
    {
        // todo : make this good
        var totalPolymorphic = 0;
        foreach (var prototype in module.Prototypes)
        {
            var totalInPrototype = 0;
            if (totalPolymorphic > 10)
                break;

            foreach (var instruction in prototype.Instructions!)
            {
                if (totalInPrototype > 3)
                    break;

                if (!IsInstructionValid(instruction) || RandomNumberGenerator.GetInt32(0, 100) <= 50) continue;
                
                var @enum = GetAvailableEnum(instructionVirtualMapping, existingEnumMapping);
                var @virtual = new POLYMORPHIC
                {
                    Enum = @enum,
                    Instruction = instruction
                };
                
                instruction.VirtualRef = instructionVirtualMapping[instruction.Opcode];
                instruction.EnumOverride = @enum;
                instruction.Mutated = true;
                //instruction.Opcode = Opcode.POLYMORPHIC;
                
                totalPolymorphic++;
                totalInPrototype++;
                customs.Add(@virtual);
                
                #if DEBUG
                Console.WriteLine("Added POLYMORPHIC :" + @virtual.Enum);
                #endif
            }
        }
    }
}