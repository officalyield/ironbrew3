// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

using static Loretta.CodeAnalysis.Lua.SyntaxFactory;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;

/// <summary>
/// Randomizes if statements are wrapped in do end.
/// </summary>
internal class DoStatementRewriter : LuaSyntaxRewriter
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static StatementSyntax DoIfy(StatementSyntax node) => node is LocalVariableDeclarationStatementSyntax or LocalFunctionDeclarationStatementSyntax || Ib3Random.GetInt32(0, 12) != 0 ? node : DoStatement(StatementList(node!));

    public override SyntaxNode? VisitStatementList(StatementListSyntax node)
    {
        var statements = VisitList(node.Statements);
        var newStatements = statements.Select(DoIfy).ToList();

        return StatementList(newStatements);
    }
}
