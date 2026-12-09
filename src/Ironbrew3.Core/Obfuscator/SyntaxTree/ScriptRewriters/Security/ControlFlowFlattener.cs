// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;
using Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters.Helpers;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;
using static Loretta.CodeAnalysis.Lua.SyntaxFactory;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters.Security;

public class ControlFlowFlattener : LuaSyntaxRewriter
{
    private static VariableChecker variableChecker;

    private static readonly List<string> runtimeTableNames = new();
    private static string cffTableName;
    private static int[] cffTableValues;
    private static readonly HashSet<int> usedRuntimeKeys = new();
    private static bool runtimeInitialized;

    // Per-group probabilities.
    private const int ChanceRuntimeActionPct = 60; // 40% of groups do a slot action
    private const int ChanceMutateWhenActingPct = 60; // when acting, 50% mutate vs 50% new init
    private const int ChanceRuntimeRefPerTermPct = 50; // each noise term: runtime ref vs cff_table

    private static int GetUniqueRuntimeKey()
    {
        int k;
        do
        {
            k = Ib3Random.GetInt32(10000, 1000000000);
        } while (usedRuntimeKeys.Contains(k));
        usedRuntimeKeys.Add(k);
        return k;
    }

    private static string PickRandomRuntimeTable()
    {
        if (runtimeTableNames.Count == 0) return null;
        return runtimeTableNames[Ib3Random.GetInt32(0, runtimeTableNames.Count)];
    }

    private static string BuildOpaqueExpression(
        int targetValue,
        List<(string tableName, int key, int value)> pool)
    {
        if (cffTableValues == null || cffTableValues.Length == 0)
            return targetValue.ToString();

        var numTerms = Ib3Random.GetInt32(2, 5); // 2..4 terms
        var totalOffset = 0;
        var parts = new List<(int sign, string reference)>();
        for (var i = 0; i < numTerms; i++)
        {
            var sign = Ib3Random.GetInt32(2) == 0 ? 1 : -1;

            var useRuntime = pool != null
                             && pool.Count > 0
                             && Ib3Random.GetInt32(100) < ChanceRuntimeRefPerTermPct;

            if (useRuntime)
            {
                var entry = pool[Ib3Random.GetInt32(0, pool.Count)];
                totalOffset += sign * entry.value;
                parts.Add((sign, $"{entry.tableName}[{entry.key}]"));
            }
            else
            {
                var idx = Ib3Random.GetInt32(0, cffTableValues.Length);
                totalOffset += sign * cffTableValues[idx];
                // Lua is 1-based.
                parts.Add((sign, $"{cffTableName}[{idx + 1}]"));
            }
        }

        var constant = targetValue - totalOffset;
        var result = $"({constant})";
        foreach (var (sign, reference) in parts)
        {
            result += sign == 1 ? " + " : " - ";
            result += reference;
        }
        return result;
    }
    
    private static StatementSyntax BuildLazyInitMNameAssignment(
        string mName, int nextKey, int cacheKey, string cacheTableName,
        List<(string tableName, int key, int value)> pool)
    {
        var opaqueExpr = BuildOpaqueExpression(nextKey, pool);
        var cacheRef = $"{cacheTableName}[{cacheKey}]";

        string code = Ib3Random.GetInt32(2) == 0
            ? $"if not {cacheRef} then {mName} = {opaqueExpr}; {cacheRef} = {mName}; else {mName} = {cacheRef}; end"
            : $"if {cacheRef} then {mName} = {cacheRef}; else {mName} = {opaqueExpr}; {cacheRef} = {mName}; end";

        return ParseStatement(code);
    }
    
    private static int FindMaxInsertPosition(List<StatementSyntax> statements)
    {
        for (var i = 0; i < statements.Count; i++)
        {
            if (statements[i] is ReturnStatementSyntax or BreakStatementSyntax)
                return i;
        }
        return statements.Count;
    }
    
    private static bool ContainsFunctionCall(SyntaxList<StatementSyntax> statements)
    {
        foreach (var stmt in statements)
        {
            foreach (var node in stmt.DescendantNodes())
            {
                var typeName = node.GetType().Name;
                if (typeName.Contains("Call") && typeName.EndsWith("ExpressionSyntax"))
                    return true;
            }
        }
        return false;
    }
    
    private static bool AreMutationsSafe(SyntaxList<StatementSyntax> statements, bool isTopLevel)
    {
        if (isTopLevel) return true;
        return !ContainsFunctionCall(statements);
    }

    private static StatementListSyntax CreateBinarySearchTree(List<(int Enum, StatementListSyntax @virtual, string ifName)> nodes,
        string name)
    {
        switch (nodes.Count)
        {
            case 1: // its just an operation
                return nodes[0].@virtual.NormalizeWhitespace();
            case 2: // its a branch
                var rand = 2;
                #if DEBUG
                rand = 3;
                #endif
                return Ib3Random.GetInt32(rand) switch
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

    private static List<string> GetVariables(SyntaxList<StatementSyntax> statements)
    {
        var usedVariables = new List<string>();

        foreach (var statement in statements)
        {
            switch (statement)
            {
                case LocalVariableDeclarationStatementSyntax loc:
                {
                    foreach (var var in loc.Names.Where(var => !usedVariables.Contains(var.Name)))
                    {
                        usedVariables.Add(var.Name);
                    }

                    break;
                }
                case LocalFunctionDeclarationStatementSyntax func:
                    if (!usedVariables.Contains(func.Name.Name))
                    {
                        usedVariables.Add(func.Name.Name);
                    }

                    break;
            }
        }

        return usedVariables;
    }

    private static StatementSyntax DelocalizeStatement(StatementSyntax statement)
    {
        switch (statement)
        {
            case LocalVariableDeclarationStatementSyntax localDecl:
            {
                var names = localDecl.Names.Select(name => IdentifierName(name.Name)).ToList();

                return AssignmentStatement(
                    SeparatedList<PrefixExpressionSyntax>(names),
                    localDecl.EqualsValues ?? EqualsValuesClause(SingletonSeparatedList<ExpressionSyntax>(LiteralExpression(SyntaxKind.NilLiteralExpression))));
            }
            case LocalFunctionDeclarationStatementSyntax localFunc:
            {
                var identifierName = IdentifierName(localFunc.Name.Name);

                var newAssignment = AssignmentStatement(
                    SeparatedList<PrefixExpressionSyntax>(new[] { identifierName }),
                    SeparatedList<ExpressionSyntax>(new[] { AnonymousFunctionExpression(localFunc.Parameters, localFunc.Body) })
                );

                return newAssignment;
            }
        }

        return statement;
    }

    private static StatementListSyntax FlattenControlFlow(SyntaxList<StatementSyntax> statements, bool isTopLevel = false)
    {
        if (statements.Count < 8)
            return StatementList(statements);

        var splitStatements = statements.ToList().SplitList(Ib3Random.GetInt32(2, 4), true);

        var mName = "cffMain_" + Ib3Random.GetInt32(0, 1000000000);
        var wName = mName;
        var whileKey = Ib3Random.GetInt32(splitStatements.Count + 20, splitStatements.Count + 40);

        var variables = GetVariables(statements);

        // Dispatch key generation (unchanged).
        var keys = new List<int>();
        var key = Ib3Random.GetInt32(10, splitStatements.Count + 20);
        for (var index = 0; index < splitStatements.Count + 5; index++)
        {
            do
            {
                key += Ib3Random.GetInt32(15, 50);
            } while (keys.Contains(key));

            keys.Add(key);
        }

        var mutationsSafe = runtimeInitialized && AreMutationsSafe(statements, isTopLevel);

        var cacheGroupIdx = -1;
        var cacheKey = 0;
        string cacheTableName = null;
        if (runtimeInitialized && splitStatements.Count >= 1 && runtimeTableNames.Count > 0)
        {
            cacheGroupIdx = splitStatements.Count >= 2
                ? Ib3Random.GetInt32(1, splitStatements.Count)
                : 0;
            cacheKey       = GetUniqueRuntimeKey();
            cacheTableName = PickRandomRuntimeTable();
        }

        var nodes = new List<(int Enum, StatementListSyntax @virtual, string ifName)>();
        var availablePool = new List<(string tableName, int key, int value)>();
        var last = 0;

        for (var index = 0; index < splitStatements.Count; index++)
        {
            var statementGroup = splitStatements[index];

            var modifiedStatement = new List<StatementSyntax>();
            modifiedStatement.AddRange(statementGroup.Select(DelocalizeStatement));


            var poolForThisGroup = new List<(string tableName, int key, int value)>(availablePool);

            var injectedStmts = new List<StatementSyntax>();
            var slotAdditions = new List<(string tableName, int key, int value)>();
            var slotMutations = new List<(string tableName, int key, int newValue)>();

            if (runtimeInitialized
                && runtimeTableNames.Count > 0
                && Ib3Random.GetInt32(100) < ChanceRuntimeActionPct)
            {
                var canMutate = mutationsSafe && poolForThisGroup.Count > 0;
                var willMutate = canMutate
                    && Ib3Random.GetInt32(100) < ChanceMutateWhenActingPct;

                if (willMutate)
                {
                    var existingIdx = Ib3Random.GetInt32(0, poolForThisGroup.Count);
                    var existing = poolForThisGroup[existingIdx];
                    var newValue = Ib3Random.GetInt32(-500000, 500000);

                    var expr = BuildOpaqueExpression(newValue, poolForThisGroup);
                    injectedStmts.Add(ParseStatement(
                        $"{existing.tableName}[{existing.key}] = {expr};"));

                    poolForThisGroup.RemoveAt(existingIdx);

                    slotMutations.Add((existing.tableName, existing.key, newValue));
                }
                else
                {
                    var newTable = PickRandomRuntimeTable();
                    var newKey   = GetUniqueRuntimeKey();
                    var newValue = Ib3Random.GetInt32(-500000, 500000);

                    string stmt;
                    if (mutationsSafe)
                    {
                        var expr = BuildOpaqueExpression(newValue, poolForThisGroup);
                        stmt = $"{newTable}[{newKey}] = {expr};";
                    }
                    else
                    {
                        var expr = BuildOpaqueExpression(newValue, poolForThisGroup);
                        stmt = $"if not {newTable}[{newKey}] then {newTable}[{newKey}] = {expr}; end";
                    }
                    injectedStmts.Add(ParseStatement(stmt));

                    slotAdditions.Add((newTable, newKey, newValue));
                }
            }

            StatementSyntax mNameStmt;
            if (runtimeInitialized && index == cacheGroupIdx)
            {
                mNameStmt = BuildLazyInitMNameAssignment(
                    mName, keys[index + 1], cacheKey, cacheTableName, poolForThisGroup);
            }
            else if (runtimeInitialized)
            {
                var opaque = BuildOpaqueExpression(keys[index + 1], poolForThisGroup);
                mNameStmt = ParseStatement($"{mName} = {opaque};");
            }
            else
            {
                mNameStmt = AssignmentStatement(
                    SingletonSeparatedList<PrefixExpressionSyntax>(IdentifierName(mName)),
                    EqualsValuesClause(
                        SingletonSeparatedList<ExpressionSyntax>(
                            LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(keys[index + 1]))
                        )
                    )
                );
            }
            injectedStmts.Add(mNameStmt);

            for (var i = injectedStmts.Count - 1; i > 0; i--)
            {
                var j = Ib3Random.GetInt32(0, i + 1);
                (injectedStmts[i], injectedStmts[j]) = (injectedStmts[j], injectedStmts[i]);
            }
            
            var maxInsertPos = FindMaxInsertPosition(modifiedStatement);
            foreach (var stmt in injectedStmts)
            {
                var insertPos = Ib3Random.GetInt32(maxInsertPos + 1);
                modifiedStatement.Insert(insertPos, stmt);
                maxInsertPos++;
            }

            foreach (var add in slotAdditions)
            {
                availablePool.Add(add);
            }
            foreach (var mut in slotMutations)
            {
                var idx = availablePool.FindIndex(e =>
                    e.tableName == mut.tableName && e.key == mut.key);
                if (idx >= 0)
                {
                    availablePool[idx] = (mut.tableName, mut.key, mut.newValue);
                }
            }

            nodes.Add((keys[index], StatementList(modifiedStatement), ""));

            last = index;
        }

        nodes.Add((keys[last+1], StatementList(Ib3Random.GetInt32(3) == 0 ? BreakStatement() : ParseStatement($"{wName} = {keys[last+1]};")).NormalizeWhitespace(), ""));

        var binaryTree = CreateBinarySearchTree(nodes, mName).NormalizeWhitespace();

        // can be shuffled
        variables.Insert(0, mName);

        var localNames = variables.Select(LocalDeclarationName).ToList();

        var firstLocals = LocalVariableDeclarationStatement(
            SeparatedList(localNames),
            SeparatedList(new List<ExpressionSyntax>
                {
                    LiteralExpression(SyntaxKind.NumericalLiteralExpression,
                        Literal(keys[0]))
                }
            )).NormalizeWhitespace();

        var body = List<StatementSyntax>();
        body = body.AddRange(binaryTree.Statements);

        var mainBody = StatementList(
            firstLocals,
            WhileStatement(
                BinaryExpression(
                    SyntaxKind.NotEqualsExpression,
                    IdentifierName(mName), Token(SyntaxKind.TildeEqualsToken),
                    LiteralExpression(SyntaxKind.NumericalLiteralExpression, Literal(keys[last+1]))
                ),
                StatementList(body)
            )
        ).NormalizeWhitespace();

        return mainBody.NormalizeWhitespace();
    }

    public override SyntaxNode VisitCompilationUnit(CompilationUnitSyntax node)
    {
        // runtime state setup
        cffTableName = "cffTable_" + Ib3Random.GetInt32(0, 1000000000);
        runtimeTableNames.Clear();
        usedRuntimeKeys.Clear();
        runtimeInitialized = false;

        var numTables = Ib3Random.GetInt32(3,7);
        var usedNames = new HashSet<string>();
        for (var i = 0; i < numTables; i++)
        {
            string tn;
            do
            {
                tn = "runtimeTable_" + Ib3Random.GetInt32(0, 1000000000);
            } while (!usedNames.Add(tn));
            runtimeTableNames.Add(tn);
        }

        var cffSize = Ib3Random.GetInt32(12, 24);
        cffTableValues = new int[cffSize];
        for (var i = 0; i < cffSize; i++)
        {
            cffTableValues[i] = Ib3Random.GetInt32(-500000, 500000);
        }

        runtimeInitialized = true;

        var updated = VisitList(node.Statements.Statements);
        var flattened = FlattenControlFlow(updated, isTopLevel: true);

        var finalStatements = new List<StatementSyntax>();

        var cffLiterals = string.Join(", ", cffTableValues.Select(v => v.ToString()));
        finalStatements.Add(ParseStatement($"local {cffTableName} = {{{cffLiterals}}};"));

        foreach (var tn in runtimeTableNames)
        {
            finalStatements.Add(ParseStatement($"local {tn} = {{}};"));
        }

        finalStatements.AddRange(flattened.Statements);

        return node.Update(StatementList(finalStatements), node.EndOfFileToken)
            .NormalizeWhitespace();
    }

    public override SyntaxNode VisitStatementList(StatementListSyntax node)
    {
        var updated = VisitList(node.Statements);

        if (node.Parent is DoStatementSyntax)
            return node.Update(updated);

        variableChecker = new VariableChecker();
        variableChecker.Visit(node);
        return node.Update(FlattenControlFlow(node.Statements, isTopLevel: false).Statements).NormalizeWhitespace();
    }

    public override SyntaxNode VisitLocalFunctionDeclarationStatement(LocalFunctionDeclarationStatementSyntax node)
    {
        // Prevent the generalised iterators and interpreter loops from being flattened
        if (node.Name.Name is "iterator" or "dispatch" or "wrapped" || node.Name.Name.Contains("read"))
            return node;

        variableChecker = new VariableChecker();
        variableChecker.Visit(node);
        return LocalFunctionDeclarationStatement(node.Name, node.Parameters,
            FlattenControlFlow(VisitList(node.Body.Statements), isTopLevel: false));
    }

    public override SyntaxNode VisitFunctionDeclarationStatement(FunctionDeclarationStatementSyntax node)
    {
        var updated = VisitList(node.Body.Statements);
        variableChecker = new VariableChecker();
        variableChecker.Visit(node);
        return FunctionDeclarationStatement(node.Name, node.Parameters, FlattenControlFlow(updated, isTopLevel: false))
            .NormalizeWhitespace();
    }

    public override SyntaxNode VisitAnonymousFunctionExpression(AnonymousFunctionExpressionSyntax node)
    {
        // Prevent replica C api from being flattened
        if (node.Parent.IsKind(SyntaxKind.LogicalOrExpression))
            return node;

        variableChecker = new VariableChecker();
        variableChecker.Visit(node);
        return AnonymousFunctionExpression(node.Parameters, FlattenControlFlow(VisitList(node.Body.Statements), isTopLevel: false))
            .NormalizeWhitespace();
    }

    public override SyntaxNode? VisitNumericForStatement(NumericForStatementSyntax node)
    {
        // Prevents running on the character set loop
        if (node.Identifier.Name is "code")
        {
            return node;
        }

        variableChecker = new VariableChecker();
        variableChecker.Visit(node);
        return NumericForStatement(node.Identifier, node.InitialValue, node.FinalValue, node.StepValue, FlattenControlFlow(VisitList(node.Body.Statements), isTopLevel: false))
            .NormalizeWhitespace();
    }

    // Prevent string unpacking from being flattened
    public override SyntaxNode? VisitFunctionCallExpression(FunctionCallExpressionSyntax node) => node.Expression is IdentifierNameSyntax { Name: "string_gsub" } ? node : base.VisitFunctionCallExpression(node);
}
