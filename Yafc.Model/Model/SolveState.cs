using System;
using System.Threading.Tasks;

namespace Yafc.Model;

/// <summary>
/// Tracks whether a model is solved for its last change, and solves it again: after each change while it is active, or on request.
/// </summary>
/// <param name="isActive">Returns <see langword="true"/> if the model is solved after each change.</param>
/// <param name="solve">Solves the model and stores the result.</param>
/// <param name="reportSolved">Tells the views that a solve finished.</param>
internal sealed class SolveState(Project project, Func<bool> isActive, Func<Task> solve, Action reportSolved) {
    private uint lastSolvedVersion;
    /// <summary>The version that the running solve solves, or 0 if no solve runs.</summary>
    private uint currentSolvingVersion;
    private uint actualVersion = project.projectVersion;

    /// <summary>Returns <see langword="true"/> if the model has unsolved changes and no solve runs.</summary>
    public bool IsStale() => actualVersion > lastSolvedVersion && currentSolvingVersion == 0;

    /// <summary>Records a change of the model in <paramref name="version"/> of the project, and solves the model if it is active.</summary>
    public void ModelChanged(uint version) {
        actualVersion = version;
        _ = CheckSolve();
    }

    /// <summary>Makes the model stale, also without a change, and solves it if it is active.</summary>
    public void SetToRecalculate() {
        lastSolvedVersion = 0;

        if (currentSolvingVersion > 0) {
            currentSolvingVersion = 1; // Older than every version of a project, so the model is stale after this solve.
        }
        else {
            _ = CheckSolve();
        }
    }

    /// <summary>Solves the model if it is active and stale.</summary>
    public Task CheckSolve() => isActive() && IsStale() ? RunSolveJob() : Task.CompletedTask;

    /// <summary>
    /// Solves the model if it is stale, without telling the views. If it changes during the solve, it stays stale.
    /// </summary>
    public async Task ExternalSolve() {
        if (!IsStale()) {
            return;
        }

        currentSolvingVersion = actualVersion;

        try {
            await solve();
        }
        finally {
            await project.modelThreadSwitcher.SwitchToForeground();
            lastSolvedVersion = currentSolvingVersion;
            currentSolvingVersion = 0;
        }
    }

    /// <summary>
    /// Solves the model if it is stale, and tells the views. If it is active and changes during the solve, it is solved again.
    /// </summary>
    public async Task RunSolveJob() {
        await ExternalSolve();
        reportSolved();
        await CheckSolve();
    }
}
