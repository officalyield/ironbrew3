// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Security.Cryptography;
using System.Text;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Experimental.Minifying;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.NamingStrategies;

public static partial class CustomNamingStrategies
{
    private static string ShuffleString(string str)
    {
        var array = str.ToCharArray();
        var n = array.Length;
        while (n > 1)
        {
            n--;
            var k = Ib3Random.GetInt32(n + 1);
            (array[k], array[n]) = (array[n], array[k]);
        }

        return new string(array);
    }

    private static readonly string VarDigits = ShuffleString("_abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");

    private static readonly string VarStartDigits = ShuffleString("_abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ");

    private static string BuildNameFromSlot(int slot)
    {
        var name = "";
        var d = slot % VarStartDigits.Length;
        slot = (slot - d) / VarStartDigits.Length;
        name += VarStartDigits[d];
        while (slot > 0)
        {
            var d1 = slot % VarDigits.Length;
            slot = (slot - d1) / VarDigits.Length;
            name += VarDigits[d1];
        }

        return name;
    }
    
    private static SyntaxKind GetSyntaxKind(string name)
        => Enum.TryParse<SyntaxKind>(name, out var kind) ? kind : SyntaxKind.None;

    /// <summary>
    /// Creates a random unused variable name.
    /// </summary>
    /// <param name="slot"></param>
    /// <param name="scopes"></param>
    /// <returns></returns>
    /// <exception cref="Exception"></exception>
    public static string ShuffledNamingStrategy(int slot, IEnumerable<IScope> scopes)
    {
        var name = new StringBuilder();
        name.Append(BuildNameFromSlot(slot));

        var prefixes = 0;
        var unavailableNames = MinifyingUtils.GetUnavailableNames(scopes);
        
        while (prefixes <= 5)
        {
            var strName = name.ToString();
            if (!unavailableNames.Contains(strName) 
                && !SyntaxFacts.IsKeyword(SyntaxFacts.GetKeywordKind(strName)))
                return strName;
            
            name.Append(VarStartDigits[Ib3Random.GetInt32(VarStartDigits.Length)]);
            prefixes++;
        }

        throw new Exception($"Code has too many variables named {name.Remove(2, prefixes)} with '_'s after the 'L_'.");
    }
}