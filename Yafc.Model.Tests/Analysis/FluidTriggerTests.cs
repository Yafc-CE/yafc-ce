using System.Linq;
using Xunit;

namespace Yafc.Model.Tests;

[Collection("LuaDependentTests")]
public class FluidTriggerTests {
    private const string LuaFile = "Yafc.Model.Tests.Analysis.FluidTriggerTests.lua";

    private static Technology GetTechnology() => (Technology)Database.objectsByTypeName["Technology.steam-trigger"];

    [Fact]
    public void Setup_OnlyOneTemperatureIsAccessible() {
        _ = LuaDependentTestHelper.GetProjectForLua(LuaFile);

        Assert.True(Database.fluids.all.Single(f => f.name == "steam@165").IsAccessible());
        Assert.False(Database.fluids.all.Single(f => f.name == "steam@500").IsAccessible());
    }

    [Fact]
    public void CraftFluidTrigger_AcceptsEveryTemperature() {
        _ = LuaDependentTestHelper.GetProjectForLua(LuaFile);

        Assert.True(GetTechnology().IsAccessible());
        Assert.Equal(["steam@165", "steam@500"], GetTechnology().ingredients.Single().variants!.Select(v => v.name));
    }

    [Fact]
    public void CraftFluidTrigger_ReadsAmount() {
        _ = LuaDependentTestHelper.GetProjectForLua(LuaFile);

        Assert.Equal(500, GetTechnology().ingredients.Single().amount);
    }

    [Fact]
    public void ResearchTrigger_IsCompletedOnce() {
        _ = LuaDependentTestHelper.GetProjectForLua(LuaFile);

        Assert.Equal(1, GetTechnology().count);
    }
}
