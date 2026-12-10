using System;
using System.Threading.Tasks;
using Yafc.I18n;

namespace Yafc.Model;

public class ProjectPage : ModelObject<Project> {
    public FactorioObject? icon { get; set; }
    public string name { get; set; } = LSs.DefaultNewPageName;
    public Guid guid { get; private set; }
    public Type contentType { get; }
    public ProjectPageContents content { get; }
    public bool active { get; private set; }
    public bool visible { get; internal set; }
    public float? scroll { get; set; }
    [SkipSerialization] public string? modelError { get; set; }
    public bool deleted { get; private set; }
    [SkipSerialization]
    public bool canDelete => contentType != typeof(Summary);
    /// <summary>
    /// The <see cref="PageGroup.guid"/> of the group of this page, or <see langword="null"/>. Use <see cref="Project.SetPageGroup"/> to change it for
    /// a page of the project.
    /// </summary>
    public Guid? groupGuid { get; set; }
    /// <summary>
    /// Gets the group of this page, or <see langword="null"/> if it is not in a group.
    /// </summary>
    [SkipSerialization]
    public PageGroup? group => groupGuid is Guid guid ? owner.pageGroups.Find(g => g.guid == guid) : null;

    /// <summary>The solve state of this page, or of its group, which solves all its pages together.</summary>
    internal SolveState solveState => group?.solveState ?? field;
    public event Action<bool>? contentChanged;

    public ProjectPage(Project project, Type contentType, Guid guid = default) : base(project) {
        this.guid = guid == default ? Guid.NewGuid() : guid;
        // If the page joins a group during its own solve, the group solves it from then on.
        solveState = new SolveState(project, () => active && group == null, SolveContent, ReportSolved);
        this.contentType = contentType;
        content = Activator.CreateInstance(contentType, this) as ProjectPageContents
            ?? throw new ArgumentException($"{nameof(contentType)} must derive from {nameof(ProjectPageContents)}", nameof(contentType));
    }

    protected internal override void AfterDeserialize() {
        base.AfterDeserialize();
        deleted = false;
    }

    internal void MarkAsDeleted() => deleted = true;

    public void GenerateNewGuid() => guid = Guid.NewGuid();

    public void SetActive() {
        active = true;
        _ = solveState.CheckSolve();
    }

    public void SetInactive() => active = false;

    public void SetToRecalculate() => solveState.SetToRecalculate();

    public void ContentChanged(bool visualOnly) {
        if (!visualOnly) {
            solveState.ModelChanged(hierarchyVersion);
        }
        contentChanged?.Invoke(visualOnly);
    }

    public Task SolvePage() {
        if (IsSolutionStale()) {
            return RunSolveJob();
        }
        return Task.CompletedTask;
    }

    public bool IsSolutionStale() => solveState.IsStale();

    protected internal override void ThisChanged(bool visualOnly) {
        // Don't propagate page changes to project
    }

    public async Task<string?> ExternalSolve() {
        await solveState.ExternalSolve();

        return modelError;
    }

    public Task RunSolveJob() => solveState.RunSolveJob();

    private async Task SolveContent() {
        string? error = await content.Solve(this);
        await owner.modelThreadSwitcher.SwitchToForeground();
        modelError = error;
    }

    internal void ReportSolved() => contentChanged?.Invoke(false);
}

public abstract class ProjectPageContents(ModelObject page) : ModelObject<ModelObject>(page) {
    public virtual void InitNew() { }
    public abstract Task<string?> Solve(ProjectPage page);

    protected internal override void ThisChanged(bool visualOnly) {
        if (owner is ProjectPage page) {
            page.ContentChanged(visualOnly);
        }

        base.ThisChanged(visualOnly);
    }
}
