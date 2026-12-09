// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Security.Cryptography;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

using static Loretta.CodeAnalysis.Lua.SyntaxFactory;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;

public class ControlFlowRewriter(bool writeAsAssignment = false) : LuaSyntaxRewriter
{
    private static StatementListSyntax CreateBinarySearchTree(List<(int Enum, StatementListSyntax @virtual, string ifName)> nodes,
        string name)
    {
        switch (nodes.Count)
        {
            case 1: // Its just an operation
                return nodes[0].@virtual.NormalizeWhitespace();
            case 2: // Its a branch
                return Ib3Random.GetInt32(2) switch
                {
                    0 => StatementList(IfStatement(
                        //ParseExpression($"{name} > {OpaquePredicateGenerator.GenerateFastOpaquePredicate(nodes[0].Enum + Ib3Random.GetInt32(2, 10))}"), // 10 can be changed to any number between 0 - 10
                        ParseExpression($"{name} > {nodes[0].Enum + Ib3Random.GetInt32(2, 10)}"),
                        nodes[1].@virtual,
                        [],
                        ElseClause(nodes[0].@virtual.NormalizeWhitespace())
                    )),

                    1 => StatementList(IfStatement(
                        //ParseExpression($"{name} < {OpaquePredicateGenerator.GenerateFastOpaquePredicate(nodes[1].Enum - Ib3Random.GetInt32(2, 10))}"),
                        ParseExpression($"{name} < {nodes[1].Enum - Ib3Random.GetInt32(2, 10)}"),
                        nodes[0].@virtual,
                        [],
                        ElseClause(nodes[1].@virtual.NormalizeWhitespace())
                    )),
                    
                    // TODO REMOVE THIS
                    2 => StatementList(IfStatement(
                        ParseExpression($"{name} == {nodes[0].Enum}"),
                        nodes[0].@virtual,
                        [],
                        ElseClause(nodes[1].@virtual.NormalizeWhitespace())
                    )),
                    _ => throw new ArgumentOutOfRangeException()
                };
            default:
                var orderedList = nodes.OrderBy(o => o.Enum).ToList();
                var (split1, split2) = (orderedList.Take(orderedList.Count / 2).ToList(),
                    orderedList.Skip(orderedList.Count / 2).ToList());

                return Ib3Random.GetInt32(2) switch
                {
                    0 => StatementList(IfStatement(
                        ParseExpression($"{name} <= {split1.Last().Enum}"),
                        CreateBinarySearchTree(split1, name).NormalizeWhitespace(),
                        new SyntaxList<ElseIfClauseSyntax>(),
                        ElseClause(CreateBinarySearchTree(split2, name).NormalizeWhitespace())
                    )),
                    1 => StatementList(IfStatement(
                        ParseExpression($"{name} >= {split2.First().Enum}"),
                        CreateBinarySearchTree(split2, name).NormalizeWhitespace(),
                        new SyntaxList<ElseIfClauseSyntax>(),
                        ElseClause(CreateBinarySearchTree(split1, name).NormalizeWhitespace())
                    )),
                    _ => throw new ArgumentOutOfRangeException()
                };
        }
    }
    
    
    public override SyntaxNode? VisitStatementList(StatementListSyntax node)
    {

        var newStatements = StatementList();
        foreach (var statement in node.Statements)
        {
            if (statement is IfStatementSyntax ifStatement)
            {
                var ifBody = ifStatement.Body;
                var elseifClauses = ifStatement.ElseIfClauses;
                var elseClause = ifStatement.ElseClause;
                if (elseifClauses.Count == 0 && elseClause != null)
                {
                    if (Ib3Random.GetInt32(1, 11) <= 5)
                    {
                        newStatements = newStatements.AddStatements(ifStatement);
                        continue;
                    }
                    
                    // Transform simple if-else statement
                    var condition = ifStatement.Condition;

                    if (condition is not BinaryExpressionSyntax)
                    {
                        newStatements = newStatements.AddStatements(ifStatement);
                        continue;
                    }
                    
                    if (condition is BinaryExpressionSyntax condBinary)
                    {
                        //if (condBinary.OperatorToken == Token(SyntaxKind.TildeEqualsToken)) // fuck loretta
                        if (condBinary.OperatorToken.NormalizeWhitespace().ToString() == "~=")
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }
                    }
                    
                    if (condition is BinaryExpressionSyntax condBinary2)
                    {
                        if (condBinary2.Right is IdentifierNameSyntax || condBinary2.Left is IdentifierNameSyntax { Name: "_IB_CONDITION_RESULT_" })
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }

                        if (condBinary2.Right is LiteralExpressionSyntax lit)
                        {
                            // fuck loretta WHY lit.Token == Token(SyntaxKind.FalseKeyword) doesnt work
                            if (lit.IsKind(SyntaxKind.NilLiteralExpression) || lit.IsKind(SyntaxKind.FalseLiteralExpression))
                            {
                                newStatements = newStatements.AddStatements(ifStatement);
                                continue;
                            }
                            
                        }
                    }

                    var ifKey = Ib3Random.GetInt32(5, 10000000);
                    var elseKey = Ib3Random.GetInt32(5, 10000000);
            
                    while (elseKey == ifKey)
                    {
                        elseKey = Ib3Random.GetInt32(5, 10000000);
                    }
                    
                    if (writeAsAssignment)
                    {
                        var assignment = AssignmentStatement(
                            SeparatedList([(PrefixExpressionSyntax)IdentifierName("_IB_CONDITION_RESULT_")]),
                            EqualsValuesClause(SeparatedList([
                                (ExpressionSyntax)BinaryExpression(
                                    SyntaxKind.LogicalAndExpression,
                                    ParenthesizedExpression(condition),
                                    Token(SyntaxKind.AndKeyword),
                                    BinaryExpression(
                                        SyntaxKind.LogicalOrExpression,
                                        LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(ifKey)),
                                        Token(SyntaxKind.OrKeyword),
                                        LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(elseKey))
                                    )
                                )
                            ]))
                        );
                        newStatements = newStatements.AddStatements(assignment);
                    }
                    else
                    {
                        var localAssignment = LocalVariableDeclarationStatement(
                            SeparatedList([LocalDeclarationName("_IB_CONDITION_RESULT_")]),
                            EqualsValuesClause(SeparatedList([(ExpressionSyntax)BinaryExpression(
                                SyntaxKind.LogicalAndExpression,
                                ParenthesizedExpression(condition),
                                Token(SyntaxKind.AndKeyword),
                                BinaryExpression(
                                    SyntaxKind.LogicalOrExpression,
                                    LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(ifKey)),
                                    Token(SyntaxKind.OrKeyword),
                                    LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(elseKey))
                                )
                            )]))
                        );
                        newStatements = newStatements.AddStatements(localAssignment);
                    }
                    
                    
                    var nodes = new List<(int Enum, StatementListSyntax @virtual, string ifName)>
                    {
                        (ifKey, ifBody, "if"),
                        (elseKey, elseClause.ElseBody, "else")
                    };
                    // order nodes by Enum
                    nodes = nodes.OrderBy(o => o.Enum).ToList();
                    var aaa = CreateBinarySearchTree(nodes, "_IB_CONDITION_RESULT_");
                    foreach (var bbb in aaa.Statements)
                    {
                        newStatements = newStatements.AddStatements(bbb);
                    }
                }
                else if (ifStatement.ElseIfClauses.Count > 0 && elseClause == null)
                {
                    if (Ib3Random.GetInt32(1, 11) <= 5)
                    {
                        newStatements = newStatements.AddStatements(ifStatement);
                        continue;
                    }
                    
                    var condition = ifStatement.Condition;
                    
                    if (condition is not BinaryExpressionSyntax)
                    {
                        newStatements = newStatements.AddStatements(ifStatement);
                        continue;
                    }
                    
                    if (condition is BinaryExpressionSyntax condBinary)
                    {
                        //if (condBinary.OperatorToken == Token(SyntaxKind.TildeEqualsToken)) // fuck loretta
                        if (condBinary.OperatorToken.NormalizeWhitespace().ToString() == "~=")
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }
                    }
                    
                    if (condition is BinaryExpressionSyntax condBinary2)
                    {
                        if (condBinary2.Right is IdentifierNameSyntax || condBinary2.Left is IdentifierNameSyntax { Name: "_IB_CONDITION_RESULT_" })
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }

                        if (condBinary2.Right is LiteralExpressionSyntax lit)
                        {
                            
                            if (lit.IsKind(SyntaxKind.NilLiteralExpression) || lit.IsKind(SyntaxKind.FalseLiteralExpression))
                            {
                                newStatements = newStatements.AddStatements(ifStatement);
                                continue;
                            }
                            
                        }
                    }
                    
                    var elseifConditions = new List<ExpressionSyntax>();
                    foreach (var elseifClause in elseifClauses)
                    {
                        elseifConditions.Add(elseifClause.Condition);

                        if (elseifClause.Condition is not BinaryExpressionSyntax elseifClauseCondition) continue;
                        if (elseifClauseCondition is not BinaryExpressionSyntax)
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }
                    
                        if (elseifClauseCondition is BinaryExpressionSyntax condBinary3)
                        {
                            //if (condBinary.OperatorToken == Token(SyntaxKind.TildeEqualsToken)) // fuck loretta
                            if (condBinary3.OperatorToken.NormalizeWhitespace().ToString() == "~=")
                            {
                                newStatements = newStatements.AddStatements(ifStatement);
                                continue;
                            }
                        }

                        if (elseifClauseCondition is not BinaryExpressionSyntax condBinary4) continue;
                        if (condBinary4.Right is IdentifierNameSyntax || condBinary4.Left is IdentifierNameSyntax { Name: "_IB_CONDITION_RESULT_" })
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }

                        if (condBinary4.Right is not LiteralExpressionSyntax lit) continue;
                        if (lit.IsKind(SyntaxKind.NilLiteralExpression) || lit.IsKind(SyntaxKind.FalseLiteralExpression))
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }
                    }
                    
                    var ifKey = Ib3Random.GetInt32(5, 10000000);
                    var elseIfKeys = new List<int>();
                    for (var i = 0; i < elseifClauses.Count; i++)
                    {
                        var key = Ib3Random.GetInt32(5, 10000000);
                        while (elseIfKeys.Contains(key) || key == ifKey)
                        {
                            key = Ib3Random.GetInt32(5, 10000000);
                        }
                        elseIfKeys.Add(key);
                    }

                    var elseifConditionKeys = new List<(ExpressionSyntax, int)>();
                    foreach (var a in elseifConditions)
                    {
                        elseifConditionKeys.Add((a, elseIfKeys[elseifConditions.IndexOf(a)]));
                    }
                    
                    // write all elseifConditions
                    // branch = (condition) and 1 or (condition) and 2 or (condition) and 3 or 4
                    
                    if (writeAsAssignment)
                    {
                        var assignment = AssignmentStatement(
                            SeparatedList([(PrefixExpressionSyntax)IdentifierName("_IB_CONDITION_RESULT_")]),
                            EqualsValuesClause(SeparatedList([(ExpressionSyntax)BinaryExpression(
                                SyntaxKind.LogicalAndExpression,
                                ParenthesizedExpression(condition),
                                Token(SyntaxKind.AndKeyword),
                                elseifConditionKeys.Aggregate< (ExpressionSyntax, int), ExpressionSyntax>(
                                    LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(ifKey)),
                                    (current, pair) => BinaryExpression(
                                        SyntaxKind.LogicalOrExpression,
                                        current,
                                        Token(SyntaxKind.OrKeyword),
                                        BinaryExpression(
                                            SyntaxKind.LogicalAndExpression,
                                            ParenthesizedExpression(pair.Item1),
                                            Token(SyntaxKind.AndKeyword),
                                            LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(pair.Item2))
                                        )
                                    )
                                )
                            )]))
                        );
                        newStatements = newStatements.AddStatements(assignment);
                    }
                    else
                    {
                        var localAssignment = LocalVariableDeclarationStatement(
                            SeparatedList([LocalDeclarationName("_IB_CONDITION_RESULT_")]),
                            EqualsValuesClause(SeparatedList([
                                (ExpressionSyntax)BinaryExpression(
                                    SyntaxKind.LogicalAndExpression,
                                    ParenthesizedExpression(condition),
                                    Token(SyntaxKind.AndKeyword),
                                    elseifConditionKeys.Aggregate<(ExpressionSyntax, int), ExpressionSyntax>(
                                        LiteralExpression(SyntaxKind.NumericalLiteralExpression,
                                            Literal(ifKey)),
                                        (current, pair) => BinaryExpression(
                                            SyntaxKind.LogicalOrExpression,
                                            current,
                                            Token(SyntaxKind.OrKeyword),
                                            BinaryExpression(
                                                SyntaxKind.LogicalAndExpression,
                                                ParenthesizedExpression(pair.Item1),
                                                Token(SyntaxKind.AndKeyword),
                                                LiteralExpression(SyntaxKind.NumericalLiteralExpression,
                                                    Literal(pair.Item2))
                                            )
                                        )
                                    )
                                )
                            ]))
                        );
                        newStatements = newStatements.AddStatements(localAssignment);
                    }
                    // create ifs with CreateBinarySearchTree
                    
                    var nodes = new List<(int Enum, StatementListSyntax @virtual, string ifName)>();
                    nodes.Add((ifKey, ifBody, "if"));
                    for (var i = 0; i < elseifClauses.Count; i++)
                    {
                        nodes.Add((elseIfKeys[i], elseifClauses[i].Body, "elseif"));
                    }
                    nodes = nodes.OrderBy(o => o.Enum).ToList();
                    var aaa = CreateBinarySearchTree(nodes, "_IB_CONDITION_RESULT_");

                    foreach (var bbb in aaa.Statements)
                    {
                        newStatements = newStatements.AddStatements(bbb);
                    }
                    

                }
                else if (ifStatement.ElseIfClauses.Count > 0 && elseClause != null)
                {
                    if (Ib3Random.GetInt32(1, 11) <= 4)
                    {
                        newStatements = newStatements.AddStatements(ifStatement);
                        continue;
                    }
                    
                    // Transform if-elseif-else statement
                    var condition = ifStatement.Condition;
                    
                    if (condition is not BinaryExpressionSyntax)
                    {
                        newStatements = newStatements.AddStatements(ifStatement);
                        continue;
                    }
                    
                    if (condition is BinaryExpressionSyntax condBinary)
                    {
                        //if (condBinary.OperatorToken == Token(SyntaxKind.TildeEqualsToken)) // fuck loretta
                        if (condBinary.OperatorToken.NormalizeWhitespace().ToString() == "~=")
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }
                    }
                    
                    if (condition is BinaryExpressionSyntax condBinary2)
                    {
                        if (condBinary2.Right is IdentifierNameSyntax || condBinary2.Left is IdentifierNameSyntax { Name: "_IB_CONDITION_RESULT_" })
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }

                        if (condBinary2.Right is LiteralExpressionSyntax lit)
                        {
                            if (lit.IsKind(SyntaxKind.NilLiteralExpression) || lit.IsKind(SyntaxKind.FalseLiteralExpression))
                            {
                                newStatements = newStatements.AddStatements(ifStatement);
                                continue;
                            }
                            
                        }
                    }
                    
                    var elseifConditions = new List<ExpressionSyntax>();
                    foreach (var elseifClause in elseifClauses)
                    {
                        elseifConditions.Add(elseifClause.Condition);

                        if (elseifClause.Condition is not BinaryExpressionSyntax elseifClauseCondition) continue;
                        if (elseifClauseCondition is not BinaryExpressionSyntax)
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }
                    
                        if (elseifClauseCondition is BinaryExpressionSyntax condBinary3)
                        {
                            //if (condBinary.OperatorToken == Token(SyntaxKind.TildeEqualsToken)) // fuck loretta
                            if (condBinary3.OperatorToken.NormalizeWhitespace().ToString() == "~=")
                            {
                                newStatements = newStatements.AddStatements(ifStatement);
                                continue;
                            }
                        }

                        if (elseifClauseCondition is not BinaryExpressionSyntax condBinary4) continue;
                        if (condBinary4.Right is IdentifierNameSyntax || condBinary4.Left is IdentifierNameSyntax { Name: "_IB_CONDITION_RESULT_" })
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }

                        if (condBinary4.Right is not LiteralExpressionSyntax lit) continue;
                        if (lit.IsKind(SyntaxKind.NilLiteralExpression) || lit.IsKind(SyntaxKind.FalseLiteralExpression))
                        {
                            newStatements = newStatements.AddStatements(ifStatement);
                            continue;
                        }
                    }

                    var ifKey = Ib3Random.GetInt32(5, 10000000);
                    var elseIfKeys = new List<int>();
                    for (var i = 0; i < elseifClauses.Count; i++)
                    {
                        var key = Ib3Random.GetInt32(5, 10000000);
                        while (elseIfKeys.Contains(key) || key == ifKey)
                        {
                            key = Ib3Random.GetInt32(5, 10000000);
                        }

                        elseIfKeys.Add(key);
                    }

                    var elseKey = Ib3Random.GetInt32(5, 10000000);
                    while (elseKey == ifKey || elseIfKeys.Contains(elseKey))
                    {
                        elseKey = Ib3Random.GetInt32(5, 10000000);
                    }

                    var elseifConditionKeys = new List<(ExpressionSyntax, int)>();
                    foreach (var a in elseifConditions)
                    {
                        elseifConditionKeys.Add((a, elseIfKeys[elseifConditions.IndexOf(a)]));
                    }
                    
                    if (writeAsAssignment)
                    {
                        var assignment = AssignmentStatement(
                            SeparatedList([(PrefixExpressionSyntax)IdentifierName("_IB_CONDITION_RESULT_")]),
                            EqualsValuesClause(SeparatedList([
                                (ExpressionSyntax)BinaryExpression(
                                    SyntaxKind.LogicalAndExpression,
                                    ParenthesizedExpression(condition),
                                    Token(SyntaxKind.AndKeyword),
                                    elseifConditionKeys.Aggregate< (ExpressionSyntax, int), ExpressionSyntax>(
                                        LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(ifKey)),
                                        (current, pair) => BinaryExpression(
                                            SyntaxKind.LogicalOrExpression,
                                            current,
                                            Token(SyntaxKind.OrKeyword),
                                            BinaryExpression(
                                                SyntaxKind.LogicalAndExpression,
                                                ParenthesizedExpression(pair.Item1),
                                                Token(SyntaxKind.AndKeyword),
                                                LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(pair.Item2))
                                            )
                                        )
                                    )
                                )
                            ]))
                        );
                        
                        var withElseStat = ParseStatement(assignment.NormalizeWhitespace() + $" or {elseKey}");
                        assignment = (AssignmentStatementSyntax)withElseStat;
                        newStatements = newStatements.AddStatements(assignment);
                    }
                    else
                    {
                        var localAssignment = LocalVariableDeclarationStatement(
                            SeparatedList([LocalDeclarationName("_IB_CONDITION_RESULT_")]),
                            EqualsValuesClause(SeparatedList([
                                (ExpressionSyntax)BinaryExpression(
                                    SyntaxKind.LogicalAndExpression,
                                    ParenthesizedExpression(condition),
                                    Token(SyntaxKind.AndKeyword),
                                    elseifConditionKeys.Aggregate<(ExpressionSyntax, int), ExpressionSyntax>(
                                        LiteralExpression(SyntaxKind.NumericalLiteralExpression,
                                            Literal(ifKey)),
                                        (current, pair) => BinaryExpression(
                                            SyntaxKind.LogicalOrExpression,
                                            current,
                                            Token(SyntaxKind.OrKeyword),
                                            BinaryExpression(
                                                SyntaxKind.LogicalAndExpression,
                                                ParenthesizedExpression(pair.Item1),
                                                Token(SyntaxKind.AndKeyword),
                                                LiteralExpression(SyntaxKind.NumericalLiteralExpression,
                                                    Literal(pair.Item2))
                                            )
                                        )
                                    )
                                )
                            ]))
                        );
                        
                        var withElseStat = ParseStatement(localAssignment.NormalizeWhitespace() + $" or {elseKey}");
                        localAssignment = (LocalVariableDeclarationStatementSyntax)withElseStat;
                        newStatements = newStatements.AddStatements(localAssignment);
                    }
                    
                    var nodes = new List<(int Enum, StatementListSyntax @virtual, string ifName)>();
                    nodes.Add((ifKey, ifBody, "if"));
                    for (var i = 0; i < elseifClauses.Count; i++)
                    {
                        nodes.Add((elseIfKeys[i], elseifClauses[i].Body, "elseif"));
                    }
                    nodes.Add((elseKey, elseClause.ElseBody, "else"));
                    
                    nodes = nodes.OrderBy(o => o.Enum).ToList();
                    var aaa = CreateBinarySearchTree(nodes, "_IB_CONDITION_RESULT_");
                    foreach (var bbb in aaa.Statements)
                    {
                        newStatements = newStatements.AddStatements(bbb);
                    }
                }
                else
                {
                    newStatements = newStatements.AddStatements(statement);
                }

            }
            else
            {
                newStatements = newStatements.AddStatements(statement);
            }
        }
        
        return base.VisitStatementList(newStatements);
    }
    
    public override SyntaxNode? VisitLocalFunctionDeclarationStatement(LocalFunctionDeclarationStatementSyntax node)
    {
        // Prevent the generalised iterators and interpreter loops from being flattened
        if (node.Name.Name is "iterator" or "dispatch" || node.Name.Name.Contains("read"))
            return node; 
        
        return base.VisitLocalFunctionDeclarationStatement(node);
    }
    
}

