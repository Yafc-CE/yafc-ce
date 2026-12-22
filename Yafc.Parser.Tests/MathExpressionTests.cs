using System.Globalization;
using Xunit.Abstractions;
using static Yafc.Parser.MathExpression;

namespace Yafc.Parser.Tests;

public struct TokenizationDataUnion(object? value) : IXunitSerializable {
    public object? Value { get; private set; } = value;

    public static implicit operator TokenizationDataUnion(string? s) => new(s);
    public static implicit operator TokenizationDataUnion(float f) => new(f);
    public static implicit operator TokenizationDataUnion(Token t) => new(t);

    public readonly void Serialize(IXunitSerializationInfo info)
        => info.AddValue("v", Value switch {
            string s => $"s:{s}",
            float f => $"f:{f.ToString("R", CultureInfo.InvariantCulture)}",
            Token t => $"t:{(char)t}",
            _ => ""
        });

    public void Deserialize(IXunitSerializationInfo info)
        => Value = info.GetValue<string>("v") switch {
            ['s', ':', .. var s] => s,
            ['f', ':', .. var f] => float.Parse(f, CultureInfo.InvariantCulture),
            ['t', ':', .. var t] => (Token)char.Parse(t),
            _ => null
        };
}


public class MathExpressionTests {
    // Note that these tests are cumulative. If there are test failures, fix tokenization first, transpilation second, and evaluation last.
    [Theory]
    [MemberData(nameof(TokenizationData))]
    public void TestTokenization(string input, TokenizationDataUnion[] output)
        => Assert.Equivalent(output.Select(t => t.Value), Tokenize(input));

    [Theory]
    [MemberData(nameof(TranspilationData))]
    public void TestTranspilation(string input, string? output)
        => Assert.Equal(output, Transpile(Tokenize(input)));

    [Theory]
    [MemberData(nameof(EvaluationData))]
    public void TestEvaluation(string input, float output)
        => Assert.Equal(output, Evaluate(input, null));

    public static TheoryData<string, TokenizationDataUnion[]> TokenizationData => new() {
        { "a * b", ["a", Token.Asterisk, "b"] },
        { "call(x, y)", ["call", Token.OpenParen, "x", Token.Comma, "y", Token.CloseParen] },
        { "x^y^z", ["x", Token.Caret, "y", Token.Caret, "z"] },
        { "0x1234 + 123.456", [4660f, Token.Plus, 123.456f] },
        { "log2(5)", ["log2", Token.OpenParen, 5f, Token.CloseParen] },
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
