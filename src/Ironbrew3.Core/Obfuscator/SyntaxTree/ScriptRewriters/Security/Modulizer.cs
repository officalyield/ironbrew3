// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details.

using System.Security.Cryptography;
using System.Text;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;
using static Loretta.CodeAnalysis.Lua.SyntaxFactory;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters.Security;

public class Modulizer : LuaSyntaxRewriter
{
    private static readonly List<string> methodDefs = new();
    private static readonly HashSet<string> usedNames = new();
    private static readonly List<string> realMethodNames = new();
    private static readonly List<string> fakeMethodNames = new();

    private static readonly List<HarvestedSnippet> harvestedSnippets = new();

    private static string moduleName;
    private static string entryName;

    private static readonly HashSet<string> SkipFunctionNames =
        new(StringComparer.Ordinal)
        {
            "dispatch",
            "wrapClosure",
        };


    private const int ChanceExtractAtPositionPct    = 75;
    private const int MinChunkLen                   = 2;
    private const int MaxChunkLen                   = 80;
    private const int ExtractionsPerListMax         = 500;

    private const int ChanceExtractLocalVarRhsPct   = 40;
    
    private const int NumFakeMethodsMin             = 4;
    private const int NumFakeMethodsMax             = 10;
    private const int FakeMethodMinParams           = 1;
    private const int FakeMethodMaxParams           = 6;
    private const int FakeBodyMinOps                = 3;
    private const int FakeBodyMaxOps                = 9;

    private const int ChanceUseHarvestedSnippetPct  = 80;

    private const string IdentChars =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private static readonly string[] OpaqueFalsePatterns =
    {
        "false",
        "1 > 2",
        "0 == 1",
        "nil == 0",
        "not true",
        "'' == '.'",
        "type(1) == 'string'",
        "(1 + 1) == 3",
        "#'' > 0",
        "1 ~= 1",
        "'a' == 'b'",
    };

    private static readonly string[] FakeParamPool =
    {
        "a", "b", "c", "d", "e", "x", "y", "z",
        "n", "i", "k", "v", "t",
        "cnt", "idx", "val", "tmp", "res", "len",
        "pos", "off", "buf", "node", "data",
    };

    private static readonly HashSet<string> LuaKeywords =
        new(StringComparer.Ordinal)
        {
            "and", "break", "do", "else", "elseif", "end",
            "false", "for", "function", "goto", "if", "in",
            "local", "nil", "not", "or", "repeat", "return",
            "then", "true", "until", "while",
        };

    private int GenerateNumName()
    {
        int number;
        do
        {
            number = Ib3Random.GetInt32(-10000, 10000);
        } while (usedNames.Contains(number.ToString()));

        usedNames.Add(number.ToString());

        return number;
    }
    
    private static string GenerateName(string prefix)
    {
        string name;
        var attempts = 0;
        do
        {
            var maxLen = 3 + attempts / 64;
            var len = Ib3Random.GetInt32(1, maxLen);
            var sb = new StringBuilder(prefix);
            for (var i = 0; i < len; i++)
                sb.Append(IdentChars[Ib3Random.GetInt32(IdentChars.Length)]);
            name = sb.ToString();
            attempts++;
        } while (LuaKeywords.Contains(name) || !usedNames.Add(name));
        return name;
    }

    private int skipDepth = 0;
    private readonly HashSet<SyntaxNode> anonSkipTargets = new();
    private bool InSkipContext => skipDepth > 0;

    private readonly Stack<HashSet<string>> scopes = new();

    private void AddLocal(string name) => scopes.Peek().Add(name);
    private void PushScope() => scopes.Push(new HashSet<string>());
    private void PopScope()  => scopes.Pop();

    private HashSet<string> FlatLocals()
    {
        var all = new HashSet<string>();
        foreach (var s in scopes)
            foreach (var n in s) all.Add(n);
        return all;
    }

    private void AddParameterNamesToScope(ParameterListSyntax plist)
    {
        foreach (var p in plist.Parameters)
        {
            var t = p.ToString().Trim();
            if (t != "...") AddLocal(t);
        }
    }
    private void CollectAnonSkipTargets(SyntaxNode root)
    {
        anonSkipTargets.Clear();

        foreach (var anon in root.DescendantNodes()
                                 .OfType<AnonymousFunctionExpressionSyntax>())
        {
            if (IsAnonInSkipContext(anon))
                anonSkipTargets.Add(anon);
        }
    }

    private static bool IsAnonInSkipContext(AnonymousFunctionExpressionSyntax anon)
    {
        var lvd = FindAncestor<LocalVariableDeclarationStatementSyntax>(anon);
        if (lvd is not null && lvd.EqualsValues is not null)
        {
            var values = lvd.EqualsValues.Values.ToList();
            var names  = lvd.Names.ToList();
            for (var i = 0; i < values.Count && i < names.Count; i++)
            {
                if (ReferenceEquals(values[i], anon)
                    && SkipFunctionNames.Contains(names[i].Name))
                    return true;
            }
        }

        var asn = FindAncestor<AssignmentStatementSyntax>(anon);
        if (asn is not null && asn.EqualsValues is not null)
        {
            var values = asn.EqualsValues.Values.ToList();
            var vars   = asn.Variables.ToList();
            for (var i = 0; i < values.Count && i < vars.Count; i++)
            {
                if (!ReferenceEquals(values[i], anon)) continue;

                var name = vars[i] switch
                {
                    IdentifierNameSyntax id => id.Name,
                    _ => LastNameSegment(vars[i].ToString()),
                };
                if (SkipFunctionNames.Contains(name))
                    return true;
            }
        }

        var parent = anon.Parent;
        if (parent is not null
            && parent is not LocalVariableDeclarationStatementSyntax
            && parent is not AssignmentStatementSyntax
            && parent is not EqualsValuesClauseSyntax)
        {
            var parentText = parent.ToString().TrimStart();
            foreach (var skipName in SkipFunctionNames)
            {
                if (!parentText.StartsWith(skipName, StringComparison.Ordinal)) continue;
                if (parentText.Length == skipName.Length) continue;

                var nextChar = parentText[skipName.Length];
                if (char.IsLetterOrDigit(nextChar) || nextChar == '_') continue;

                var rest = parentText.Substring(skipName.Length).TrimStart();
                // Accept
                if (!rest.StartsWith("=", StringComparison.Ordinal)) continue;
                if (rest.StartsWith("==", StringComparison.Ordinal)) continue;

                var afterEq = rest.Substring(1).TrimStart();
                if (afterEq.StartsWith("function", StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    private static T FindAncestor<T>(SyntaxNode n) where T : SyntaxNode
    {
        for (var c = n.Parent; c is not null; c = c.Parent)
            if (c is T match) return match;
        return null;
    }

    private static string LastNameSegment(string fullName)
    {
        var dot = fullName.LastIndexOf('.');
        var col = fullName.LastIndexOf(':');
        var idx = Math.Max(dot, col);
        return (idx >= 0 ? fullName.Substring(idx + 1) : fullName).Trim();
    }

    public override SyntaxNode VisitLocalVariableDeclarationStatement(
        LocalVariableDeclarationStatementSyntax node)
    {
        if (node.EqualsValues is null)
        {
            foreach (var n in node.Names) AddLocal(n.Name);
            return node;
        }
        var newValues = (EqualsValuesClauseSyntax)Visit(node.EqualsValues);
        foreach (var n in node.Names) AddLocal(n.Name);
        return node.WithEqualsValues(newValues);
    }

    public override SyntaxNode VisitLocalFunctionDeclarationStatement(
        LocalFunctionDeclarationStatementSyntax node)
    {
        AddLocal(node.Name.Name);

        var enterSkip = SkipFunctionNames.Contains(node.Name.Name);
        if (enterSkip) skipDepth++;

        PushScope();
        AddParameterNamesToScope(node.Parameters);
        var newBody = (StatementListSyntax)Visit(node.Body);
        PopScope();

        if (enterSkip) skipDepth--;

        return LocalFunctionDeclarationStatement(node.Name, node.Parameters, newBody);
    }

    public override SyntaxNode VisitAnonymousFunctionExpression(
        AnonymousFunctionExpressionSyntax node)
    {
        var enterSkip = anonSkipTargets.Contains(node);
        if (enterSkip) skipDepth++;

        PushScope();
        AddParameterNamesToScope(node.Parameters);
        var newBody = (StatementListSyntax)Visit(node.Body);
        PopScope();

        if (enterSkip) skipDepth--;

        return AnonymousFunctionExpression(node.Parameters, newBody);
    }

    public override SyntaxNode VisitFunctionDeclarationStatement(
        FunctionDeclarationStatementSyntax node)
    {
        var lastSeg = LastNameSegment(node.Name.ToString());
        var enterSkip = SkipFunctionNames.Contains(lastSeg);
        if (enterSkip) skipDepth++;

        PushScope();
        AddParameterNamesToScope(node.Parameters);
        var newBody = (StatementListSyntax)Visit(node.Body);
        PopScope();

        if (enterSkip) skipDepth--;

        return FunctionDeclarationStatement(node.Name, node.Parameters, newBody);
    }

    public override SyntaxNode VisitNumericForStatement(NumericForStatementSyntax node)
    {
        var init  = (ExpressionSyntax)Visit(node.InitialValue);
        var final = (ExpressionSyntax)Visit(node.FinalValue);
        var step  = node.StepValue is null ? null : (ExpressionSyntax)Visit(node.StepValue);
        PushScope();
        AddLocal(node.Identifier.Name);
        var body = (StatementListSyntax)Visit(node.Body);
        PopScope();
        return NumericForStatement(node.Identifier, init, final, step, body);
    }

    public override SyntaxNode VisitGenericForStatement(GenericForStatementSyntax node)
    {
        var newExprs = new List<ExpressionSyntax>();
        foreach (var e in node.Expressions)
            newExprs.Add((ExpressionSyntax)Visit(e));
        PushScope();
        foreach (var ident in node.Identifiers) AddLocal(ident.Name);
        var body = (StatementListSyntax)Visit(node.Body);
        PopScope();
        return node.WithExpressions(SeparatedList(newExprs)).WithBody(body);
    }

    public override SyntaxNode VisitDoStatement(DoStatementSyntax node)
    {
        PushScope();
        var body = (StatementListSyntax)Visit(node.Body);
        PopScope();
        return DoStatement(body);
    }

    public override SyntaxNode VisitWhileStatement(WhileStatementSyntax node)
    {
        var cond = (ExpressionSyntax)Visit(node.Condition);
        PushScope();
        var body = (StatementListSyntax)Visit(node.Body);
        PopScope();
        return WhileStatement(cond, body);
    }

    public override SyntaxNode VisitRepeatUntilStatement(RepeatUntilStatementSyntax node)
    {
        PushScope();
        var body = (StatementListSyntax)Visit(node.Body);
        var cond = (ExpressionSyntax)Visit(node.Condition);
        PopScope();
        return RepeatUntilStatement(body, cond);
    }

    public override SyntaxNode VisitIfStatement(IfStatementSyntax node)
    {
        var cond = (ExpressionSyntax)Visit(node.Condition);
        PushScope();
        var body = (StatementListSyntax)Visit(node.Body);
        PopScope();

        var elseIfs = new List<ElseIfClauseSyntax>();
        foreach (var eic in node.ElseIfClauses)
        {
            var eicCond = (ExpressionSyntax)Visit(eic.Condition);
            PushScope();
            var eicBody = (StatementListSyntax)Visit(eic.Body);
            PopScope();
            elseIfs.Add(ElseIfClause(eicCond, eicBody));
        }

        ElseClauseSyntax elseClause = null;
        if (node.ElseClause is not null)
        {
            PushScope();
            var eBody = (StatementListSyntax)Visit(node.ElseClause.ElseBody);
            PopScope();
            elseClause = ElseClause(eBody);
        }
        return IfStatement(cond, body, List(elseIfs), elseClause);
    }

    public override SyntaxNode VisitStatementList(StatementListSyntax node)
    {
        if (InSkipContext)
        {
            var plain = new List<StatementSyntax>();
            foreach (var stmt in node.Statements)
                plain.Add((StatementSyntax)Visit(stmt));
            return StatementList(plain);
        }

        var input  = node.Statements.ToList();
        var output = new List<StatementSyntax>();

        var extractionsDone   = 0;
        var deadBranchesAdded = 0;
        var i = 0;

        while (i < input.Count)
        {

            var remaining = input.Count - i;
            var tryExtract =
                extractionsDone < ExtractionsPerListMax
                && remaining >= MinChunkLen
                && Ib3Random.GetInt32(100) < ChanceExtractAtPositionPct;

            if (tryExtract && TryExtractChunkAt(input, i, out var callStmt, out var consumed))
            {
                output.Add(callStmt);
                extractionsDone++;
                i += consumed;
                continue;
            }

            if (input[i] is LocalVariableDeclarationStatementSyntax lvd
                && lvd.EqualsValues is not null
                && Ib3Random.GetInt32(100) < ChanceExtractLocalVarRhsPct
                && TryExtractLocalVarRhs(lvd, out var lvReplacement))
            {
                output.Add(lvReplacement);
                extractionsDone++;
                foreach (var n in lvd.Names) AddLocal(n.Name);
                i++;
                continue;
            }

            var visited = (StatementSyntax)Visit(input[i]);
            output.Add(visited);
            i++;
        }

        return StatementList(output);
    }

    private bool TryExtractChunkAt(
        List<StatementSyntax> input, int i,
        out StatementSyntax callStmt, out int consumed)
    {
        callStmt = null;
        consumed = 0;

        var maxLen = Math.Min(MaxChunkLen, input.Count - i);
        if (maxLen < MinChunkLen) return false;

        var length = Ib3Random.GetInt32(MinChunkLen, maxLen + 1);
        var chunk  = input.GetRange(i, length);

        var enclosing = FlatLocals();

        var analyzer = new FreeVariableAnalyzer(enclosing);
        foreach (var s in chunk) analyzer.Visit(s);

        if (!analyzer.IsSafeToExtract) return false;

        var captures = analyzer.CapturedReads
            .Union(analyzer.CapturedWrites)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
        var writes = analyzer.CapturedWrites
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        var methodName = GenerateNumName();//GenerateName("");
        realMethodNames.Add(methodName.ToString());

        var paramList = string.Join(", ", captures);

        var body = new StringBuilder();
        foreach (var s in chunk)
            body.AppendLine(s.NormalizeWhitespace().ToFullString());
        if (writes.Count > 0)
            body.AppendLine($"return {string.Join(", ", writes)};");

        methodDefs.Add($"[{methodName}] = function({paramList})\n{body}end");

        var callArgs = string.Join(", ", captures);
        var callText = writes.Count > 0
            ? $"{string.Join(", ", writes)} = {moduleName}[{methodName}]({callArgs});"
            : $"{moduleName}[{methodName}]({callArgs});";

        callStmt = ParseStatement(callText);
        consumed = length;
        return true;
    }

    private bool TryExtractLocalVarRhs(
        LocalVariableDeclarationStatementSyntax lvd,
        out StatementSyntax replacement)
    {
        replacement = null;
        if (lvd.EqualsValues is null) return false;

        var values = lvd.EqualsValues.Values.ToList();
        if (values.Count == 0) return false;

        var enclosing = FlatLocals();
        var analyzer = new ExpressionAnalyzer(enclosing);
        foreach (var v in values) analyzer.Visit(v);

        if (analyzer.HasTopLevelVararg) return false;
        if (analyzer.HasClosureWithUpvalues) return false;

        var captures = analyzer.CapturedReads
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        var methodName = GenerateNumName(); //GenerateName("");
        realMethodNames.Add(methodName.ToString());

        var paramList = string.Join(", ", captures);
        var rhsText = string.Join(", ",
            values.Select(v => v.NormalizeWhitespace().ToFullString()));

        methodDefs.Add(
            $"[{methodName}] = function({paramList})\nreturn {rhsText};\nend");

        var namesText = string.Join(", ", lvd.Names.Select(n => n.Name));
        var callArgs = string.Join(", ", captures);
        var replacementText =
            $"local {namesText} = {moduleName}[{methodName}]({callArgs});";

        try
        {
            replacement = ParseStatement(replacementText);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildFakeMethod(string methodName, List<string> allMethods)
    {
        var paramCount = Ib3Random.GetInt32(FakeMethodMinParams, FakeMethodMaxParams + 1);
        var paramNames = new List<string>();
        while (paramNames.Count < paramCount)
        {
            var p = FakeParamPool[Ib3Random.GetInt32(FakeParamPool.Length)];
            if (!paramNames.Contains(p)) paramNames.Add(p);
        }
        
        

        var locals = new List<string>(paramNames);
        var body = new StringBuilder();

        var numOps = Ib3Random.GetInt32(FakeBodyMinOps, FakeBodyMaxOps + 1);
        for (var op = 0; op < numOps; op++)
        {
            string? line = null;
            if (harvestedSnippets.Count > 0
                && Ib3Random.GetInt32(100) < ChanceUseHarvestedSnippetPct)
            {
                line = BuildHarvestedSnippetLine(locals, paramNames);
            }

            line ??= BuildFakeOperation(op, locals, allMethods);
            body.AppendLine(line);
        }

        if (locals.Count > 0 && Ib3Random.GetInt32(100) < 60)
        {
            var retCount = Ib3Random.GetInt32(1, Math.Min(3, locals.Count) + 1);
            var rets = new List<string>();
            for (var r = 0; r < retCount; r++)
                rets.Add(locals[Ib3Random.GetInt32(locals.Count)]);
            body.AppendLine($"return {string.Join(", ", rets)};");
        }

        return $"[{methodName}] = function({string.Join(", ", paramNames)})\n{body}end";
    }

    private static string? BuildHarvestedSnippetLine(List<string> availableLocals, List<string> harvestedLocals)
    {
        if (harvestedSnippets.Count == 0) return null;

        var snippet = harvestedSnippets[
            Ib3Random.GetInt32(harvestedSnippets.Count)];

        var renames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var freeName in snippet.CleanFreeNames)
        {
            string target;
            if (availableLocals.Count > 0)
                target = availableLocals[Ib3Random.GetInt32(availableLocals.Count)];
            else
                target = FakeParamPool[Ib3Random.GetInt32(FakeParamPool.Length)];
            renames[freeName] = target;
        }

        try
        {
            var renamer = new IdentifierRenamer(renames, harvestedLocals);
            var rewritten = renamer.Visit(snippet.Statement);
            
            return rewritten.NormalizeWhitespace().ToFullString();
        }
        catch
        {
            return null;
        }
    }

    private static void HarvestSnippetsFromTree(SyntaxNode root)
    {
        foreach (var stmt in root.DescendantNodes().OfType<StatementSyntax>())
        {
            var analyzer = new SnippetAnalyzer();
            analyzer.Visit(stmt);

            if (!analyzer.IsSafe) continue;

            var cleanFree = analyzer.FreeIdentifiers
                .Where(n => !analyzer.BoundNames.Contains(n))
                .ToList();

            harvestedSnippets.Add(new HarvestedSnippet
            {
                Statement = stmt,
                FreeIdentifiers = analyzer.FreeIdentifiers,
                BoundNames = analyzer.BoundNames,
                CleanFreeNames = cleanFree,
            });
        }
    }

    private class HarvestedSnippet
    {
        public required SyntaxNode Statement;
        public required HashSet<string> FreeIdentifiers;
        public required HashSet<string> BoundNames;
        public required List<string> CleanFreeNames;
    }

    private static string BuildFakeOperation(int opIndex, List<string> locals, List<string> allMethods)
    {
        var kind = Ib3Random.GetInt32(7);

        switch (kind)
        {
            case 0:
            {
                if (locals.Count == 0) goto case 1;
                var target = locals[Ib3Random.GetInt32(locals.Count)];
                var opSym  = new[] { "+", "-", "*" }[Ib3Random.GetInt32(3)];
                var rhs    = Ib3Random.GetInt32(100) < 50 && locals.Count > 1
                    ? locals[Ib3Random.GetInt32(locals.Count)]
                    : Ib3Random.GetInt32(1, 64).ToString();
                return $"{target} = ({target} or 0) {opSym} {rhs};";
            }

            case 1:
            {
                var name = $"v{opIndex}_{Ib3Random.GetInt32(0, 10000)}";
                locals.Add(name);
                var seed = locals.Count > 1 && Ib3Random.GetInt32(2) == 0
                    ? locals[Ib3Random.GetInt32(locals.Count - 1)]
                    : Ib3Random.GetInt32(0, 256).ToString();
                return $"local {name} = {seed};";
            }

            case 2:
            {
                var m = allMethods[Ib3Random.GetInt32(allMethods.Count)];
                var argCount = Ib3Random.GetInt32(0, Math.Min(4, locals.Count + 1));
                var args = new List<string>();
                for (var k = 0; k < argCount; k++)
                    args.Add(locals.Count > 0 && Ib3Random.GetInt32(100) < 70
                        ? locals[Ib3Random.GetInt32(locals.Count)]
                        : Ib3Random.GetInt32(0, 100).ToString());
                return $"{moduleName}[{m}]({string.Join(", ", args)});";
            }

            case 3:
            {
                var cond = locals.Count > 0
                    ? $"{locals[Ib3Random.GetInt32(locals.Count)]} ~= nil"
                    : "true";
                var inner = locals.Count > 0
                    ? $"{locals[Ib3Random.GetInt32(locals.Count)]} = "
                      + $"{Ib3Random.GetInt32(0, 100)}"
                    : "";
                return $"if {cond} then {inner}; end";
            }

            case 4:
            {
                var limit = Ib3Random.GetInt32(2, 10);
                var counter = $"i{opIndex}_{Ib3Random.GetInt32(0, 10000)}";
                var inner = locals.Count > 0
                    ? $"{locals[Ib3Random.GetInt32(locals.Count)]} = "
                      + $"({locals[Ib3Random.GetInt32(locals.Count)]} or 0) + {counter}"
                    : "";
                return $"for {counter} = 1, {limit} do {inner}; end";
            }

            case 5:
            {
                var cnt = $"c{opIndex}_{Ib3Random.GetInt32(0, 10000)}";
                locals.Add(cnt);
                var start = Ib3Random.GetInt32(1, 8);
                return $"local {cnt} = {start}; repeat {cnt} = {cnt} - 1; until {cnt} <= 0;";
            }

            default:
            {
                var t = $"t{opIndex}_{Ib3Random.GetInt32(0, 10000)}";
                locals.Add(t);
                var key = Ib3Random.GetInt32(1, 16);
                var val = locals.Count > 0
                    ? locals[Ib3Random.GetInt32(locals.Count)]
                    : Ib3Random.GetInt32(0, 100).ToString();
                return $"local {t} = {{}}; {t}[{key}] = {val};";
            }
        }
    }

    public override SyntaxNode VisitCompilationUnit(CompilationUnitSyntax node)
    {
        methodDefs.Clear();
        usedNames.Clear();
        realMethodNames.Clear();
        fakeMethodNames.Clear();
        harvestedSnippets.Clear();

        moduleName = GenerateName("_IB_MODULIZER_");
        entryName = GenerateNumName().ToString();// GenerateName("");

        CollectAnonSkipTargets(node);

        HarvestSnippetsFromTree(node);

        var numFakes = Ib3Random.GetInt32(NumFakeMethodsMin, NumFakeMethodsMax + 1);
        for (var i = 0; i < numFakes; i++)
            fakeMethodNames.Add(GenerateNumName().ToString());

        skipDepth = 0;
        scopes.Clear();
        PushScope();

        var rewritten = (StatementListSyntax)Visit(node.Statements);
        var topLevel  = rewritten.NormalizeWhitespace().ToFullString();

        PopScope();

        var allMethods = realMethodNames.Concat(fakeMethodNames).ToList();
        foreach (var fakeName in fakeMethodNames)
            methodDefs.Add(BuildFakeMethod(fakeName, allMethods));

        if (methodDefs.Count == 0) return node;
        
        methodDefs.Add(
            $"[{entryName}] = function()\n" +
            $"return function(...)\n{topLevel}\nend\n" +
            $"end");

        for (var x = methodDefs.Count - 1; x > 0; x--)
        {
            var y = Ib3Random.GetInt32(0, x + 1);
            (methodDefs[x], methodDefs[y]) = (methodDefs[y], methodDefs[x]);
        }


        var methodsText = string.Join(",\n", methodDefs);

        var finalSource =
            $"local {moduleName};\n" +
            $"{moduleName} = {{\n{methodsText}\n}};\n" +
            $"return {moduleName}[{entryName}]()(...);\n";

        var parsed = LuaSyntaxTree.ParseText(
            finalSource,
            new LuaParseOptions(LuaSyntaxOptions.All));

        var errs = parsed.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        if (errs.Count > 0)
        {
            var msg = string.Join("\n", errs.Select(e => e.ToString()));
            throw new InvalidOperationException(
                $"Modulizer produced invalid Lua:\n{msg}\n\n--- Source ---\n{finalSource}");
        }

        return parsed.GetRoot().NormalizeWhitespace();
    }

    private class FreeVariableAnalyzer : LuaSyntaxWalker
    {
        private readonly HashSet<string> enclosingLocals;
        private readonly Stack<HashSet<string>> chunkScopes = new();

        public HashSet<string> CapturedReads  { get; } = new();
        public HashSet<string> CapturedWrites { get; } = new();

        public bool HasReturn    { get; private set; }
        public bool HasBreak     { get; private set; }
        public bool HasGoto      { get; private set; }
        public bool HasLabel     { get; private set; }
        public bool HasVararg    { get; private set; }
        public bool HasLocalDecl { get; private set; }

        public bool IsSafeToExtract
            => !HasReturn && !HasBreak && !HasGoto && !HasLabel
               && !HasVararg && !HasLocalDecl;

        public FreeVariableAnalyzer(IEnumerable<string> enclosing)
        {
            enclosingLocals = new HashSet<string>(enclosing);
            chunkScopes.Push(new HashSet<string>());
        }

        private bool IsChunkLocal(string name)
        {
            foreach (var s in chunkScopes)
                if (s.Contains(name)) return true;
            return false;
        }

        private bool IsEnclosing(string name)
            => !IsChunkLocal(name) && enclosingLocals.Contains(name);

        private void AddChunkLocal(string name) => chunkScopes.Peek().Add(name);
        private void Push() => chunkScopes.Push(new HashSet<string>());
        private void Pop()  => chunkScopes.Pop();

        private void AddParams(ParameterListSyntax plist)
        {
            foreach (var p in plist.Parameters)
            {
                var t = p.ToString().Trim();
                if (t != "...") AddChunkLocal(t);
            }
        }

        public override void VisitReturnStatement(ReturnStatementSyntax node)
        {
            HasReturn = true;
            base.VisitReturnStatement(node);
        }

        public override void VisitBreakStatement(BreakStatementSyntax node) => HasBreak = true;
        public override void VisitGotoStatement(GotoStatementSyntax node) => HasGoto = true;
        public override void VisitGotoLabelStatement(GotoLabelStatementSyntax node) => HasLabel = true;
        public override void VisitVarArgExpression(VarArgExpressionSyntax node) => HasVararg = true;

        public override void VisitLocalVariableDeclarationStatement(
            LocalVariableDeclarationStatementSyntax node)
        {
            HasLocalDecl = true;
            if (node.EqualsValues != null) Visit(node.EqualsValues);
            foreach (var n in node.Names) AddChunkLocal(n.Name);
        }

        public override void VisitLocalFunctionDeclarationStatement(
            LocalFunctionDeclarationStatementSyntax node)
        {
            HasLocalDecl = true;
            AddChunkLocal(node.Name.Name);
            Push();
            AddParams(node.Parameters);
            Visit(node.Body);
            Pop();
        }

        public override void VisitFunctionDeclarationStatement(FunctionDeclarationStatementSyntax node)
        {
            HasLocalDecl = true;
            Push();
            AddParams(node.Parameters);
            Visit(node.Body);
            Pop();
        }

        public override void VisitAssignmentStatement(AssignmentStatementSyntax node)
        {
            foreach (var lhs in node.Variables)
            {
                if (lhs is IdentifierNameSyntax id)
                {
                    if (IsEnclosing(id.Name))
                        CapturedWrites.Add(id.Name);
                }
                else
                {
                    Visit(lhs);
                }
            }
            if (node.EqualsValues != null) Visit(node.EqualsValues);
        }

        public override void VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (IsEnclosing(node.Name))
                CapturedReads.Add(node.Name);
        }

        public override void VisitAnonymousFunctionExpression(AnonymousFunctionExpressionSyntax node)
        {
            Push(); AddParams(node.Parameters); Visit(node.Body); Pop();
        }

        public override void VisitNumericForStatement(NumericForStatementSyntax node)
        {
            Visit(node.InitialValue);
            Visit(node.FinalValue);
            if (node.StepValue != null) Visit(node.StepValue);
            Push(); AddChunkLocal(node.Identifier.Name); Visit(node.Body); Pop();
        }

        public override void VisitGenericForStatement(GenericForStatementSyntax node)
        {
            foreach (var e in node.Expressions) Visit(e);
            Push();
            foreach (var id in node.Identifiers) AddChunkLocal(id.Name);
            Visit(node.Body);
            Pop();
        }

        public override void VisitDoStatement(DoStatementSyntax node)
        {
            Push(); Visit(node.Body); Pop();
        }

        public override void VisitWhileStatement(WhileStatementSyntax node)
        {
            Visit(node.Condition);
            Push(); Visit(node.Body); Pop();
        }

        public override void VisitRepeatUntilStatement(RepeatUntilStatementSyntax node)
        {
            Push(); Visit(node.Body); Visit(node.Condition); Pop();
        }

        public override void VisitIfStatement(IfStatementSyntax node)
        {
            Visit(node.Condition);
            Push(); Visit(node.Body); Pop();
            foreach (var eic in node.ElseIfClauses)
            {
                Visit(eic.Condition);
                Push(); Visit(eic.Body); Pop();
            }
            if (node.ElseClause != null)
            {
                Push(); Visit(node.ElseClause.ElseBody); Pop();
            }
        }
    }
    
    private class ExpressionAnalyzer : LuaSyntaxWalker
    {
        private readonly HashSet<string> enclosingLocals;
        private readonly Stack<HashSet<string>> chunkScopes = new();
        private int closureDepth = 0;

        public HashSet<string> CapturedReads { get; } = new();
        public bool HasTopLevelVararg    { get; private set; }
        public bool HasClosureWithUpvalues { get; private set; }

        public ExpressionAnalyzer(IEnumerable<string> enclosing)
        {
            enclosingLocals = new HashSet<string>(enclosing);
            chunkScopes.Push(new HashSet<string>());
        }

        private bool IsChunkLocal(string name)
        {
            foreach (var s in chunkScopes)
                if (s.Contains(name)) return true;
            return false;
        }

        private bool IsEnclosing(string name)
            => !IsChunkLocal(name) && enclosingLocals.Contains(name);

        private void AddChunkLocal(string name) => chunkScopes.Peek().Add(name);
        private void Push() => chunkScopes.Push(new HashSet<string>());
        private void Pop()  => chunkScopes.Pop();

        private void AddParams(ParameterListSyntax plist)
        {
            foreach (var p in plist.Parameters)
            {
                var t = p.ToString().Trim();
                if (t != "...") AddChunkLocal(t);
            }
        }

        public override void VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (!IsEnclosing(node.Name)) return;

            if (closureDepth > 0)
            {
                HasClosureWithUpvalues = true;
            }
            else
            {
                CapturedReads.Add(node.Name);
            }
        }

        public override void VisitVarArgExpression(VarArgExpressionSyntax node)
        {
            if (closureDepth == 0)
                HasTopLevelVararg = true;
        }

        public override void VisitAnonymousFunctionExpression(
            AnonymousFunctionExpressionSyntax node)
        {
            closureDepth++;
            Push();
            AddParams(node.Parameters);
            Visit(node.Body);
            Pop();
            closureDepth--;
        }

        public override void VisitLocalFunctionDeclarationStatement(
            LocalFunctionDeclarationStatementSyntax node)
        {
            AddChunkLocal(node.Name.Name);
            closureDepth++;
            Push();
            AddParams(node.Parameters);
            Visit(node.Body);
            Pop();
            closureDepth--;
        }

        public override void VisitFunctionDeclarationStatement(
            FunctionDeclarationStatementSyntax node)
        {
            closureDepth++;
            Push();
            AddParams(node.Parameters);
            Visit(node.Body);
            Pop();
            closureDepth--;
        }

        public override void VisitLocalVariableDeclarationStatement(
            LocalVariableDeclarationStatementSyntax node)
        {
            if (node.EqualsValues != null) Visit(node.EqualsValues);
            foreach (var n in node.Names) AddChunkLocal(n.Name);
        }

        public override void VisitNumericForStatement(NumericForStatementSyntax node)
        {
            Visit(node.InitialValue);
            Visit(node.FinalValue);
            if (node.StepValue != null) Visit(node.StepValue);
            Push(); AddChunkLocal(node.Identifier.Name); Visit(node.Body); Pop();
        }

        public override void VisitGenericForStatement(GenericForStatementSyntax node)
        {
            foreach (var e in node.Expressions) Visit(e);
            Push();
            foreach (var id in node.Identifiers) AddChunkLocal(id.Name);
            Visit(node.Body);
            Pop();
        }

        public override void VisitDoStatement(DoStatementSyntax node)
        {
            Push(); Visit(node.Body); Pop();
        }

        public override void VisitWhileStatement(WhileStatementSyntax node)
        {
            Visit(node.Condition);
            Push(); Visit(node.Body); Pop();
        }

        public override void VisitRepeatUntilStatement(RepeatUntilStatementSyntax node)
        {
            Push(); Visit(node.Body); Visit(node.Condition); Pop();
        }

        public override void VisitIfStatement(IfStatementSyntax node)
        {
            Visit(node.Condition);
            Push(); Visit(node.Body); Pop();
            foreach (var eic in node.ElseIfClauses)
            {
                Visit(eic.Condition);
                Push(); Visit(eic.Body); Pop();
            }
            if (node.ElseClause != null)
            {
                Push(); Visit(node.ElseClause.ElseBody); Pop();
            }
        }

        public override void VisitAssignmentStatement(AssignmentStatementSyntax node)
        {
            foreach (var lhs in node.Variables)
            {
                if (lhs is IdentifierNameSyntax id)
                {
                    if (IsEnclosing(id.Name))
                        HasClosureWithUpvalues = true;
                }
                else
                {
                    Visit(lhs);
                }
            }
            if (node.EqualsValues != null) Visit(node.EqualsValues);
        }
    }

    private class SnippetAnalyzer : LuaSyntaxWalker
    {
        public bool IsSafe { get; private set; } = true;
        public HashSet<string> FreeIdentifiers { get; } = new();
        public HashSet<string> BoundNames     { get; } = new();

        private readonly Stack<HashSet<string>> scopes = new();
        private int functionDepth = 0;
        private int loopDepth     = 0;

        public SnippetAnalyzer()
        {
            scopes.Push(new HashSet<string>());
        }

        private bool IsBoundInScope(string name)
        {
            foreach (var s in scopes)
                if (s.Contains(name)) return true;
            return false;
        }

        private void Bind(string name)
        {
            scopes.Peek().Add(name);
            BoundNames.Add(name);
        }

        private void Push() => scopes.Push(new HashSet<string>());
        private void Pop()  => scopes.Pop();

        // --- Safety checks

        public override void VisitReturnStatement(ReturnStatementSyntax node)
        {
            if (functionDepth == 0) IsSafe = false;
            base.VisitReturnStatement(node);
        }

        public override void VisitBreakStatement(BreakStatementSyntax node)
        {
            if (loopDepth == 0) IsSafe = false;
        }

        public override void VisitGotoStatement(GotoStatementSyntax node)
            => IsSafe = false;

        public override void VisitGotoLabelStatement(GotoLabelStatementSyntax node)
            => IsSafe = false;

        public override void VisitVarArgExpression(VarArgExpressionSyntax node)
        {
            if (functionDepth == 0) IsSafe = false;
        }

        // --- Free / bound tracking

        public override void VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (!IsBoundInScope(node.Name))
                FreeIdentifiers.Add(node.Name);
        }

        public override void VisitLocalVariableDeclarationStatement(
            LocalVariableDeclarationStatementSyntax node)
        {
            if (node.EqualsValues != null) Visit(node.EqualsValues);
            foreach (var n in node.Names) Bind(n.Name);
        }

        public override void VisitLocalFunctionDeclarationStatement(
            LocalFunctionDeclarationStatementSyntax node)
        {
            Bind(node.Name.Name);

            var savedLoop = loopDepth;
            loopDepth = 0;
            functionDepth++;
            Push();
            foreach (var p in node.Parameters.Parameters)
            {
                var t = p.ToString().Trim();
                if (t != "...") Bind(t);
            }
            Visit(node.Body);
            Pop();
            functionDepth--;
            loopDepth = savedLoop;
        }

        public override void VisitFunctionDeclarationStatement(
            FunctionDeclarationStatementSyntax node)
        {
            var savedLoop = loopDepth;
            loopDepth = 0;
            functionDepth++;
            Push();
            foreach (var p in node.Parameters.Parameters)
            {
                var t = p.ToString().Trim();
                if (t != "...") Bind(t);
            }
            Visit(node.Body);
            Pop();
            functionDepth--;
            loopDepth = savedLoop;
        }

        public override void VisitAnonymousFunctionExpression(
            AnonymousFunctionExpressionSyntax node)
        {
            var savedLoop = loopDepth;
            loopDepth = 0;
            functionDepth++;
            Push();
            foreach (var p in node.Parameters.Parameters)
            {
                var t = p.ToString().Trim();
                if (t != "...") Bind(t);
            }
            Visit(node.Body);
            Pop();
            functionDepth--;
            loopDepth = savedLoop;
        }

        public override void VisitNumericForStatement(NumericForStatementSyntax node)
        {
            Visit(node.InitialValue);
            Visit(node.FinalValue);
            if (node.StepValue != null) Visit(node.StepValue);

            loopDepth++;
            Push();
            Bind(node.Identifier.Name);
            Visit(node.Body);
            Pop();
            loopDepth--;
        }

        public override void VisitGenericForStatement(GenericForStatementSyntax node)
        {
            foreach (var e in node.Expressions) Visit(e);

            loopDepth++;
            Push();
            foreach (var id in node.Identifiers) Bind(id.Name);
            Visit(node.Body);
            Pop();
            loopDepth--;
        }

        public override void VisitDoStatement(DoStatementSyntax node)
        {
            Push(); Visit(node.Body); Pop();
        }

        public override void VisitWhileStatement(WhileStatementSyntax node)
        {
            Visit(node.Condition);
            loopDepth++;
            Push(); Visit(node.Body); Pop();
            loopDepth--;
        }

        public override void VisitRepeatUntilStatement(RepeatUntilStatementSyntax node)
        {
            loopDepth++;
            Push();
            Visit(node.Body);
            Visit(node.Condition);
            Pop();
            loopDepth--;
        }

        public override void VisitIfStatement(IfStatementSyntax node)
        {
            Visit(node.Condition);
            Push(); Visit(node.Body); Pop();
            foreach (var eic in node.ElseIfClauses)
            {
                Visit(eic.Condition);
                Push(); Visit(eic.Body); Pop();
            }
            if (node.ElseClause != null)
            {
                Push(); Visit(node.ElseClause.ElseBody); Pop();
            }
        }
    }

    private class IdentifierRenamer : LuaSyntaxRewriter
    {
        private readonly Dictionary<string, string> renames;
        private readonly List<string> unnamedIdentifiers;
        public IdentifierRenamer(Dictionary<string, string> renames, List<string> harvestedLocals)
        {
            this.renames = renames;
            unnamedIdentifiers = harvestedLocals;
        }
        
        public override SyntaxNode VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (renames.TryGetValue(node.Name, out var newName))
                return IdentifierName(newName);

            if (unnamedIdentifiers.Count < 10)
            {
                unnamedIdentifiers.Add(node.Name);
                return node;
            }
            
            return IdentifierName(unnamedIdentifiers[Ib3Random.GetInt32(unnamedIdentifiers.Count)]);
        }
    }
}
