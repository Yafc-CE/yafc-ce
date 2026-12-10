using System;
using System.Linq;
using Xunit;
using static Yafc.Model.Tests.ProductionTableTestHelper;

namespace Yafc.Model.Tests.Model;

[Collection("LuaDependentTests")]
public class PageGroupTests {
    [Fact]
    public void SetPageGroup_AddsANewGroupWithThePage() {
        (Project project, ProjectPage first, ProjectPage second) = CreateProject();
        PageGroup group = new(project);

        project.SetPageGroup(first, group);
        project.SetPageGroup(second, group);

        Assert.Same(group, Assert.Single(project.pageGroups));
        Assert.Same(group, first.group);
        Assert.Equal([first, second], group.pages);
    }

    [Fact]
    public void SetPageGroup_KeepsTheOldGroupWhilePagesAreLeft() {
        (Project project, ProjectPage first, ProjectPage second) = CreateProject();
        PageGroup group = CreatePageGroup(first, second);

        project.SetPageGroup(first, null);

        Assert.Null(first.group);
        Assert.Same(group, Assert.Single(project.pageGroups));
        Assert.Equal([second], group.pages);
    }

    [Fact]
    public void SetPageGroup_RemovesTheGroupWithoutPages_AndUndoRestoresIt() {
        (Project project, ProjectPage first, _) = CreateProject();
        PageGroup group = CreatePageGroup(first);
        PageGroup other = new(project);

        project.SetPageGroup(first, other);
        project.undo.FlushPendingChanges();

        Assert.Same(other, Assert.Single(project.pageGroups));
        Assert.Same(other, first.group);

        project.undo.PerformUndo();

        Assert.Same(group, Assert.Single(project.pageGroups));
        Assert.Same(group, first.group);
    }

    [Fact]
    public void RemovePage_OfTheLastPageOfAGroup_RemovesTheGroup_AndUndoRestoresIt() {
        (Project project, ProjectPage first, _) = CreateProject();
        PageGroup group = CreatePageGroup(first);

        project.RemovePage(first);
        project.undo.FlushPendingChanges();

        Assert.Empty(project.pageGroups);

        project.undo.PerformUndo();

        Assert.Same(group, Assert.Single(project.pageGroups));
        Assert.Same(group, first.group);
    }

    [Fact]
    public void SetSettings_WithTheDefaultSettings_RemovesTheSettings() {
        (Project project, _, _) = CreateProject();
        PageGroup group = new(project);
        IObjectWithQuality<Goods> goods = AnyGoods();
        group.SetSettings(goods, LinkAlgorithm.AllowOverProduction, 1f);

        group.SetSettings(goods, LinkAlgorithm.Match, 0f);

        Assert.Empty(group.goods);
    }

    // An infinite or NaN goal cannot be saved.
    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void SetSettings_WithAGoalThatIsNotFinite_Throws(float amount) {
        (Project project, _, _) = CreateProject();
        PageGroup group = new(project);
        IObjectWithQuality<Goods> goods = AnyGoods();

        _ = Assert.Throws<ArgumentOutOfRangeException>(() => group.SetSettings(goods, LinkAlgorithm.Match, amount));
        Assert.Empty(group.goods);
    }

    [Fact]
    public void SetSettings_UndoRestoresTheOldSettings() {
        (Project project, ProjectPage first, _) = CreateProject();
        PageGroup group = CreatePageGroup(first);
        IObjectWithQuality<Goods> goods = AnyGoods();
        group.SetSettings(goods, LinkAlgorithm.AllowOverProduction, 1f);
        project.undo.FlushPendingChanges();

        group.SetSettings(goods, LinkAlgorithm.Match, 0f);
        project.undo.FlushPendingChanges();
        project.undo.PerformUndo();

        GroupGoods settings = Assert.Single(group.goods);
        Assert.Equal(LinkAlgorithm.AllowOverProduction, settings.algorithm);
        Assert.Equal(1f, settings.amount);
    }

    [Fact]
    public void RangeAnalysisEnabled_IsOffWhileThePageIsInAGroup() {
        (Project project, ProjectPage first, _) = CreateProject();
        ProductionTable table = (ProductionTable)first.content;
        table.rangeAnalysisEnabled = true;

        project.SetPageGroup(first, new PageGroup(project));

        Assert.False(table.rangeAnalysisEnabled);

        project.SetPageGroup(first, null);

        Assert.True(table.rangeAnalysisEnabled);
    }

    [Fact]
    public void SetPageGroup_OfAPageThatIsNotAProductionPage_Throws() {
        (Project project, _, _) = CreateProject();
        ProjectPage summary = new(project, typeof(Summary));
        project.pages.Add(summary);

        _ = Assert.Throws<ArgumentException>(() => project.SetPageGroup(summary, new PageGroup(project)));
    }

    [Fact]
    public void SaveAndLoad_KeepsTheGroupsOfThePages() {
        (Project project, ProjectPage first, ProjectPage second) = CreateProject();
        PageGroup group = CreatePageGroup(first);
        group.name = "Nauvis";
        IObjectWithQuality<Goods> goods = AnyGoods();
        group.SetSettings(goods, LinkAlgorithm.AllowOverConsumption, -2f);

        (Project newProject, ErrorSeverity severity) = project.SaveAndLoad();

        Assert.Equal(ErrorSeverity.None, severity);
        PageGroup newGroup = Assert.Single(newProject.pageGroups);
        Assert.Equal(group.guid, newGroup.guid);
        Assert.Equal("Nauvis", newGroup.name);
        GroupGoods newGoods = Assert.Single(newGroup.goods);
        Assert.Equal(goods.QualityName(), newGoods.goods.QualityName());
        Assert.Equal(LinkAlgorithm.AllowOverConsumption, newGoods.algorithm);
        Assert.Equal(-2f, newGoods.amount);
        Assert.Same(newGroup, newProject.pages.Single(p => p.guid == first.guid).group);
        Assert.Null(newProject.pages.Single(p => p.guid == second.guid).group);
    }

    [Fact]
    public void Load_SettingsOfGoodsThatDoNotExist_AreDropped() {
        (Project project, ProjectPage first, _) = CreateProject();
        PageGroup group = CreatePageGroup(first);
        IObjectWithQuality<Goods> goods = AnyGoods();
        group.SetSettings(goods, LinkAlgorithm.Match, 1f);

        (Project newProject, ErrorSeverity severity) = project.SaveAndLoad(json => json.Replace(goods.target.typeDotName, "Item.does-not-exist"));

        Assert.Empty(Assert.Single(newProject.pageGroups).goods);
        Assert.Equal(ErrorSeverity.MajorDataLoss, severity);
    }

    private static IObjectWithQuality<Goods> AnyGoods() => Database.items.all.First().With(Quality.Normal);

    private static (Project project, ProjectPage first, ProjectPage second) CreateProject() {
        Project project = LuaDependentTestHelper.GetProjectForLua("Yafc.Model.Tests.Model.ProductionTableContentTests.lua");
        (_, ProjectPage first) = CreatePage(project);
        (_, ProjectPage second) = CreatePage(project);

        return (project, first, second);
    }
}
