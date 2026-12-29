using System.Collections.Generic;
using System.Text;
using Xunit;
using Yafc.Model.Tests;

namespace Yafc.Model.Serialization.Tests;

[Collection("LuaDependentTests")]
public class DictionarySerializerTests {
    [Theory]
    // Neither of these temperatures exists; both become water@50.
    [InlineData("Fluid.water@45", "Fluid.water@55", ProjectPerItemFlags.MarkedAccessible)]
    // The value of the existing temperature wins, wherever it is in the file.
    [InlineData("Fluid.water@45", "Fluid.water@50", ProjectPerItemFlags.MarkedInaccessible)]
    [InlineData("Fluid.water@50", "Fluid.water@55", ProjectPerItemFlags.MarkedAccessible)]
    public void KeysThatBecomeTheSameObject_KeepOneValue(string firstKey, string secondKey, ProjectPerItemFlags expected) {
        _ = LuaDependentTestHelper.GetProjectForLua("Yafc.Model.Tests.Model.RecipeParametersTests.FluidBoilingRecipes_HaveCorrectConsumption.lua");
        string json = $$"""
            {
              "settings": {
                "itemFlags": {
                  "{{firstKey}}": {{(int)ProjectPerItemFlags.MarkedAccessible}},
                  "{{secondKey}}": {{(int)ProjectPerItemFlags.MarkedInaccessible}}
                }
              }
            }
            """;

        Project project = Project.Read(Encoding.UTF8.GetBytes(json), new());

        KeyValuePair<FactorioObject, ProjectPerItemFlags> flags = Assert.Single(project.settings.itemFlags);
        Assert.Equal("Fluid.water@50", flags.Key.typeDotName);
        Assert.Equal(expected, flags.Value);
    }
}
