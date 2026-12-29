using System.Globalization;
using static Yafc.Parser.MathExpression;

namespace Yafc.Parser.Tests;

public class MathExpressionTests {
    // Note that these tests are cumulative. If there are test failures, fix tokenization first, transpilation second, and evaluation last.
    [Theory]
    [MemberData(nameof(TokenizationData))]
    public void TestTokenization(string input, string?[] output)
        => Assert.Equivalent(output.Select<string?, object?>(x => x switch {
            ['s', ':', .. var s] => s,
            ['f', ':', .. var f] => float.Parse(f, CultureInfo.InvariantCulture),
            ['t', ':', .. var t] => (Token)char.Parse(t),
            _ => null
        }), Tokenize(input));

    [Theory]
    [MemberData(nameof(TranspilationData))]
    public void TestTranspilation(string input, string? output)
        => Assert.Equal(output, Transpile(Tokenize(input)));

    [Theory]
    [MemberData(nameof(EvaluationData))]
    public void TestEvaluation(string input, float output)
        => Assert.Equal(output, Evaluate(input, null));

    private static string T(Token t) => $"t:{(char)t}";
    private static string F(float f) => $"f:{f.ToString("R", CultureInfo.InvariantCulture)}";
    private static string S(string s) => $"s:{s}";

    public static TheoryData<string, string?[]> TokenizationData => new() {
        { "a * b", [S("a"), T(Token.Asterisk), S("b")] },
        { "call(x, y)", [S("call"), T(Token.OpenParen), S("x"), T(Token.Comma), S("y"), T(Token.CloseParen)] },
        { "x^y^z", [S("x"), T(Token.Caret), S("y"), T(Token.Caret), S("z")] },
        { "0x1234 + 123.456", [F(4660f), T(Token.Plus), F(123.456f)] },
        { "log2(5)", [S("log2"), T(Token.OpenParen), F(5f), T(Token.CloseParen)] },
        { "$", [null] },
    };

    public static TheoryData<string, string?> TranspilationData => new() {
        { "a * b", "@a*@b;" },
        { "call(x, y)", "@call(@x,@y);" },
        { "x^y^z", "@x..@y..@z;" },
        { "0x1234 + 123.456", "4660+123.456;" },
        { "log2(5)", "@log2(5);" },
        { "$", null },
    };

    public static TheoryData<string, float> EvaluationData => new() {
        { "1+2*3", 7 },
        { "2^3^2", 512 },
        { "2^(2^3)", 256 },
        { "(2^3)^2", 64 },
        { "0x1234 * 123.456", 0x1234 * 123.456f },
        { "log2(5)", MathF.Log2(5) },
    };
}
