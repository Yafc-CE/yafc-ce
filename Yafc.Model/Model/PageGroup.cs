using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;

namespace Yafc.Model;

/// <summary>
/// A group of production pages that are solved together, as one model. Every flow of linkable goods that a page does not link itself goes to a
/// <see cref="GroupLink"/> of the group. A page is in at most one group (<see cref="ProjectPage.groupGuid"/>), and a group without pages is
/// removed.
/// </summary>
/// <remarks>
/// The group keeps the solve state of its pages: an edit of any page makes the whole group stale, and one solve updates all its pages.
/// </remarks>
public class PageGroup : ModelObject<Project> {
    private readonly Dictionary<IObjectWithQuality<Goods>, GroupLink> linkMap = [];

    public PageGroup(Project project, Guid guid = default) : base(project) {
        this.guid = guid == default ? Guid.NewGuid() : guid;
        solveState = new SolveState(project, () => pages.Any(p => p.active), Solve, ReportSolved);
    }

    internal SolveState solveState { get; }

    public Guid guid { get; }
    public string name { get; set; } = "";

    /// <summary>
    /// Gets the links of the group, from its last solve.
    /// </summary>
    [SkipSerialization] public IReadOnlyCollection<GroupLink> links => linkMap.Values;

    [SkipSerialization] public IEnumerable<ProjectPage> pages => owner.pages.Where(p => p.groupGuid == guid);

    internal bool FindLink(IObjectWithQuality<Goods> goods, [MaybeNullWhen(false)] out IProductionLink link) {
        bool found = linkMap.TryGetValue(goods, out GroupLink? groupLink);
        link = groupLink;

        return found;
    }

    internal void ClearLinks() => linkMap.Clear();

    internal GroupLink AddLink(IObjectWithQuality<Goods> goods) {
        GroupLink link = new(goods);
        linkMap.Add(goods, link);

        return link;
    }

    protected internal override void ThisChanged(bool visualOnly) {
        if (!visualOnly) {
            solveState.ModelChanged(hierarchyVersion);
        }

        // Don't propagate group changes to the project, which would make all its pages stale.
    }

    /// <summary>Solves the group and stores the error of each page in its <see cref="ProjectPage.modelError"/>.</summary>
    private async Task Solve() {
        List<ProjectPage> solvedPages = [.. pages];
        List<ProductionTable> tables = [.. solvedPages.Select(p => (ProductionTable)p.content)];
        SolverModel model = ProductionTable.BuildGroupSolverModel(this, tables);

        await owner.modelThreadSwitcher.SwitchToBackground();

        SolverModel.Solution solution = model.Solve();

        await owner.modelThreadSwitcher.SwitchToForeground();

        // A page that left or joined the group during the solve made the group stale, so it is solved again.
        if (!solvedPages.SequenceEqual(pages)) {
            return;
        }

        bool solved = ProductionTable.ApplySolution(model, solution, builtScenario: null, out string? error);

        for (int i = 0; i < solvedPages.Count; i++) {
            solvedPages[i].modelError = solved ? tables[i].FinishSolve(error) : error;
        }
    }

    private void ReportSolved() {
        foreach (ProjectPage page in pages) {
            page.ReportSolved();
        }
    }
}
