// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters.Security;

public class OpaquePredicateGenerator
{
    

    /// <summary>
    /// Generates a predicate: (Condition and Target or Fake).
    /// </summary>
    /// <param name="targetValue">The primary value to be returned when the condition is met.</param>
    /// <param name="maxRandom">The upper bound for chance of random generation (default is 4).</param>
    /// <param name="fakeValue">The value used for the "dead" or "fake" code path (default is -1).</param>
    public static string GenerateOpaquePredicate(double targetValue, int maxRandom = 4, double fakeValue = -1)
    {
        var strat = Ib3Random.GetInt32(0, maxRandom);
        return strat switch
        {
            0 => GenerateBranchingPredicate(targetValue, fakeValue),
            1 => GenerateDirectPredicate(targetValue),
            //2 => GenerateFastOpaquePredicate(targetValue),
            _ => targetValue.ToString()
        };
    }
    public static string GenerateBranchingPredicate(double targetValue, double fakeValue = -1)
    {
        if (Math.Abs(fakeValue - (-1)) < 0.001)
            fakeValue = Ib3Random.GetInt32(1000, 9999);

        var strat = Ib3Random.GetInt32(0, 16);

        return strat switch
        {
            0 => GenerateSquareRule(targetValue, fakeValue),
            1 => GenerateModuloRule(targetValue, fakeValue),
            2 => GenerateAbsRule(targetValue, fakeValue),
            3 => GeneratePlusZeroRule(targetValue, fakeValue),
            4 => GenerateDivSelfRule(targetValue, fakeValue),
            5 => GenerateStringLenRule(targetValue, fakeValue),
            6 => GenerateSubStrRule(targetValue, fakeValue),
            7 => GenerateByteRule(targetValue, fakeValue),
            8 => $"( (#{{}} == 0) and {targetValue} or {fakeValue} )",
            9 => $"( (not not true) and {targetValue} or {fakeValue} )",
            10 => $"( (({targetValue} or false) == {targetValue}) and {targetValue} or {fakeValue} )",
            11 => $"( (({targetValue} and true) == {targetValue}) and {fakeValue} or {targetValue} )",
            12 => $"( (({targetValue} * 1) == {targetValue}) and {targetValue} or {fakeValue} )",
            13 => $"( (({targetValue} - {targetValue}) == 0) and {targetValue} or {fakeValue} )",
            _ => targetValue.ToString()
        };
    }
    public static string GenerateDirectPredicate(double targetValue)
    {
        var strat = Ib3Random.GetInt32(0, 10);

        return strat switch
        {
            0 => $"( {targetValue} + #{{}} )",
            
            1 => $"( ({targetValue} * 2) / 2 )",
            2 => $"( ({targetValue} + {targetValue}) - {targetValue} )",
            
            3 => $"( ({targetValue}^2) / {targetValue} )",
            4 => $"( {targetValue} * (2 - 1) )",
            
            5 => $"( {targetValue} + (# 'a' - 1) )",
            
            6 => $"( {targetValue} + (true and 0 or 999) )",
            
            
            7 => $"( (function() local k = {{}}; return ({{ [k] = {targetValue} }})[k] end)() )",
            8 => $"( (function() local t = {{}}; t[t] = {targetValue}; return t[t] end)() )",
            
            _ => targetValue.ToString()
        };
    }
    
    public static string GenerateFastOpaquePredicate(double target)
    {
        var strat = Ib3Random.GetInt32(0, 60);
        var r = Ib3Random.GetInt32(10, 100);
        var fake = Ib3Random.GetInt32(1000, 9999);
        
        return strat switch
        {
            0 => $"( ({{}} == {{}} and {fake} or {target}) )",
            1 => $"( ({{ [{target}] = true }})[{target}] and {target} or {fake} )",
            2 => $"( ({{ [{fake}] = {target} }})[{fake}] )",
            3 => $"( ({{ [{target}] = {target} }})[{{}}] or {target} )",
            4 => $"( ({{{{}} == {{}}}})[1] and {fake} or {target} )",
            5 => $"( ({{{{ {target} }}}})[1][1] )",

            6 => $"( (not not (0)) and {target} or {fake} )",
            7 => $"( (not not ('')) and {target} or {fake} )",
            8 => $"( (false or {target}) )", 
            9 => $"( (true and {target} or {fake}) )",
            10 => $"( (nil and {fake} or {target}) )",
            11 => $"( ((true and {target}) or {fake}) )",
            //12 => $"( (not (1 == '1') and {target} or {fake}) )",
            //13 => $"( ( (1 < 2 and 3 < 4) and {target} or {fake} ) )",
            14 => $"( ( (not nil and not false) and {target} or {fake} ) )",

            15 => $"( (#{{[1]={r}, [2]={r}, [3]={r}}} == 3 and {target} or {fake}) )",
            //16 => $"( (#{{[1]={r}, [1.5]={r}}} == 1 and {target} or {fake}) )", Something is fucked with decimal numbers here
            17 => $"( (#{{[100]={r}}} == 0 and {target} or {fake}) )",
            //18 => $"( (#{{1, 2, 3, nil, 5}} == 3 and {fake} or {target}) )",
            //19 => $"( (#{{1, 2, nil}} == 2 and {target} or {fake}) )",

            20 => $"( ({target} + ({r} * 0)) )",
            21 => $"( (({target} * 2) - {target}) )",
            22 => $"( (({r} ^ 0) * {target}) )",
            23 => $"( (({target} % {target + 1})) )",
            24 => $"( (({target} + {r}) - {r}) )",
            25 => $"( (({target} / 1)) )",
            26 => $"( (({target} * {r}) / {r}) )",
            27 => $"( (({r} - {r} + {target})) )",
            28 => $"( (({target} .. '') == '{target}' and {target} or {fake}) )",
            29 => $"( ((0 and {target} or {fake})) )",

            30 => $"( ({{ [{r}] = {{ [{r}] = {target} }} }})[{r}][{r}] )",
            31 => $"( ({{ [{target}] = {{ }} }})[{target}] and {target} or {fake} )",
            32 => $"( ({{ [({target})] = {target} }})[({target})] )",
            33 => $"( ({{ [false] = {target}, [true] = {fake} }})[false] )",
            34 => $"( ({{ [1] = {target} }})[1.0] )",

            35 => $"( ('{target}' == '{target}' and {target} or {fake}) )",
            36 => $"( ('a' .. 'b' == 'ab' and {target} or {fake}) )",
            37 => $"( ('' .. '' == '' and {target} or {fake}) )",
            38 => $"( ('{r}' .. '{r}' == '{r}{r}' and {target} or {fake}) )",
            39 => $"( (# ' ' == 1 and {target} or {fake}) )",
            40 => $"( (# '' == 0 and {target} or {fake}) )",

            41 => $"( ( (1 == 1 and 2 == 2 and 3 == 3) and {target} or {fake} ) )",
            42 => $"( ( (false or false or true) and {target} or {fake} ) )",
            43 => $"( ( (nil or {target}) ) )",
            44 => $"( ( (true and {target} or nil) ) )",
            
            //45 => $"(({{ [{{ }}] = {fake} }})[{{ }}] or {target})",
            //48 => $"( ({{ [{target} + 0.0] = {target} }})[{target}] )",
            //49 => $"( ({{ {{ {{ {{ {target} }} }} }} }})[1][1][1][1] )",
            //50 => $"( ({{ [{fake}] = {target} }})[ ({{ [1] = {fake} }})[1] ] )",
            51 => $"( ({{ ['{target}'] = {fake}, [{target}] = {target} }})[{target}] )",
            52 => $"( ({{ [1 == 1] = {target}, [1 == 2] = {fake} }})[true] )",
            //53 => $"( ( #{{ [1] = {target}, [-1] = {fake}, [1.5] = {fake} }} == 1 and {target} or {fake} ) )",

            _ => target.ToString()
        };
    }
    
    public static string GenerateDirectPredicateWithFunctionUsage(double targetValue)
    {
        var r = Ib3Random.GetInt32(1, 200000);
        var strat = Ib3Random.GetInt32(0, 16);

        return strat switch
        {
            //0 => $"( {targetValue} + math_floor(math_fmod({r}, 1)) )",
            //1 => $"( {targetValue} + math_abs(math_max(0, {r})) - {r} )",
            //2 => $"( {targetValue} * math_ceil(math_exp(0)) )",
            //3 => $"( {targetValue} + math_deg(0) )",
            //4 => $"( {targetValue} - math_rad(math_deg(0)) )",
            //5 => $"( {targetValue} + math_atan2(0, {r}) )",
            //6 => $"( {targetValue} / math_pow({Ib3Random.GetInt32(2, 5)}, 0) )",

            //7 => $"( {targetValue} + #table_concat({{}}) )",
            // 8 => $"( {targetValue} + (select('#', ) ) )", // SYNTAX ERROR?
            //9 => $"( {targetValue} + #{{_G}} - 1 )",
            //10 => $"( ({targetValue} + {r}) - ({{ [1] = {r} }})[1] )",

            //11 => $"( {targetValue} + (typeof(nil) == 'table' and 1 or 0) )",
            //12 => $"( {targetValue} + (os.difftime({r}, {r})) )", // Not use OS cus of luau?
            //13 => $"( {targetValue} + #os.date('!%Y', 0) - 4 )",

            14 => $"( ({targetValue} * 2^0) )",

            _ => targetValue.ToString()
        };
    }

    private static string GenerateSquareRule(double t, double f) {
        var n = Ib3Random.GetInt32(2, 20);
        return $"( ((-{n})^2 == {n * n}) and {t} or {f} )";
    }
    private static string GenerateModuloRule(double t, double f) => $"( ( ({t} * 2) % 2 == 0) and {t} or {f} )";
    private static string GenerateAbsRule(double t, double f) => $"( (math_abs(-{t}) == {t}) and {t} or {f} )";
    private static string GeneratePlusZeroRule(double t, double f) => $"( (({t} + 0) == {t}) and {t} or {f} )";
    private static string GenerateDivSelfRule(double t, double f) => (t == 0) ? $"( (0 == 0) and {t} or {f} )" : $"( (({t} / {t}) == 1) and {t} or {f} )";
    
    private static string GenerateStringLenRule(double t, double f) {
        var r = Guid.NewGuid().ToString().Substring(0, Ib3Random.GetInt32(4, 10));
        return $"( (#{GetLuaString(r)} == {r.Length}) and {t} or {f} )";
    }
    private static string GenerateSubStrRule(double t, double f) {
        var c = "ABCDEFGHIJKLMNOPQRSTUVWXYZ"; char ch = c[Ib3Random.GetInt32(c.Length)];
        return $"( (string_sub('{ch}xyz', 1, 1) == '{ch}') and {t} or {f} )";
    }
    private static string GenerateByteRule(double t, double f) {
        var c = (char)Ib3Random.GetInt32(65, 90);
        return $"( (string_byte('{c}') == {(int)c}) and {t} or {f} )";
    }
    private static string GetLuaString(string s) => $"\"{s}\"";
}