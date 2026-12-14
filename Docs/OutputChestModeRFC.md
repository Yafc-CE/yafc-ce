# [Feature Design] Output chest mode: find unbalanced scenarios and size the factory for the peaks when output chests fill up

**Status:** a working implementation exists in a fork, as stacked pull requests: PR 1 (a refactor of the solve, no behaviour change; merged as #796), PR 2 (the mode and the search for unbalanced scenarios), PR 3 (the peaks) and PR 3b (the narrowing of the worst slowdown). The design, the scope and the split into PRs are open to discussion, and parts can be left out (§8). A follow-up proposal, *Full-load speed* (not yet published), builds on this one.

**Target:** YAFC-CE, projects `Yafc.Model` and `Yafc`. No new dependency: the analysis uses the LP solver GLOP of the Google OR-Tools package that YAFC already uses.

**Mathematics:** explained step by step, for readers without a background in optimisation, in the companion document [*Output chest mode: the mathematics explained*](OutputChestModeMathExplained.md).

## 1. Summary

YAFC plans a factory for one situation: every desired product is made at exactly its requested rate, all the time. Real factories, and malls in particular, do not run like that. Each product goes into an output chest, and when a chest is full, its production line stops while the rest of the factory keeps running. With many by-products, as in overhaul mods like Pyanodons, this matters: a stopped line no longer consumes the by-products of shared processes (tar, slag, ash, ...), or no longer supplies an intermediate product that another line needs. The factory then jams or starves, although its YAFC sheet is perfectly balanced.

This proposal adds an optional, per-sheet **Output chest mode**. When the player switches it on:

* each desired product is an *output chest*, which is either **requesting** (it gets its amount, as today) or **full** (it gets its *minimum*, 0 by default);
* in the background, YAFC checks **every combination of full and requesting chests** (a *scenario*) for an **unbalanced scenario**: a scenario that the sheet cannot balance, because a by-product has nowhere to go or an ingredient has no source, so part of the factory stops or slows down. Such a scenario is reported with a short example that the sheet shows on request; otherwise YAFC usually *proves* that there is none, typically within a second. YAFC tells a **stall**, in which a desired product gets nothing at all, from a **slowdown**, in which every product gets something but not all get their amounts; for a slowdown the sheet gives the share that every product gets at an equal split.

With the mode off, nothing changes. The analysis uses YAFC's own linear program of the sheet (recipes, modules, beacons, links, costs), so it agrees with the sheet, and it never blocks the UI.

Terms used below:

| Term | Meaning |
|---|---|
| chest | a desired product of the sheet's main table, in output chest mode (desired products of nested tables keep their fixed amounts) |
| full / requesting | the chest gets its minimum (Min) / its amount (Max) |
| scenario | a choice of full and requesting chests; in the **base scenario** all chests request |
| nominal value | a number of the base scenario: the number that YAFC shows today |
| imbalance | the amount per second that the factory cannot balance in a scenario: a surplus that nothing consumes or a shortage that nothing supplies |
| unbalanced scenario | a scenario whose imbalance is above the rounding errors of the solvers (§4.5): part of the factory stops or slows down in it |
| stall | an unbalanced scenario in which a desired product (or another fixed target) gets nothing at all: its line stops |
| slowdown | an unbalanced scenario without a stall: every product gets something, but not all get their amounts |
| share at an equal split | for a slowdown: the largest share of its amount that every desired product can get at the same time |
| witness | the unbalanced scenario that the sheet reports as the example |

## 2. The problem

A small example. Recipe A makes product A and the by-product tar; recipe B consumes the tar and makes product B. The sheet is balanced. Now the chest of B fills up: B stops, the tar has nowhere to go, and A stops too, although its own chest is not full. The other way round, if B needs the tar and the chest of A is full, B starves.

In a real sheet such chains are hidden among hundreds of rows. The numbers in this document come from a Pyanodons mall sheet with 322 recipe rows, 325 links and 49 desired products, called *the sample sheet* below. With YAFC today the player cannot answer: **can the factory jam or starve?** On the sample sheet it can: some scenarios leave up to about 31 items per hour that nothing can consume. Trying scenarios by hand is hopeless. 49 chests give 2⁴⁹ ≈ 5.6 × 10¹⁴ scenarios, and the dangerous ones are rarely "all on" or "all off".

## 3. Goals and non-goals

Goals:
* Opt-in, per sheet. Nothing changes when the mode is off, and switching it off and on again loses nothing.
* Honest answers: a reported unbalanced scenario is real; "proven" appears only with a proof.
* Works on large sheets (hundreds of rows, dozens of chests), in the background, without blocking the UI.
* Interactive: after a change of the sheet, the player gets information useful enough to keep working on it as soon as possible, without waiting for the end of the analysis. Meanwhile the analysis keeps updating what the sheet shows.

Non-goals:
* Time and logistics: buffer sizes, start-up, belt and inserter throughput, circuit logic, how the game shares resources between lines. The analysis is steady-state, like the rest of YAFC.
* A minimum for links with a negative amount (desired ingredients): the sheet consumes exactly their amounts in every scenario.
* A proof that every scenario balances, for every sheet within a fixed time: the problem is intractable in general (§6). The common case is proven at once.

## 4. What the player sees

### 4.1 Switching the mode on
The player switches the mode per sheet. It is off whenever a project is loaded: the mode is switched on demand, so it is not saved and not in the undo history.

Switching on keeps all amounts: each desired product becomes a chest with Min 0 and Max = its amount. The player can set the **minimum** of a chest, the amount when the chest is full (Min = Max is a fixed target that never stops; 0 ≤ Min ≤ Max is enforced). Switching off restores today's view exactly; the minimums stay in the file for the next time.

### 4.2 The result
In this mode the sheet shows the result of the analysis for the scenario that it shows (normally the base scenario): whether that scenario stalls, slows down or is balanced, whether another scenario is unbalanced, and whether "all scenarios balance" is proven, not proven or still being analysed. The result describes the shown scenario, so a slowdown found elsewhere does not make a balanced scenario look slowed down. While the analysis runs, the sheet shows its progress.

For an unbalanced scenario, the sheet reports the full chests of the witness, the products that are not produced (or, for a slowdown, its share at an equal split and the slowest products) and the links that it cannot balance, with their amounts, such as "tar: a surplus of 0.014/s that nothing can consume". The witness is simplified before it is shown, so that it has few full chests and looks like the sheet that the player knows.

**Which witness.** Stalls come first: if any scenario stalls, the witness is the stall with the fewest full chests, never a slowdown. Otherwise it is the worst slowdown found, the one with the lowest share. A quick analysis shows only its final witness; one that takes longer than 2 s shows the best witness so far and replaces it as better ones come. Once the player has opened a witness, the sheet keeps offering it; if a worse slowdown turns up later, the sheet offers that one too. An edit starts a new analysis and forgets the opened witness.

### 4.3 Looking at a scenario
On request, the sheet shows the witness: the full chests get their minimum, and the unbalanced links stay unbalanced, marked like the existing infeasibility diagnostics. If the base scenario itself is unbalanced, the sheet marks its unbalanced links the same way. The scenario exists in memory only: it is not saved and not in the undo history.

The player can also pick a scenario: switch a chest between full and requesting, or show a chest alone (only this chest requests). Such a scenario is checked at once with one LP, without restarting the analysis. The last 10 viewed scenarios are also candidates for the worst slowdown.

The sheet never switches the scenario by itself, also not after an edit: a view that changes on its own is confusing, and after a fix the player wants to see its result. After an edit of a chest, the same chests stay full, with their new amounts. Until the new analysis ends, the previous result stays shown, marked as outdated.

### 4.4 Peaks
*Planned for a later PR (PR 3).*

### 4.5 Rounding errors
Any imbalance makes a scenario unbalanced, however small; only the rounding errors of the solvers are ignored. A scenario is unbalanced when its imbalance is above a billionth ($10^{-9}$) of the sum of the sheet's amounts (the chests at their maximum and the other fixed amounts). The imbalance of a design flaw grows with the amounts, and so do the rounding errors, so the answer is the same at any scale. A player who accepts a small surplus says so in the sheet, as today: with a link that allows over-production, or a void recipe.

## 5. What is computed

The mathematics behind this section and the next one is explained in the companion document.

**The model.** YAFC already turns a sheet into a linear program (LP): one variable per recipe row (its recipes per second), one constraint per link (production minus consumption equals the amount, or is at least / at most the amount for links that allow over-production / over-consumption), and the cheapest plan by YAFC's costs. The analysis uses exactly this LP (after PR 1 a `SolverModel`, from which the analysis takes its own copy, `RangeModel`), with one change: **fixed building counts are ignored in this mode**, so such a row runs at the rate that the scenario needs, like any other row.

**Scenarios.** In a scenario each chest is full (its amount is Min) or requesting (exactly Max). An unbalanced scenario therefore means "the requesting chests cannot be served at their full rates while the other chests are full". The model does not describe what the factory physically does then (a line halts, or lines slow down); it tells the player that the design has such a scenario.

**Imbalance.** The imbalance Φ of a scenario is the smallest total amount that the factory cannot balance. The *phase-1 LP* computes it: it may leave links unbalanced and minimises the total. The simplex method solves the same LP in its first phase, to find out whether an LP has a solution at all. Each link counts in its own units:

$$\Phi(z)=\min\ \sum_\ell (s^+_\ell+s^-_\ell)\quad\text{such that}\quad A r - s^+ + s^- = b(z),\ r\ge 0,\ s^\pm\ge 0 ,$$

where $r$ are the recipe rates, $A$ the link coefficients of the recipes, $b(z)$ the link amounts in scenario $z$, and $s^\pm$ the surplus and shortage of each link (with the senses of one-sided links). A scenario is **unbalanced** when $\Phi > \theta$, with the threshold $\theta = 10^{-9}$ times the sum of the amounts (§4.5).

**Stall or slowdown.** A *goal* is a row that the zero plan does not satisfy, so the factory must deliver to it: a chest, a fixed target, a desired ingredient that it must consume. In an unbalanced scenario a goal gets between 0 and its amount (a full chest at most its minimum). A goal **stalls** if it cannot get anything at all. That is decided near the zero plan: the *tangent cone* of the LP at "nothing runs" keeps only the constraints that the zero plan meets exactly (the rows with room to spare drop out, the other goals are open in their direction), and the goal stalls exactly when its amount is unbalanced in the cone, $\Phi > \theta$ as above. The cone is a relaxation of the LP, so a stall is always unbalanced. Closing a chest (full with Min 0) only narrows the cone, so a goal stalls in some scenario exactly when it stalls with all other chests full: one LP per goal finds every possible stall, and "no stall" is always proven. An unbalanced scenario without a stall is a **slowdown**. Its severity is the *share at an equal split* $\lambda^*$: the largest $\lambda$ such that every goal gets at least $\lambda$ times its amount, with the total imbalance within $\theta$. The game will not share like that, but $\lambda^*$ is what the factory can deliver to all goals at once, and it ranks the slowdowns.

**Why full and requesting are enough.** Φ is a convex function of the chest amounts (the optimal value of an LP is convex in its right-hand side). Its largest value over all amounts in between (half-full chests, machines at 37%, time-sharing between scenarios) is therefore at a corner, where each chest is full or requesting. For a system without tolerance this is Rohn's theorem on strong solvability: a linear system with interval right-hand sides is solvable for every right-hand side if it is solvable at the corners (Rohn 1981).

**What is reported.**
* Search for unbalanced scenarios: a stall or a slowdown found, with a witness; all scenarios balance, proven; or no stall and no slowdown found, not proven.
* Nominal values: the base scenario, solved exactly like the normal solve.

## 6. How it works

Stage A (the search for unbalanced scenarios, §6.1) runs in the background, on its own copy of the LP (`RangeModel`).

### 6.1 Search for unbalanced scenarios (Stage A)
Whether a scenario can be balanced does not depend on costs, so this part ignores them.

**Stalls first.** One cone LP per goal (§5) finds every goal that can stall. Each such stall is simplified: a full chest is switched back to requesting if the goal still stalls; one pass suffices, because opening a chest only widens the cone. The stall with the fewest full chests is the witness.

**The key idea: single chests bound all combinations.** Call a sheet *homogeneous* when its only targets are the chests (every Min is 0, no other constant amounts). Then plans can be scaled and added: a plan that serves chest A alone plus a plan that serves chest B alone serves both chests, with at most the sum of their imbalances. With $\Phi_i$ the imbalance of the scenario "only chest $i$ requests":

$$\max_i \Phi_i\ \le\ \max_{\text{scenarios}} \Phi\ \le\ \sum_i \Phi_i .$$

So N + 1 ordinary LPs of the sheet (each chest alone, and all chests full, which is trivially balanced on a homogeneous sheet but needed on the others) usually decide:
* if a single chest alone is unbalanced ($\Phi_i > \theta$), that chest stalls (on a homogeneous sheet the cone of a chest alone is this LP);
* if the sum is within the threshold ($\sum_i \Phi_i \le \theta$), no scenario is unbalanced: **proven**. This proof does not depend on solver tolerances, because the summed plans are explicit and their imbalance is computed directly.

So on a homogeneous sheet an unbalanced scenario exists exactly when a chest can stall, and slowdowns occur there only together with a stall in another scenario; combinations could only matter if imbalances below the threshold added up above it. In practice this test usually decides (§10.8). Sheets that are not homogeneous use a variant of the same argument (§10.2), which also checks each real scenario "only chest $i$ requests".

**Otherwise: the worst slowdown found.** In general, deciding whether any scenario is unbalanced is NP-hard: it asks for the worst optimal value of an LP whose right-hand sides lie in intervals (Gabrel, Murat & Remli 2010; Hladík 2018). When the single chests do not decide, Stage A looks for the worst slowdown among a few candidates: the viewed scenarios, the base scenario, all chests full and each chest alone. This happens on sheets that are not homogeneous: the homogeneous copy has no minimums and no other constant amounts, so the single chests do not prove a sheet in which, for example, the minimum of a full chest consumes the by-product of another chest.

**A slowdown is simplified** before it is shown: each full chest in turn is switched back to requesting if the scenario stays unbalanced and its share does not rise (beyond the noise of the solver; a lower share is kept), until no full chest can be switched back. The simpler example is as bad as the one found.

### 6.2 Narrowing the worst slowdown (Stage A, second part)
*Planned for a later PR (PR 3b).*

### 6.3 Peak search (Stage B)
*Planned for a later PR (PR 3).*

### 6.4 In the background
* The analysis of a sheet starts when the player switches the mode on, and again after each edit of the sheet. Each analysis keeps one CPU core busy, usually for one to a few seconds. It goes on when the player switches to another page, and its results stay with the sheet.
* An edit that changes the problem cancels the running analysis, and a new one starts after the next solve. Other changes, such as showing a scenario, leave it running.
* Numerical safety: the status of YAFC's normal LP is never used to classify a scenario (its relaxed tolerance accepts some unbalanced scenarios). A failed LP is retried and otherwise "unknown", never "balanced". Every LP has an iteration limit as a guard against a stalled solver (GLOP once stalled for minutes on one LP).

## 7. Design decisions and alternatives

Decisions:
* **Fixed building counts are ignored** in this mode (§5). As an equality, a fixed row that feeds a chest would make every scenario with that chest full unbalanced; as an upper limit, it would report too few buildings as a slowdown, while the built building count already warns about them. Ignored, they cause neither stalls nor slowdowns, so the player can keep them for the normal mode and switch between the modes freely. On the other hand, a fixed count no longer creates a demand: labs with a fixed count, for example, stand still in this mode unless a chest needs their output.
* **No tolerance, a threshold relative to the amounts** (§4.5). An earlier version had tolerances per type in Preferences (1 item, 100 fluid units, 100 MJ per hour), summed with weights. They were removed: the imbalances below them were not rounding errors but the same flaws, scaled with the requested amounts; the weight of fluids made a surplus look smaller when the sheet could turn it into a fluid; and a fixed threshold fails at large scales (at 1000 times the amounts of a sample sheet, a threshold of $10^{-6}$ items per hour reported rounding errors as imbalances, and the search took 320 s instead of 22 s).
* **Scaled LPs.** The LPs of the analysis solve for rates scaled so that the amounts add up to 100 per second. GLOP's tolerances are absolute: with tiny amounts it reported a real imbalance as 0.
* **Classification by the phase-1 LP**, not by the normal LP's status (relaxed tolerance) and not by a single penalty LP (min cost + large penalty × imbalance). The penalty LP was faster but reported 1–2 false imbalances near the tolerance.
* **The scenario view only on request**, never automatic (§4.3).

Alternatives considered and rejected:
* **Enumerating scenarios**, or grouping heuristics: 2^N scenarios; heuristics miss rare unbalanced scenarios of several chests.
* **Splitting the chests into independent groups:** correct, but by-products such as ash (burnt fuel), coke and hydrogen couple almost everything; the sample sheet is one group. The single-chest bound of §6.1 is the extreme, always valid form of such a split.
* **A mixed-integer program for unbalanced scenarios**: by LP duality, the imbalance of a scenario equals the value of the best *certificate*, a price for each link such that no recipe gains value, valued at the link amounts. Only the chest terms depend on the scenario, so a MILP with one yes/no variable per chest searches all scenarios at once: the flexibility test of chemical process design (Halemane & Grossmann 1983; Swaney & Grossmann 1985) in its duality-based form (Zhang, Grossmann & Lima 2016), with the products of prices and chest variables linearised exactly (McCormick 1976). It was implemented with SCIP. Plain, it did not finish in 60 s on the sample sheet; with tight bounds of the chests' prices (Gleixner et al. 2017) it proved the 49-chest variant in 0.003 s. Rejected: SCIP is native code, so a crash would take YAFC down; its tolerances limit the smallest imbalance that it can prove absent; it gives no bound before it ends, so it needs a time budget, after which nothing is known; and it does not rank slowdowns.
* **Letting the player tag sinks and recyclers:** unnecessary, because the question is whether *any* balance exists.

## 8. Implementation and complexity

The mode is off by default and isolated: the analysis lives in a new folder, `Yafc.Model/Model/RangeAnalysis/`, and its UI mostly in `ProductionTableView`. No new dependency.

The PRs can stop at any point: PR 2 alone is useful (search for unbalanced scenarios, stalls and slowdowns, without peaks), PR 3 adds the peaks, PR 3b the narrowing of the worst slowdown, and the follow-up is optional.

| PR | Content |
|---|---|
| 1 | `ProductionTable.Solve` split into building a `SolverModel`, solving it and applying the solution; no behaviour change |
| 2 | the mode, minimums, Stage A with stalls and slowdowns (the stall search, the worst slowdown and its share) and its result, the scenario view |
| 3 | Stage B, peaks in the sheet, the cheapest description of an imbalance |
| 3b | the narrowing of the worst slowdown: the policy LP with its direct check, the branch and bound, the proven bound in the result |

Changes outside the new folder: `ProductionTable` (the mode, the shown scenario, the chest rows of the LP), `ProductionTableContent` (`amountMin`; the amounts of a row at any rate), `SolverModel` (PR 1), `ProductionTableView` (the display of the mode), `ProductionLinkSummaryScreen`, `DropDownPanel` (a fix: a text edit is kept when its menu closes) and the English locale. PR 1 is useful on its own: the LP of a sheet becomes plain data that other analyses can reuse, and the solve gets its first unit tests.

## 9. Question for maintainers
*Planned for a later PR (PR 3b).*

## 10. Details

### 10.1 Reporting and the scenario view
* **Reported imbalances.** The description lists the links whose imbalance is above the threshold (the others carry rounding errors), or the largest one if the imbalance is spread over links that are each below it.
* **Solve of an unbalanced scenario.** The normal solve allows the reported imbalances, each larger by a margin: the threshold or 1e-5 of the link's production plus consumption, whichever is larger. With exactly the smallest imbalance, the solve has only solutions on the edge of its bounds, and its rounding errors can leave it without any; then YAFC's infeasibility diagnostics ignore the recipe costs.
* **Picking a scenario.** Switching a chest starts from the shown scenario, or from the base scenario; without full chests the sheet returns to the base scenario. Chests with Min = Max cannot be switched (they do not change between scenarios).
* **History:** the viewed scenarios (at most 10, the latest first) are kept in memory; after an edit of a chest, the shown and the viewed scenarios keep their full chests with the new amounts; a chest that was removed or became a fixed target (Min = Max) is no longer full, and a scenario without full chests is the base scenario.
* **Electricity and fuel** are ordinary goods in YAFC, made by ordinary generator rows; a linked electricity is an ordinary intermediate good. Generators follow the demand like any other recipe, so electricity takes part in an imbalance only through other goods: a fuel that is a by-product and must be burnt, or a fuel that comes only from a line whose chest is full.

### 10.2 Formulation
* Rows: `Match` (=), `AllowOverProduction` (≥), `AllowOverConsumption` (≤); links without both a producer and a consumer are free and dropped. Chest rows are always present, also with the amount 0: the normal solve drops a link without consumers when its amount is 0, which would let a stopped line keep producing into nowhere and hide exactly these imbalances. The scenario view keeps them too. A scenario $z \in \{0,1\}^N$ gives the chest amounts $y_i = \text{Min}_i + z_i\Delta_i$, $\Delta_i = \text{Max}_i - \text{Min}_i$.
* **Sheets that are not homogeneous** (Min > 0, constant links in nested tables, desired ingredients) use a *homogeneous copy* of the LP: chest rows get the amount $\Delta_i e_i$, every other row 0 (same senses). With $r_0$ a phase-1 solution of the real model with all chests full and $r_i$ of the copy for chest $i$ alone, $r_0 + \sum_{i\in S} r_i$ is a plan for every scenario $S$, so $\max_z \Phi \le \rho_0 + \sum_i \rho_i$, with $\rho$ the imbalance of each explicit solution, computed directly after negative rates of the solution are clipped to 0.

### 10.3 Stage A, step by step
1. Stalls: one cone LP per goal, a chest alone (all other chests full) or, for another goal, all chests full. Every goal that stalls there is simplified in one pass (a full chest with Min > 0 is open in the cone either way, so it is switched without an LP; the chests that the best stall so far keeps full are tried first, and the pass stops when it keeps as many full). The stall with the fewest full chests is the witness, described with every goal that stalls in it. The cone LPs use the primal simplex: on a sample sheet the dual one ran into the iteration limit on two of them.
2. Proof: "all chests full" ($r_0$, $\rho_0$) and each chest alone in the homogeneous copy ($r_i$, $\rho_i$; on a homogeneous sheet these are the cone LPs of step 1): $\rho_0 + \sum_i \rho_i \le \theta$ proves that every scenario balances.
3. Slowdowns: the viewed scenarios, the base scenario, all chests full and, on a sheet that is not homogeneous, each chest alone are evaluated by the phase-1 LP; for each unbalanced one, the share LP gives $\lambda^*$. The lowest share (an earlier candidate wins a tie) is the witness, otherwise the result is not proven.
4. Slowdown simplification: in a fixed order, each full chest is switched to requesting if the scenario stays unbalanced and its share is at most the witness's share plus $10^{-6}$; a lower share becomes the witness's share. Neither Φ nor the share is monotonic in the set of full chests, so the passes repeat until nothing changes. Then no single full chest can be switched back without making the slowdown milder, although a smaller witness may exist.
5. The slowest goals: one more LP fixes the share at $\lambda^*$ and lets every goal gain up to 1 percentage point; the goals that gain less than half of it limit $\lambda^*$.
6. Progress: each simpler stall, and the worst slowdown before its simplification, is published after 2 s (§4.2).

### 10.4 Stage B, step by step
*Planned for a later PR (PR 3).*

### 10.5 Robustness and scheduling
* A failed LP is retried once in a fresh GLOP instance with the other simplex. A result that is still not optimal is "unknown", never "balanced" and never "unbalanced": in Stage A the single-chest bound is then unknown, so the result is not proven.
* Every GLOP solve has an iteration limit that grows with the size of the sheet and lies about ten times above what any LP needed on the sample sheets; a stopped solve is a failed one.
* The analysis does not read the live model while it runs in the background, only its own copy of the LP (`RangeModel`); results are applied on the model thread, like the solve result, and the UI reads immutable result objects.
* "Proven" comes only from explicit solutions whose imbalance is computed directly (§6.1, exact up to rounding).

### 10.6 Data
* The code calls the feature by the name of its method, *range analysis* (`rangeAnalysisEnabled`, `RangeAnalysis`, locale keys `range-analysis-*`); only the UI says "Output chest mode".
* Saved: `ProductionLink.amountMin` (`float?`, null = 0; ignored with the mode off, kept in the file). Files without it load as before; older versions of YAFC skip it when they load a file (with a log entry) and drop it when they save it.
* Not saved and not in the undo history: the mode (`ProductionTable.rangeAnalysisEnabled`, off after loading), the shown scenario, the history of viewed scenarios.

### 10.7 Tests
Unit tests with synthetic Lua data and hand-built models compare Stage A with brute force over all scenarios on random sheets, homogeneous and general (Min > 0, constant links). Hand-built sheets cover typical imbalances, the threshold at scales from $10^{-12}$ to $10^{9}$, the witness, the scenario view, cancellation and saving. The descriptions of the PRs list the tests.

### 10.8 Measurements
The numbers in this document were measured during the work on the implementation; they are indicative. The sample sheet: Pyanodons, 322 recipe rows, 325 links, 49 chests (Max 0.001–2/s), coefficients 0.003–4000; a balanced variant allows a surplus of construction robots. Linux, one core.

What they show:
* Stage A decides the sample sheets within seconds: it finds the stalls of the original and proves the balanced variant in under half a second.
* The relative threshold separates rounding errors from the smallest real imbalance by a factor of about 50, at every scale.
* The status of YAFC's normal LP cannot classify scenarios: it accepted unbalanced ones.
* By-products couple the whole sheet: its chests form a single group.

### 10.9 Future work: a faster narrowing for large sheets
*Planned for a later PR (PR 3b).*

### 10.10 Future work: alternative inputs ("Stage C")
Not implemented and not part of this proposal; it would be a separate Feature Design. Raw inputs are goods without a producer in the sheet. A later version could give each input a lock (locked = always available, the default); unlocking an input adds the scenarios in which it is missing. Stages A and B would run once per such input scenario, on a copy of the model without that input, and show the peak load on the fallback lines. A shortage caused only by the missing input would be reported as a dependency, not as an unbalanced scenario.

### 10.11 References
* J. Rohn, *Strong solvability of interval linear programming problems*, Computing 26 (1981), 79–82.
* J. Rohn, *Solvability of systems of interval linear equations and inequalities*, chapter 2 of M. Fiedler, J. Nedoma, J. Ramík, J. Rohn, K. Zimmermann, *Linear Optimization Problems with Inexact Data*, Springer (2006).
* V. Gabrel, C. Murat, N. Remli, *Linear programming with interval right hand sides*, International Transactions in Operational Research 17 (2010), 397–408.
* M. Hladík, *The worst case finite optimal value in interval linear programming*, Croatian Operational Research Review 9 (2018), 245–254.
* K. P. Halemane, I. E. Grossmann, *Optimal process design under uncertainty*, AIChE Journal 29 (1983), 425–433.
* R. E. Swaney, I. E. Grossmann, *An index for operational flexibility in chemical process design. Part I: Formulation and theory*, AIChE Journal 31 (1985), 621–630.
* Q. Zhang, I. E. Grossmann, R. M. Lima, *On the relation between flexibility analysis and robust optimization for linear systems*, AIChE Journal 62 (2016), 3109–3123.
* G. P. McCormick, *Computability of global solutions to factorable nonconvex programs: Part I. Convex underestimating problems*, Mathematical Programming 10 (1976), 147–175.
* A. Gleixner, T. Berthold, B. Müller, S. Weltge, *Three enhancements for optimization-based bound tightening*, Journal of Global Optimization 67 (2017), 731–757.
