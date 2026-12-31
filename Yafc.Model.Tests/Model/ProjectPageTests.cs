using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Yafc.Model.Tests;

public class ProjectPageTests {
    [Fact]
    public async Task ExternalSolve_DefaultThreadSwitcher_CompletesWithoutUiInitialization() {
        ProjectPage page = new(new Project(), typeof(Summary));

        string error = await page.ExternalSolve();

        Assert.Null(error);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public async Task ExternalSolve_UsesProjectThreadSwitcher() {
        Project project = new();
        CountingModelThreadSwitcher switcher = new();
        project.modelThreadSwitcher = switcher;
        ProjectPage page = new(project, typeof(Summary));

        _ = await page.ExternalSolve();

        Assert.Equal(0, switcher.backgroundSwitches);
        Assert.Equal(2, switcher.foregroundSwitches);
    }

    [Fact]
    public async Task ExternalSolve_ForegroundContinuationRunsInsideSwitcherDispatch() {
        Project project = new();
        GuardedModelThreadSwitcher switcher = new();
        project.modelThreadSwitcher = switcher;
        ProjectPage page = new(project, typeof(Summary));

        _ = await page.ExternalSolve();

        Assert.Equal(2, switcher.foregroundSwitches);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void SetActive_SolvesAStalePage() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        Assert.True(page.IsSolutionStale()); // A new page has not been solved yet.

        page.SetActive();

        Assert.Equal(1, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void Edit_OnTheActivePage_SolvesItAgain() {
        (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();

        Edit(project, table);

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void Edit_OnAnInactivePage_MarksItStaleUntilItIsActive() {
        (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();
        page.SetInactive();

        Edit(project, table);

        Assert.Equal(1, switcher.solves);
        Assert.True(page.IsSolutionStale());

        page.SetActive();

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void VisualEdit_ReportsTheChangeWithoutSolving() {
        (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();
        List<bool> changes = [];
        page.contentChanged += changes.Add;

        _ = table.RecordUndo(true);
        project.undo.FlushPendingChanges();

        Assert.Equal(1, switcher.solves);
        Assert.False(page.IsSolutionStale());
        Assert.Equal([true], changes);
    }

    [Fact]
    public void SetToRecalculate_SolvesTheActivePageAgain() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();

        page.SetToRecalculate();

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void SetToRecalculate_OnAnInactivePage_MarksItStale() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();
        page.SetInactive();

        page.SetToRecalculate();

        Assert.Equal(1, switcher.solves);
        Assert.True(page.IsSolutionStale());
    }

    [Fact]
    public async Task ProjectChange_SolvesTheActivePageAndMarksTheOthersStale() {
        (Project project, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        (_, ProjectPage other) = ProductionTableTestHelper.CreatePage(project);
        page.SetActive();
        await other.SolvePage();
        Assert.Equal(2, switcher.solves);

        _ = project.RecordUndo();
        project.undo.FlushPendingChanges();

        Assert.Equal(3, switcher.solves);
        Assert.False(page.IsSolutionStale());
        Assert.True(other.IsSolutionStale());
    }

    [Fact]
    public async Task RecalculateDisplayPages_SolvesTheActivePageAndMarksTheOtherDisplayedPagesStale() {
        (Project project, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        (_, ProjectPage displayed) = ProductionTableTestHelper.CreatePage(project);
        (_, ProjectPage hidden) = ProductionTableTestHelper.CreatePage(project);
        project.RecordUndo().displayPages.AddRange([page.guid, displayed.guid]);
        project.undo.FlushPendingChanges();
        page.SetActive();
        await displayed.SolvePage();
        await hidden.SolvePage();
        Assert.Equal(3, switcher.solves);

        project.RecalculateDisplayPages();

        Assert.Equal(4, switcher.solves);
        Assert.False(page.IsSolutionStale());
        Assert.True(displayed.IsSolutionStale());
        Assert.False(hidden.IsSolutionStale());
    }

    [Fact]
    public async Task SolvePage_SolvesAStaleInactivePageOnce() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();

        await page.SolvePage();
        await page.SolvePage();

        Assert.Equal(1, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void Edit_DuringASolve_SolvesAgainAfterIt() {
        (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) = CreatePage();
        switcher.hold = true;
        page.SetActive();

        Edit(project, table);

        Assert.Equal(1, switcher.solves); // A page does not start a second solve while it solves.
        Assert.False(page.IsSolutionStale());

        switcher.Release();

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void SetToRecalculate_DuringASolve_SolvesAgainAfterIt() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        switcher.hold = true;
        page.SetActive();

        page.SetToRecalculate();

        Assert.Equal(1, switcher.solves);

        switcher.Release();

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public async Task RunSolveJob_StoresTheResultAndReportsTheChange() {
        (_, ProjectPage page, _, _) = CreatePage();
        page.modelError = "old error";
        List<bool> changes = [];
        page.contentChanged += changes.Add;

        await page.RunSolveJob();

        Assert.Null(page.modelError);
        Assert.Equal([false], changes);
    }

    [Fact]
    public async Task ExternalSolve_OnASolvedPage_ReturnsTheErrorWithoutSolving() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        await page.RunSolveJob();
        page.modelError = "error";

        string error = await page.ExternalSolve();

        Assert.Equal("error", error);
        Assert.Equal(1, switcher.solves);
    }

    [Fact]
    public async Task ExternalSolve_ThatThrows_AllowsTheNextSolve() {
        SolveState state = new(new Project(), isActive: () => false, solve: () => throw new InvalidOperationException(), reportSolved: () => { });

        _ = await Assert.ThrowsAsync<InvalidOperationException>(state.ExternalSolve);
        state.SetToRecalculate();

        Assert.True(state.IsStale());
    }

    private static (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) CreatePage() {
        HoldingModelThreadSwitcher switcher = new();
        Project project = new() { modelThreadSwitcher = switcher };
        (ProductionTable table, ProjectPage page) = ProductionTableTestHelper.CreatePage(project);

        return (project, page, table, switcher);
    }

    private static void Edit(Project project, ProductionTable table) {
        _ = table.RecordUndo();
        project.undo.FlushPendingChanges();
    }

    private sealed class GuardedModelThreadSwitcher : IModelThreadSwitcher {
        private bool inForegroundDispatch;

        public int foregroundSwitches { get; private set; }

        public ModelThreadSwitch SwitchToBackground() => default;

        public ModelThreadSwitch SwitchToForeground() {
            foregroundSwitches++;
            return new ModelThreadSwitch(new GuardedAwaitable(this));
        }

        private sealed class GuardedAwaitable(GuardedModelThreadSwitcher owner) : IModelThreadSwitchAwaitable, IModelThreadSwitchAwaiter {
            public IModelThreadSwitchAwaiter GetAwaiter() => this;
            public bool IsCompleted => false;

            public void GetResult() {
                if (!owner.inForegroundDispatch) {
                    throw new InvalidOperationException("Continuation did not run inside the foreground dispatch.");
                }
            }

            public void OnCompleted(Action continuation) {
                owner.inForegroundDispatch = true;
                try {
                    continuation();
                }
                finally {
                    owner.inForegroundDispatch = false;
                }
            }
        }
    }
}
