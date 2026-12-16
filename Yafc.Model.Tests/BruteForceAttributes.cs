using System;
using Xunit;

namespace Yafc.Model.Tests;

/// <summary>
/// The brute force tests compare an algorithm with an exhaustive search on many random models. They take seconds, so they run only when the
/// environment variable <see cref="Variable"/> is 1.
/// </summary>
internal static class BruteForce {
    public const string Variable = "YAFC_BRUTE_FORCE_TESTS";

    public static string SkipReason => Environment.GetEnvironmentVariable(Variable) == "1" ? null : $"A brute force test: set {Variable}=1 to run it.";
}

/// <summary>A <see cref="FactAttribute"/> for a brute force test (see <see cref="BruteForce"/>).</summary>
public sealed class BruteForceFactAttribute : FactAttribute {
    public BruteForceFactAttribute() => Skip = BruteForce.SkipReason;
}

/// <summary>A <see cref="TheoryAttribute"/> for a brute force test (see <see cref="BruteForce"/>).</summary>
public sealed class BruteForceTheoryAttribute : TheoryAttribute {
    public BruteForceTheoryAttribute() => Skip = BruteForce.SkipReason;
}
