// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;
using System.Text;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;



internal static class StringEncryption
{
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);
    private static byte[] XorStr(int key, byte[] bytes)
    {
	    var newBytes =  new byte[bytes.Length];
	    for (var i = 0; i < bytes.Length; i++)
	    {
		    newBytes[i] = (byte)(bytes[i] ^ key);
	    }

	    //var strr = LuaEncoding.GetString(newBytes);
	    return newBytes;
    }
    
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

    
    public static void Visit(Module module, List<Virtual> customs, Dictionary<Opcode, Virtual> instructionVirtualMapping, HashSet<int> existingEnumMapping)
    {
	    var xorKey = Ib3Random.GetInt32(1, 254);
		module.Constants.ForEach(c =>
		{
			if (c is LuaString luaString)
				luaString.Value = XorStr(xorKey, luaString.Value);
		});

		// temporary until I fix a better version
		// Just doing this atm cus it took me 5 minutes and retards just do print(bytecode) to see all the strings..
		var @enum = GetAvailableEnum(instructionVirtualMapping, existingEnumMapping);
		var @virtual = new Instruction
		{
			Opcode = Opcode.DECODESTRINGS,
			A = xorKey,
			EnumOverride = @enum
		};
		module.Prototypes[module.EntryPoint].Instructions!.Insert(0, @virtual);
		customs.Add(new DECODESTRINGS { Enum = @enum });
    }
}