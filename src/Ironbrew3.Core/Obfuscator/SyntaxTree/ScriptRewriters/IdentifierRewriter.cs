// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;

internal class IdentifierRewriter : LuaSyntaxRewriter
{
    private readonly Dictionary<string, int> _randomNumbers = new();
    private readonly string _bytecode;
    private readonly int _entryPoint;
    
    public IdentifierRewriter(string bytecode, int entryPoint)
    {
        _bytecode = bytecode;
        _entryPoint = entryPoint;
    }

    private int GetRandomNumber(string name)
    {
        if (_randomNumbers.TryGetValue(name, out var n))
            return n;
        
        int number;
        do
        {
            number = Ib3Random.GetInt32(1, ReplaceNames.Count * 2);
        } while (_randomNumbers.ContainsValue(number));

        _randomNumbers.Add(name, number);
        
        return number;
    }

    private static LiteralExpressionSyntax CreateNumber(int d) => SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(d));
    private static LiteralExpressionSyntax CreateString(string d) => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(d));

    private static readonly HashSet<string> ReplaceNames = new()
    {
        "STRLIST_INDEX", "PROTOLIST_INDEX", "PARAMETERCOUNT_INDEX",
        "UPVALUECOUNT_INDEX", "INSTRUCTIONSCOUNT_INDEX", "INSTRUCTIONS_INDEX",
        "CONSTANTSCOUNT_INDEX", "CONSTANTS_INDEX", "PROTOTYPESCOUNT_INDEX", "PROTOTYPES_INDEX", "MAINPROTO_INDEX",
        "VARARGLEN_INDEX", "VARARGLIST_INDEX", "UPVALUESTORE_INDEX", "UPVALUEINDEX_INDEX",
        "UPVALUEVALUE_INDEX", 
        
        "INSTRUTIONENUM_INDEX", "A_REGISTER", "B_REGISTER", "C_REGISTER", "D_REGISTER", "AUX_INDEX",
    };
    
    public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
    {
        if (node.Name is "BYTECODE_STRING")
            return SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(_bytecode));

        if (node.Name is "MAINPROTO_INDEX")
            return CreateNumber(_entryPoint + 1);

        if (ReplaceNames.Contains(node.Name)) 
            return FeatureFlag.IsEnabled(Feature.GENERATE_STRING_INSTEAD_OF_NUMBER_INDEX) ? CreateString($"{node.Name}") : CreateNumber(GetRandomNumber(node.Name));

        /*
        if (Enum.TryParse(node.Name, out IB3.ConstantType ctype) && _constantTypeMapping.TryGetValue(ctype, out var constantType))
            return CreateNumber(constantType);
        */

        return base.VisitIdentifierName(node);
    }
}