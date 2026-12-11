using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Yafc.Model;

/// <summary>
/// The outcome of Stage A.
/// </summary>
internal enum StageAStatus {
    /// <summary>A goal stalls (it gets nothing) in a state; see <see cref="StageAResult.witness"/>.</summary>
    Stall,
    /// <summary>No goal stalls, but a state is unbalanced: its goals get less than their amounts; see <see cref="StageAResult.witness"/>.</summary>
    Slowdown,
    /// <summary>No state is unbalanced, and this is proven.</summary>
    Proven,
    /// <summary>No unbalanced state was found, but the single chests do not prove that there is none; <see cref="StageAResult.bound"/> limits the
    /// imbalance of every state.</summary>
    NotProven,
}

/// <summary>
/// The result of <see cref="BalanceProver.Run"/>.
/// </summary>
/// <param name="status">The outcome.</param>
/// <param name="witness">For an unbalanced state: for each chest, <see langword="true"/> if it requests (Max), <see langword="false"/> if it is full (Min).</param>
/// <param name="description">For an unbalanced state: the description of the witness.</param>
/// <param name="bound">A proven upper bound of the imbalance of every state, per second (infinite if unknown).</param>
/// <param name="stallingGoals">The goal rows that stall in some state; only they can stall in a state (<see cref="BalanceProver.Describe"/>).
/// <see langword="null"/> if they are not known (the solver failed for a goal), so any goal can stall.</param>
internal sealed record StageAResult(StageAStatus status, bool[]? witness, StateDescription? description, double bound, int[]? stallingGoals) {

    /// <summary>For an unbalanced state: the phase-1 solution of the witness state, which names the unbalanced links.</summary>
    public StateSolution? witnessSolution => description?.solution;

    /// <summary><see langword="true"/> if no goal stalls in any state, and this is proven.</summary>
    public bool noStallProven => stallingGoals is [];
}

/// <summary>
/// What a state means for the player (<see cref="BalanceProver.Describe"/>).
/// </summary>
/// <param name="solution">The phase-1 solution of the state, which decides whether it is unbalanced and names the unbalanced links.</param>
/// <param name="stall"><see langword="true"/> if a goal gets nothing in the state.</param>
/// <param name="share">For an unbalanced state: λ* (<see cref="ShareLp"/>), 0 for a stall, or NaN if the solver failed.</param>
/// <param name="slowestGoals">For an unbalanced state: the goal rows that stall, or for a slowdown the goals that limit λ*
/// (<see cref="ShareLp.SlowestGoals"/>).</param>
internal sealed record StateDescription(StateSolution solution, bool stall, double share, int[] slowestGoals);

/// <summary>
/// Stage A of the range analysis: finds a combination of full and requesting chests that the sheet cannot balance (an unbalanced state), or proves
/// that there is none.
/// See "Search for unbalanced scenarios (Stage A)" in https://github.com/Yafc-CE/yafc-ce/issues/792.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>Stalls first: a goal stalls in a state when it cannot get anything at all, which the tangent cone of the state decides
/// (<see cref="RangeCopy.Cone"/>). Closing a chest (full with the minimum 0) only narrows the cone, so a goal can stall in some state exactly
/// when it stalls in its narrowest state: a chest alone (all other chests full), or all chests full for a goal that is not a chest. One cone LP
/// per goal finds all goals that can stall. Each one is minimised (<see cref="MinimiseStall"/>), and the witness is the one with the fewest
/// full chests.</item>
/// <item>The single chests: the phase-1 LPs of the state "all chests full" (r₀, ρ₀) and of each chest alone in the homogeneous copy (rᵢ, ρᵢ).
/// For every state S, r₀ + Σ_{i∈S} rᵢ is an explicit solution, so ρ₀ + Σᵢ ρᵢ ≤ θ proves that no state is unbalanced. On a homogeneous sheet
/// the cone of a chest alone is its homogeneous copy, so the stall test already solved these LPs.</item>
/// <item>Without a stall and a proof, the worst slowdown is searched among a few candidates: the states that the player knows, the base
/// scenario, all chests full and, on a sheet that is not homogeneous, each chest alone. The worst one has the lowest share λ*
/// (<see cref="ShareLp"/>), and it is minimised (<see cref="MinimiseSlowdown"/>). If no candidate is unbalanced, the result is not
/// proven.</item>
/// </list>
/// </remarks>
internal static class BalanceProver {
    /// <param name="model">The model to analyse.</param>
    /// <param name="known">States that the player knows: the scenario that the sheet shows and the scenarios that the player viewed before.
    /// They are candidates for the worst slowdown, before the states that Stage A tries itself.</param>
    /// <param name="token">Cancels the analysis by throwing <see cref="OperationCanceledException"/>.</param>
    /// <param name="progress">Receives the best witness found so far, on the thread of the analysis: each simpler stall, and the worst slowdown
    /// before its minimisation. Their descriptions only name the goal of the minimisation and do not name the slowest goals.</param>
    public static StageAResult Run(RangeModel model, IReadOnlyList<bool[]>? known, CancellationToken token,
        Action<StageAResult>? progress = null) {

        int n = model.chests.Length;
        using Phase1Lp real = new(model, RangeCopy.Real);
        using Phase1Lp cone = CreateCone(model);
        using ShareLp shares = new(model);
        double[] singleResiduals = new double[n];

        if (FindStall(model, real, cone, shares, singleResiduals, progress, token, out int[]? stallingGoals) is StageAResult stall) {
            return stall;
        }

        token.ThrowIfCancellationRequested();
        bool[] allFull = new bool[n];
        StateSolution fullState = real.Evaluate(model.ChestAmounts(allFull));
        double bound = fullState.status == StateClass.Balanced ? fullState.residual : double.PositiveInfinity;

        if (model.isHomogeneous) {
            // The homogeneous copy is the model, and FindStall solved each chest alone.
            foreach (double residual in singleResiduals) {
                bound += residual;
            }
        }
        else {
            using Phase1Lp copy = new(model, RangeCopy.Homogeneous);

            for (int i = 0; i < n; i++) {
                token.ThrowIfCancellationRequested();
                double[] amounts = new double[n];
                amounts[i] = model.chests[i].delta;
                StateSolution single = copy.Evaluate(amounts);
                bound += single.status == StateClass.Unknown ? double.PositiveInfinity : single.residual;
            }
        }

        if (bound <= model.threshold) {
            return new StageAResult(StageAStatus.Proven, null, null, bound, []);
        }

        // The worst slowdown among the candidates: the known states, the base scenario, all chests full and, on a sheet that is not homogeneous,
        // each chest alone (on a homogeneous sheet FindStall found these balanced).
        List<bool[]> candidates = [.. (known ?? []).Where(state => state.Length == n), AllRequesting(n), allFull];

        if (!model.isHomogeneous) {
            for (int i = 0; i < n; i++) {
                bool[] onlyThis = new bool[n];
                onlyThis[i] = true;
                candidates.Add(onlyThis);
            }
        }

        (bool[] state, StateSolution solution, double share)? worst = null;

        foreach (bool[] state in candidates) {
            token.ThrowIfCancellationRequested();
            double[] amounts = model.ChestAmounts(state);
            StateSolution solution = real.Evaluate(amounts);

            if (solution.status == StateClass.Unbalanced) {
                double share = shares.Evaluate(amounts);

                // An earlier candidate wins a tie: the known states come first.
                if (worst == null || share < worst.Value.share - ShareLp.Noise) {
                    worst = (state, solution, share);
                }
            }
        }

        if (worst is not (bool[] witness, StateSolution witnessSolution, double witnessShare)) {
            return new StageAResult(StageAStatus.NotProven, null, null, bound, stallingGoals);
        }

        // Without a stall found, the goals that can stall are either none, or unknown because the solver failed for a goal. Only in the first case
        // is the witness known to be a slowdown before Describe checks it.
        if (stallingGoals is []) {
            progress?.Invoke(new StageAResult(StageAStatus.Slowdown, witness, new StateDescription(witnessSolution, false, witnessShare, []),
                double.PositiveInfinity, stallingGoals));
        }

        bool[] minimal = MinimiseSlowdown(model, real, shares, witness, witnessShare, token);
        // If the solver failed for a goal in FindStall, the goal may stall in the witness.
        StateDescription description = Describe(model, real, cone, shares, minimal, stallingGoals);

        return new StageAResult(description.stall ? StageAStatus.Stall : StageAStatus.Slowdown, minimal, description, double.PositiveInfinity,
            stallingGoals);
    }

    /// <summary>
    /// Finds the goals that can stall, and returns the stall with the fewest full chests after <see cref="MinimiseStall"/>, or
    /// <see langword="null"/> if no goal can stall.
    /// </summary>
    /// <param name="singleResiduals">Receives the residual of the cone of each chest alone (infinite if unknown); on a homogeneous sheet, the
    /// residual of the homogeneous copy. It stays 0 for a chest that is not a goal: the zero plan balances it.</param>
    /// <param name="stallingGoals">Receives the goals that can stall (<see cref="StageAResult.stallingGoals"/>), or <see langword="null"/> if
    /// the solver failed for a goal.</param>
    private static StageAResult? FindStall(RangeModel model, Phase1Lp real, Phase1Lp cone, ShareLp shares, double[] singleResiduals,
        Action<StageAResult>? progress, CancellationToken token, out int[]? stallingGoals) {

        int n = model.chests.Length;
        List<(int goal, bool[] state)> stalls = [];
        bool allKnown = true;

        foreach (int goal in model.goalRows) {
            token.ThrowIfCancellationRequested();
            int chest = model.chestOfRow[goal];
            bool[] state = new bool[n];

            if (chest >= 0) {
                state[chest] = true;
            }

            StateSolution solution = cone.Evaluate(model.ChestAmounts(state), goal);

            if (chest >= 0) {
                singleResiduals[chest] = solution.status == StateClass.Unknown ? double.PositiveInfinity : solution.residual;
            }

            if (solution.status == StateClass.Unbalanced) {
                stalls.Add((goal, state));
            }

            allKnown &= solution.status != StateClass.Unknown;
        }

        stallingGoals = allKnown ? [.. stalls.Select(s => s.goal)] : null;

        (int goal, bool[] state, int full)? best = null;

        foreach (var (goal, state) in stalls) {
            if (best?.full <= 1) {
                // Only a stall in the base scenario is simpler.
                bool[] allRequesting = AllRequesting(n);

                if (cone.Evaluate(model.ChestAmounts(allRequesting), goal).status == StateClass.Unbalanced) {
                    best = (goal, allRequesting, 0);
                    break;
                }

                continue;
            }

            // Stalls often have the same cause, so the chests that the best stall keeps full are tried first: if they must stay full here too,
            // the minimisation stops early.
            int[] order = [.. Enumerable.Range(0, n).OrderBy(i => best?.state[i] ?? true)];

            if (MinimiseStall(model, cone, goal, state, order, best?.full ?? int.MaxValue, token) is bool[] minimal) {
                best = (goal, minimal, Array.FindAll(minimal, requesting => !requesting).Length);
                progress?.Invoke(new StageAResult(StageAStatus.Stall, minimal,
                    new StateDescription(real.Evaluate(model.ChestAmounts(minimal)), true, 0, [goal]), double.PositiveInfinity, stallingGoals));
            }
        }

        if (best is not (_, bool[] witness, _)) {
            return null;
        }

        token.ThrowIfCancellationRequested();

        return new StageAResult(StageAStatus.Stall, witness, Describe(model, real, cone, shares, witness, stallingGoals), double.PositiveInfinity,
            stallingGoals);
    }

    /// <summary>
    /// Moves the full chests of a state in which <paramref name="goal"/> stalls back to requesting, one by one, keeping each change while the
    /// goal still stalls. Opening a chest only widens the cone, so one pass gives a state in which no single full chest can be moved back. A full
    /// chest with a minimum above 0 is open in the cone either way, so it is moved without an LP.
    /// </summary>
    /// <param name="order">The order in which the chests are tried.</param>
    /// <param name="limit">Stop and return <see langword="null"/> when this many chests must stay full: the result would not be simpler than a
    /// stall that is already known.</param>
    internal static bool[]? MinimiseStall(RangeModel model, Phase1Lp cone, int goal, bool[] stalled, int[] order, int limit,
        CancellationToken token) {

        bool[] state = (bool[])stalled.Clone();
        int kept = 0;

        foreach (int i in order) {
            if (state[i]) {
                continue;
            }

            state[i] = true;

            if (model.chests[i].min == 0) {
                token.ThrowIfCancellationRequested();
                state[i] = cone.Evaluate(model.ChestAmounts(state), goal).status == StateClass.Unbalanced;
            }

            if (!state[i] && ++kept >= limit) {
                return null;
            }
        }

        return state;
    }

    /// <summary>
    /// Moves the full chests of a slowdown back to requesting (Max, the nominal state) one by one, in the order of the chests, keeping each change
    /// that leaves the state unbalanced and its share at most the witness's share (up to <see cref="ShareLp.Noise"/>); a lower share becomes the
    /// witness's share. The passes repeat until nothing changes, because neither the imbalance nor the share is monotonic in the full chests: a
    /// chest that had to stay full can become movable after a later change. Then no single full chest of the result can be moved back without
    /// making the slowdown milder.
    /// </summary>
    internal static bool[] MinimiseSlowdown(RangeModel model, Phase1Lp real, ShareLp shares, bool[] witness, double share, CancellationToken token) {
        bool[] state = (bool[])witness.Clone();
        bool changed = true;

        while (changed) {
            changed = false;

            for (int i = 0; i < state.Length; i++) {
                if (state[i]) {
                    continue;
                }

                token.ThrowIfCancellationRequested();
                state[i] = true;
                double[] amounts = model.ChestAmounts(state);
                StateSolution candidate = real.Evaluate(amounts);
                double candidateShare = candidate.status == StateClass.Unbalanced ? shares.Evaluate(amounts) : double.NaN;

                if (candidateShare <= share + ShareLp.Noise) {
                    share = Math.Min(share, candidateShare);
                    changed = true;
                }
                else {
                    state[i] = false;
                }
            }
        }

        return state;
    }

    /// <summary>Returns the base scenario: each of <paramref name="count"/> chests requests.</summary>
    internal static bool[] AllRequesting(int count) => [.. Enumerable.Repeat(true, count)];

    /// <summary>
    /// Creates the LP of the cone. It uses the primal simplex: on a sample sheet the dual one ran into the iteration limit on two cone LPs (2 s
    /// each), the primal one never did.
    /// </summary>
    internal static Phase1Lp CreateCone(RangeModel model) => new(model, RangeCopy.Cone, dualSimplex: false);

    /// <summary>
    /// Describes a state for the player: whether it is unbalanced, and if so, whether a goal stalls in it (and which ones), or how much every goal
    /// gets at an equal split and which goals limit that.
    /// </summary>
    /// <param name="stallingGoals">The goals that can stall (<see cref="StageAResult.stallingGoals"/>), or <see langword="null"/> to check all
    /// goals.</param>
    internal static StateDescription Describe(RangeModel model, Phase1Lp real, Phase1Lp cone, ShareLp shares, bool[] state,
        IReadOnlyList<int>? stallingGoals) {

        double[] amounts = model.ChestAmounts(state);
        StateSolution solution = real.Evaluate(amounts);

        if (solution.status != StateClass.Unbalanced) {
            return new StateDescription(solution, false, double.NaN, []);
        }

        List<int> stalled = [];

        foreach (int goal in stallingGoals ?? model.goalRows) {
            int chest = model.chestOfRow[goal];

            // A full chest with the minimum 0 is not a goal in the state.
            if ((chest < 0 || amounts[chest] > 0) && cone.Evaluate(amounts, goal).status == StateClass.Unbalanced) {
                stalled.Add(goal);
            }
        }

        if (stalled.Count > 0) {
            return new StateDescription(solution, true, 0, [.. stalled]);
        }

        double share = shares.Evaluate(amounts);
        int[] slowest = double.IsNaN(share) ? [] : [.. shares.SlowestGoals(amounts, share) ?? []];

        return new StateDescription(solution, false, share, slowest);
    }
}
