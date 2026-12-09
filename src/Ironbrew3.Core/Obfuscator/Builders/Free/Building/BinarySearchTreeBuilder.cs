// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;

using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua.Syntax;

using static Loretta.CodeAnalysis.Lua.SyntaxFactory;

namespace Ironbrew3.Core.Obfuscator.Builders.Free.Building;

internal static class BinarySearchTreeBuilder
{
    public static StatementListSyntax CreateBinarySearchTree(List<Virtual> virtuals, string enumName = "enum")
    {
        switch (virtuals.Count)
        {
            case 1: // Its just an operation
                return virtuals[0].GetVirtual().NormalizeWhitespace();
            case 2: // Its a branch
                return Ib3Random.GetInt32(3) switch
                {
                    0 => StatementList(IfStatement(
                        ParseExpression($"{enumName} > {virtuals[0].Enum}"),
                        virtuals[1].GetVirtual(),
                        new SyntaxList<ElseIfClauseSyntax>(),
                        ElseClause(virtuals[0].GetVirtual().NormalizeWhitespace())
                    )),
                    1 => StatementList(IfStatement(
                        ParseExpression($"{enumName} == {virtuals[0].Enum}"),
                        virtuals[0].GetVirtual(),
                        new SyntaxList<ElseIfClauseSyntax>(),
                        ElseClause(virtuals[1].GetVirtual().NormalizeWhitespace())
                    )),
                    2 => StatementList(IfStatement(
                        ParseExpression($"{enumName} < {virtuals[1].Enum}"),
                        virtuals[0].GetVirtual(),
                        new SyntaxList<ElseIfClauseSyntax>(),
                        ElseClause(virtuals[1].GetVirtual().NormalizeWhitespace())
                    )),
                    3 => StatementList(IfStatement(
                        ParseExpression($"{enumName} ~= {virtuals[0].Enum}"),
                        virtuals[1].GetVirtual(),
                        new SyntaxList<ElseIfClauseSyntax>(),
                        ElseClause(virtuals[0].GetVirtual().NormalizeWhitespace())
                    )),
                };
            default:
                var orderedList = virtuals.OrderBy(o => o.Enum).ToList();
                var (split1, split2) = (orderedList.Take(orderedList.Count / 2).ToList(),
                    orderedList.Skip(orderedList.Count / 2).ToList());

                return Ib3Random.GetInt32(2) switch
                {
                    0 => StatementList(IfStatement(
                        ParseExpression($"{enumName} <= {split1.Last().Enum}"),
                        CreateBinarySearchTree(split1, enumName).NormalizeWhitespace(),
                        new SyntaxList<ElseIfClauseSyntax>(),
                        ElseClause(CreateBinarySearchTree(split2, enumName).NormalizeWhitespace())
                    )),
                    1 => StatementList(IfStatement(
                        ParseExpression($"{enumName} >= {split2.First().Enum}"),
                        CreateBinarySearchTree(split2, enumName).NormalizeWhitespace(),
                        new SyntaxList<ElseIfClauseSyntax>(),
                        ElseClause(CreateBinarySearchTree(split1, enumName).NormalizeWhitespace())
                    ))
                };
        }
    }
}