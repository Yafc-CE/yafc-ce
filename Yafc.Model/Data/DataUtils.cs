using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Google.OrTools.LinearSolver;
using Serilog;
using Yafc.Core;
using Yafc.I18n;

namespace Yafc.Model;

public static partial class DataUtils {
    private static readonly ILogger logger = Logging.GetLogger(typeof(DataUtils));

    public static readonly FactorioObjectComparer<IFactorioObjectWrapper> DefaultOrdering = new FactorioObjectComparer<IFactorioObjectWrapper>((x, y) => {
        float yFlow = y.target.ApproximateFlow();
        float xFlow = x.target.ApproximateFlow();

        if (xFlow != yFlow) {
            return xFlow.CompareTo(yFlow);
        }

        Recipe? rx = x.target as Recipe;
        Recipe? ry = y.target as Recipe;

        if (rx != null || ry != null) {
            float xWaste = rx?.RecipeWaste() ?? 0;
            float yWaste = ry?.RecipeWaste() ?? 0;

            return xWaste.CompareTo(yWaste);
        }

        return y.target.Cost().CompareTo(x.target.Cost());
    });
    public static readonly FactorioObjectComparer<Goods> FuelOrdering = new FactorioObjectComparer<Goods>((x, y) => {
        if (x.fuelValue <= 0f && y.fuelValue <= 0f) {
            if (x is Fluid fx && y is Fluid fy) {
                return (x.Cost() / fx.heatValue).CompareTo(y.Cost() / fy.heatValue);
            }

            return DefaultOrdering.Compare(x, y);
        }
        return (x.Cost() / x.fuelValue).CompareTo(y.Cost() / y.fuelValue);
    });
    public static readonly FactorioObjectComparer<Recipe> DefaultRecipeOrdering = new FactorioObjectComparer<Recipe>((x, y) => {
        float yFlow = y.ApproximateFlow();
        float xFlow = x.ApproximateFlow();

        if (yFlow != xFlow) {
            return yFlow > xFlow ? 1 : -1;
        }

        return x.RecipeWaste().CompareTo(y.RecipeWaste());
    });
    public static readonly FactorioObjectComparer<Recipe> AlreadySortedRecipe = new FactorioObjectComparer<Recipe>(DefaultRecipeOrdering.Compare);
    public static readonly FactorioObjectComparer<EntityCrafter> CrafterOrdering = new FactorioObjectComparer<EntityCrafter>((x, y) => {
        if (x.energy?.type != y.energy?.type) {
            return Comparer<EntityEnergyType?>.Default.Compare(x.energy?.type, y.energy?.type);
        }

        if (x.baseCraftingSpeed != y.baseCraftingSpeed) {
            return y.baseCraftingSpeed.CompareTo(x.baseCraftingSpeed);
        }

        return x.Cost().CompareTo(y.Cost());
    });

    public static readonly FactorioObjectComparer<IFactorioObjectWrapper> DefaultSciencePackOrdering = new((x, y) => {
        float yFlow = y.target.ApproximateFlow();
        float xFlow = x.target.ApproximateFlow();

        if (xFlow != yFlow) {
            return yFlow.CompareTo(xFlow);
        }

        return x.target.Cost().CompareTo(y.target.Cost());
    });

    public static FavoritesComparer<Goods> FavoriteFuel { get; private set; } = null!; // null-forgiving: Set by SetupForProject when loading a project.
    public static FavoritesComparer<EntityCrafter> FavoriteCrafter { get; private set; } = null!; // null-forgiving: Set by SetupForProject when loading a project.
    public static FavoritesComparer<Module> FavoriteModule { get; private set; } = null!; // null-forgiving: Set by SetupForProject when loading a project.

    public static readonly IComparer<FactorioObject> DeterministicComparer = new FactorioObjectDeterministicComparer();
    public static readonly IComparer<Fluid> FluidTemperatureComparer = new FluidTemperatureComparerImp();

    public static Bits GetMilestoneOrder(FactorioId id) {
        var ms = Milestones.Instance;

        if (ms.GetMilestoneResult(id).IsClear()) {
            // subtracting 1 of all zeros would set all bits ANDing this with lockedMask is equal to lockedMask
            return ms.lockedMask;
        }
        return (ms.GetMilestoneResult(id) - 1) & ms.lockedMask;
    }

    /// <summary>
    /// Gets an <see cref="IComparer{T}"/> where the <paramref name="first"/> always comes first.
    /// </summary>
    /// <typeparam name="T">The type of objects to compare.</typeparam>
    /// <param name="first">The object that compares before any other value, including <see langword="null"/>.</param>
    /// <param name="comparer">The comparer to use when neither of the compared objects is <paramref name="first"/>.</param>
    /// <returns>An <see cref="IComparer{T}"/> that sorts <paramref name="first"/> before any other value,
    /// and sorts all other values the same way <paramref name="comparer"/> does.</returns>
    public static IComparer<T> CustomFirstItemComparer<T>(T first, IComparer<T> comparer) where T : notnull
        => new CustomFirstComparer<T>(first, comparer);

    private class CustomFirstComparer<T>(T first, IComparer<T> comparer) : IComparer<T> where T : notnull {
        public int Compare(T? x, T? y) {
            if (first.Equals(x) && first.Equals(y)) { return 0; }
            if (first.Equals(x)) { return -1; }
            if (first.Equals(y)) { return 1; }
            return comparer.Compare(x, y);
        }
    }

    public static string dataPath { get; internal set; } = "";
    public static string modsPath { get; internal set; } = "";
    public static bool expensiveRecipes { get; internal set; }

    /// <summary>
    /// If <see langword="true"/>, recipe selection windows will only display recipes that provide net production or consumption of the <see cref="Goods"/> in question.
    /// If <see langword="false"/>, recipe selection windows will show all recipes that produce or consume any quantity of that <see cref="Goods"/>.<br/>
    /// For example, Kovarex enrichment will appear for both production and consumption of both U-235 and U-238 when <see langword="false"/>,
    /// but will appear as only producing U-235 and consuming U-238 when <see langword="true"/>.
    /// </summary>
    public static bool netProduction { get; internal set; }

    public static readonly Random random = new Random();

    /// <summary>
    /// Call to get the favorite or only useful item in the list, considering milestones, accessibility, and <see cref="FactorioObject.specialType"/>,
    /// provided there is exactly one such item.
    /// If no best item exists, returns <see langword="null"/>. Always returns a tooltip applicable to using ctrl+click to add a recipe.
    /// </summary>
    /// <typeparam name="T">The element type of <paramref name="list"/>. This type must be derived from <see cref="FactorioObject"/>.</typeparam>
    /// <param name="list">The array of items to search.</param>
    /// <param name="recipeHint">Upon return, contains a hint that is applicable to using ctrl+click to add a recipe.
    /// This will either suggest using ctrl+click, or explain why ctrl+click cannot be used.
    /// It is not useful when <typeparamref name="T"/> is not <see cref="Recipe"/>.</param>
    /// <returns>Items that are not accessible at the current milestones are always ignored. After those have been discarded, 
    /// the return value is the first applicable entry in the following list:
    /// <list type="bullet">
    /// <item>The only normal item in <paramref name="list"/>.</item>
    /// <item>The only normal user favorite in <paramref name="list"/>.</item>
    /// <item>The only item in <paramref name="list"/>, considering both normal and special items.</item>
    /// <item>The only user favorite in <paramref name="list"/>, considering both normal and special items.</item>
    /// <item>If no previous options are applicable, <see langword="null"/>.</item>
    /// </list></returns>
    public static T? SelectSingle<T>(this T[] list, out string recipeHint) where T : FactorioObject {
        return @internal(list, true, out recipeHint) ?? @internal(list, false, out recipeHint);

        static T? @internal(T[] list, bool excludeSpecial, out string recipeHint) {
            HashSet<FactorioObject> userFavorites = Project.current.preferences.favorites;
            bool acceptOnlyFavorites = false;
            T? element = null;

            if (list.Any(t => t.IsAccessible())) {
                recipeHint = LSs.CtrlClickHintCompleteMilestones;
            }
            else {
                recipeHint = LSs.CtrlClickHintMarkAccessible;
            }

            foreach (T elem in list) {
                // Always consider normal entries. A list with two normals and one special should select nothing, rather than selecting the only special item.
                if (!elem.IsAccessibleWithCurrentMilestones() || (elem.specialType != FactorioObjectSpecialType.Normal && excludeSpecial)) {
                    continue;
                }

                if (userFavorites.Contains(elem)) {
                    if (!acceptOnlyFavorites || element == null) {
                        element = elem;
                        recipeHint = LSs.CtrlClickHintWillAddFavorite;
                        acceptOnlyFavorites = true;
                    }
                    else {
                        recipeHint = LSs.CtrlClickHintMultipleFavorites;

                        return null;
                    }
                }
                else if (!acceptOnlyFavorites) {
                    if (element == null) {
                        element = elem;
                        recipeHint = excludeSpecial ? LSs.CtrlClickHintWillAddNormal : LSs.CtrlClickHintWillAddSpecial;
                    }
                    else {
                        element = null;
                        recipeHint = LSs.CtrlClickHintSetFavorite;
                        acceptOnlyFavorites = true;
                    }
                }
            }

            return element;
        }
    }

    /// <summary>
    /// Returns the first fuel set that has any fuel that the <paramref name="entity"/> accepts, or <see langword="null"/> if there is none or the
    /// entity accepts a favorite fuel, which has priority over the sets. A new recipe row with the entity burns this set (see
    /// <see cref="RecipeRow.SetDefaultFuels"/>).
    /// </summary>
    public static FuelSet? DefaultFuelSet(EntityCrafter entity) {
        Goods[] acceptedFuels = entity.energy?.fuels ?? [];
        ProjectPreferences preferences = Project.current.preferences;

        if (acceptedFuels.Any(preferences.favorites.Contains)) {
            return null;
        }

        return preferences.fuelSets.Find(s => s.fuels.Any(acceptedFuels.Contains));
    }

    /// <summary>
    /// Returns the fuel of a new recipe row with the <paramref name="entity"/> when it has no <see cref="DefaultFuelSet"/>: the first fuel that
    /// the entity accepts in the order of <see cref="FavoriteFuel"/> (favorite fuels first), or no fuel if it accepts none.
    /// </summary>
    public static List<IObjectWithQuality<Goods>> DefaultFuels(EntityCrafter entity) {
        Goods? best = entity.energy?.fuels.AutoSelect(FavoriteFuel);

        return best is null ? [] : [best.With(Quality.Normal)];
    }

    public static void SetupForProject(Project project) {
        FavoriteFuel = new FavoritesComparer<Goods>(project, FuelOrdering);
        FavoriteCrafter = new FavoritesComparer<EntityCrafter>(project, CrafterOrdering);
        FavoriteModule = new FavoritesComparer<Module>(project, DefaultOrdering);
    }

    private class FactorioObjectDeterministicComparer : IComparer<IFactorioObjectWrapper> {
        // id comparison is deterministic because objects are sorted deterministically
        public int Compare(IFactorioObjectWrapper? x, IFactorioObjectWrapper? y) => Comparer<int?>.Default.Compare((int?)x?.target.id, (int?)y?.target.id);
    }

    private class FluidTemperatureComparerImp : IComparer<Fluid> {
        public int Compare(Fluid? x, Fluid? y) => Comparer<int?>.Default.Compare(x?.temperature, y?.temperature);
    }

    public class FactorioObjectComparer<T>(Comparison<T> similarComparison) : IComparer<T> where T : IFactorioObjectWrapper {
        private readonly Comparison<T> similarComparison = similarComparison;

        public int Compare(T? x, T? y) {
            if (x == null) {
                return y == null ? 0 : 1;
            }

            if (y == null) {
                return -1;
            }

            if (x.target.specialType != y.target.specialType) {
                return x.target.specialType - y.target.specialType;
            }

            Bits msx = GetMilestoneOrder(x.target.id);
            Bits msy = GetMilestoneOrder(y.target.id);

            if (msx != msy) {
                return msx.CompareTo(msy);
            }

            return similarComparison(x, y);
        }
    }

    // Relax solver parameters as returning imprecise solution is better than no solution at all
    // It is not like we need 8 digits of precision after all, most computations in YAFC are done in singles
    // see all properties here: https://github.com/google/or-tools/blob/stable/ortools/glop/parameters.proto
    private const string SolverParameters = "solution_feasibility_tolerance:1e-1";

    public static Solver CreateSolver() {
        Solver solver = Solver.CreateSolver("GLOP_LINEAR_PROGRAMMING");
        _ = solver.SetSolverSpecificParametersAsString(SolverParameters);
        return solver;
    }

    /// <summary>
    /// Makes a solver from <see cref="CreateSolver"/> solve without the presolve. GLOP's presolve can fail on a model that GLOP solves without it:
    /// the dual values that its postsolve computes can violate the tolerance (ABNORMAL), or the presolved model can look infeasible (INFEASIBLE).
    /// </summary>
    public static void DisablePresolve(this Solver solver)
        // Setting the parameters replaces all earlier ones, so the relaxed parameters must be set again.
        => _ = solver.SetSolverSpecificParametersAsString(SolverParameters + " use_preprocessing:false");

    /// <summary>
    /// Makes a solver from <see cref="CreateSolver"/> solve without the presolve, like <see cref="DisablePresolve"/>, and stop only at the exact
    /// optimum. By default, GLOP stops when the remaining improvements of the objective are small.
    /// </summary>
    public static void RequireExactOptimum(this Solver solver)
        => _ = solver.SetSolverSpecificParametersAsString(SolverParameters + " use_preprocessing:false dual_feasibility_tolerance:1e-12");

    public static Solver.ResultStatus TrySolveWithDifferentSeeds(this Solver solver) {
        for (int i = 0; i < 3; i++) {
            Stopwatch time = Stopwatch.StartNew();
            var result = solver.Solve();
            logger.Information("Solution completed in {ElapsedTime}ms with result {result}", time.ElapsedMilliseconds, result);

            if (result == Solver.ResultStatus.ABNORMAL) {
                // Setting the parameters replaces all earlier ones, so the relaxed parameters must be set again with the seed.
                _ = solver.SetSolverSpecificParametersAsString(SolverParameters + " random_seed:" + random.Next());
                continue;
            } /*else
                VerySlowTryFindBadObjective(solver);*/

            return result;
        }
        return Solver.ResultStatus.ABNORMAL;
    }

    public static void VerySlowTryFindBadObjective(Solver solver) {
        var vars = solver.variables();
        var obj = solver.Objective();
        logger.Information(solver.ExportModelAsLpFormat(false));

        foreach (var v in vars) {
            obj.SetCoefficient(v, 0);
            var result = solver.Solve();

            if (result == Solver.ResultStatus.OPTIMAL) {
                logger.Warning("Infeasibility candidate: {candidate}", v.Name());

                return;
            }
        }
    }

    public static bool RemoveValue<TKey, TValue>(this Dictionary<TKey, TValue> dict, TValue value) where TKey : notnull {
        var comparer = EqualityComparer<TValue>.Default;
        foreach (var (k, v) in dict) {
            if (comparer.Equals(v, value)) {
                _ = dict.Remove(k);

                return true;
            }
        }

        return false;
    }

    public static void SetCoefficientCheck(this Constraint cstr, Variable var, float amount, ref Variable prev) {
        if (prev == var) {
            amount += (float)cstr.GetCoefficient(var);
        }
        else {
            prev = var;
        }

        cstr.SetCoefficient(var, amount);
    }

    /// <summary>
    /// Orders the user's favorites first, then the objects that the user selected most since the project was opened (see <see cref="RecordUse"/>),
    /// and the rest by <paramref name="def"/>.
    /// </summary>
    public class FavoritesComparer<T>(Project project, IComparer<T> def) : IComparer<T> where T : FactorioObject {
        private readonly Dictionary<T, int> bumps = [];
        private readonly IComparer<T> def = def;
        private readonly HashSet<FactorioObject> userFavorites = project.preferences.favorites;

        /// <summary>
        /// Moves <paramref name="x"/> up in the order, as if the user selected it <paramref name="count"/> times. Does not add it to the favorites.
        /// </summary>
        public void RecordUse(T x, int count = 1) {
            if (x == null) {
                return;
            }

            _ = bumps.TryGetValue(x, out int prev);
            bumps[x] = prev + count;
        }

        public int Compare(T? x, T? y) {
            if (x is null || y is null) {
                return Comparer<object>.Default.Compare(x, y);
            }

            bool hasX = userFavorites.Contains(x);
            bool hasY = userFavorites.Contains(y);

            if (hasX != hasY) {
                return hasY.CompareTo(hasX);
            }

            _ = bumps.TryGetValue(x, out int ix);
            _ = bumps.TryGetValue(y, out int iy);

            if (ix == iy) {
                return def.Compare(x, y);
            }

            return iy.CompareTo(ix);
        }
    }

    public static float GetProductionPerRecipe(this RecipeOrTechnology recipe, Goods product) {
        float amount = 0f;

        foreach (var p in recipe.products) {
            if (p.goods == product) {
                amount += p.amount;
            }
        }
        return amount;
    }

    public static float GetConsumptionPerRecipe(this RecipeOrTechnology recipe, Goods product) {
        float amount = 0f;

        foreach (var ingredient in recipe.ingredients) {
            if (ingredient.ContainsVariant(product)) {
                amount += ingredient.amount;
            }
        }
        return amount;
    }

    public static FactorioObjectComparer<Recipe> GetRecipeComparerFor(Goods goods) => new FactorioObjectComparer<Recipe>((x, y) => (x.Cost(true) / x.GetProductionPerRecipe(goods)).CompareTo(y.Cost(true) / y.GetProductionPerRecipe(goods)));

    public static T? AutoSelect<T>(this IEnumerable<T> list, IComparer<T>? comparer = default) {
        if (comparer == null) {
            if (DefaultOrdering is IComparer<T> defaultComparer) {
                comparer = defaultComparer;
            }
            else {
                comparer = Comparer<T>.Default;
            }
        }

        bool first = true;
        T? best = default;

        foreach (var elem in list) {
            if (first || comparer.Compare(best, elem) > 0) {
                first = false;
                best = elem;
            }
        }
        return best;
    }

    public static IEnumerable<T> WhereNotNull<T>(this IEnumerable<T?> values) where T : notnull => values.Where(x => x is not null)!; // null-forgiving: We're filtering out the nulls.

    /// <summary>
    /// As <see cref="Enumerable.SingleOrDefault{TSource}(IEnumerable{TSource})"/>, but multiple values do not cause an exception when
    /// <paramref name="throwIfMultiple"/> is <see langword="false"/>. in that case, this method returns the default value for <typeparamref name="T"/> instead.
    /// </summary>
    public static T? SingleOrDefault<T>(this IEnumerable<T> values, bool throwIfMultiple)
        => throwIfMultiple ? values.SingleOrDefault() : values.SingleOrDefault(null!, false); // null-forgiving: Our SingleOrDefault allows a null predicate when throwIfMultiple is false.

    /// <summary>
    /// As <see cref="Enumerable.SingleOrDefault{TSource}(IEnumerable{TSource}, Func{TSource, bool})"/>, but multiple matching values do not cause an exception when
    /// <paramref name="throwIfMultiple"/> is <see langword="false"/>. in that case, this method returns the default value for <typeparamref name="T"/> instead.
    /// </summary>
    public static T? SingleOrDefault<T>(this IEnumerable<T> values, Func<T, bool> predicate, bool throwIfMultiple) {
        if (throwIfMultiple) {
            return values.SingleOrDefault(predicate);
        }

        bool found = false;
        T? foundItem = default;

        foreach (T item in values) {
            if (predicate?.Invoke(item) ?? true) { // defend against null here to allow the other overload to pass null, rather than re-implementing the loop.
                if (found) {
                    return default;
                }

                found = true;
                foundItem = item;
            }
        }
        return foundItem;
    }

    public static void MoveListElementIndex<T>(this IList<T> list, int from, int to) {
        var moving = list[from];

        if (from > to) {
            for (int i = from - 1; i >= to; i--) {
                list[i + 1] = list[i];
            }
        }
        else {
            for (int i = from; i < to; i++) {
                list[i] = list[i + 1];
            }
        }

        list[to] = moving;
    }

    public static T RecordUndo<T>(this T target, bool visualOnly = false) where T : ModelObject {
        target.CreateUndoSnapshot(visualOnly);
        return target;
    }

    public static T RecordChange<T>(this T target) where T : ModelObject {
        target.undo.RecordChange();
        return target;
    }

    public static void MoveListElement<T>(this IList<T> list, T from, T to) where T : notnull {
        int fromIndex = list.IndexOf(from);
        int toIndex = list.IndexOf(to);
        if (fromIndex >= 0 && toIndex >= 0) {
            MoveListElementIndex(list, fromIndex, toIndex);
        }
    }

    private const char NO = (char)0;
    public static readonly (char suffix, float multiplier, string format)[] FormatSpec =
    [
        ('μ', 1e6f, "0.##"),
        ('μ', 1e6f, "0.##"),
        ('μ', 1e6f, "0.#"),
        ('μ', 1e6f, "0"),
        ('μ', 1e6f, "0"), // skipping m (milli-) because too similar to M (mega-)
        (NO, 1e0f, "0.####"),
        (NO, 1e0f, "0.###"),
        (NO, 1e0f, "0.##"),
        (NO, 1e0f, "0.##"), // [1-10]
        (NO, 1e0f, "0.#"),
        (NO, 1e0f, "0"),
        ('k', 1e-3f, "0.##"),
        ('k', 1e-3f, "0.#"),
        ('k', 1e-3f, "0"),
        ('M', 1e-6f, "0.##"),
        ('M', 1e-6f, "0.#"),
        ('M', 1e-6f, "0"),
        ('G', 1e-9f, "0.##"),
        ('G', 1e-9f, "0.#"),
        ('G', 1e-9f, "0"),
        ('T', 1e-12f, "0.##"),
        ('T', 1e-12f, "0.#"),
    ];

    public static readonly (char suffix, float multiplier, string format)[] PreciseFormat =
    [
        ('μ', 1e6f, "0.000000"),
        ('μ', 1e6f, "0.000000"),
        ('μ', 1e6f, "0.00000"),
        ('μ', 1e6f, "0.0000"),
        ('μ', 1e6f, "0.0000"), // skipping m (milli-) because too similar to M (mega-)
        (NO, 1e0f, "0.00000000"),
        (NO, 1e0f, "0.0000000"),
        (NO, 1e0f, "0.000000"),
        (NO, 1e0f, "0.000000"), // [1-10]
        (NO, 1e0f, "00.00000"),
        (NO, 1e0f, "000.0000"),
        (NO, 1e0f, "0 000.000"),
        (NO, 1e0f, "00 000.00"),
        (NO, 1e0f, "000 000.0"),
        (NO, 1e0f, "0 000 000"),
    ];

    private static readonly StringBuilder amountBuilder = new StringBuilder();
    public static bool HasFlags<T>(this T enumeration, T flags) where T : unmanaged, Enum {
        int target = Unsafe.As<T, int>(ref flags);

        return (Unsafe.As<T, int>(ref enumeration) & target) == target;
    }

    public static bool HasFlagAny<T>(this T enumeration, T flags) where T : unmanaged, Enum => (Unsafe.As<T, int>(ref enumeration) & Unsafe.As<T, int>(ref flags)) != 0;

    public static string FormatTime(float time) {
        _ = amountBuilder.Clear();

        if (time < 10f) {
            return LSs.FormatTimeInSeconds.L(time.ToString("#.#"));
        }

        if (time < 60f) {
            return LSs.FormatTimeInSeconds.L(time.ToString("#"));
        }

        if (time < 600f) {
            return LSs.FormatTimeInMinutes.L((time / 60f).ToString("#.#"));
        }

        if (time < 3600f) {
            return LSs.FormatTimeInMinutes.L((time / 60f).ToString("#"));
        }

        if (time < 36000f) {
            return LSs.FormatTimeInHours.L((time / 3600f).ToString("#.#"));
        }

        return LSs.FormatTimeInHours.L((time / 3600f).ToString("#"));
    }

    public static string FormatAmount(float amount, UnitOfMeasure unit, bool precise = false) {
        var (multiplier, unitSuffix) = Project.current == null ? (1f, null) : Project.current.ResolveUnitOfMeasure(unit);

        return FormatAmountRaw(amount, multiplier, unitSuffix, precise ? PreciseFormat : FormatSpec);
    }

    public static string FormatAmountRaw(float amount, float unitMultiplier, string? unitSuffix, (char suffix, float multiplier, string format)[] formatSpec) {
        if (float.IsNaN(amount) || float.IsInfinity(amount)) {
            return "-";
        }

        if (amount == 0f) {
            return "0" + unitSuffix;
        }

        _ = amountBuilder.Clear();

        if (amount < 0) {
            _ = amountBuilder.Append('-');
            amount = -amount;
        }

        amount *= unitMultiplier;
        int idx = MathUtils.Clamp(MathUtils.Floor(MathF.Log10(amount)) + 8, 0, formatSpec.Length - 1);
        (char suffix, float multiplier, string format) = formatSpec[idx];
        _ = amountBuilder.Append((amount * multiplier).ToString(format));

        if (suffix != NO) {
            _ = amountBuilder.Append(suffix);
        }

        _ = amountBuilder.Append(unitSuffix);

        return amountBuilder.ToString();
    }

    [GeneratedRegex(@"^([-+0-9.e]+)([μukmgt]?)(/[hmst]|[WJsbp%]?)$", RegexOptions.IgnoreCase)]
    private static partial Regex ParseAmountRegex();

    /// <summary>
    /// Tries to parse a user-supplied production rate into the standard internal format, as specified by <paramref name="unit"/>.
    /// Values are accepted in any format that YAFC can display, and consist of:<br/>
    /// * A floating point number<br/>
    /// * An optional SI prefix from μukMGT, case sensitive only for u and μ. (For historical reasons, m and M are both mega-; the milli- prefix is unused and unavailable.)<br/>
    /// * An optional W, J, s, b, p, %, /s, /m, /h, or /t, case insensitive and permitted when appropriate (e.g. W only for power; no b on fluids; p only if Project.current.preferences.fluidUnit has a value).
    /// </summary>
    /// <param name="str">The string to parse.</param>
    /// <param name="amount">The parsed amount, or an unspecified value if the string could not be parsed.</param>
    /// <param name="unit">The unit that applies to this value. <see cref="UnitOfMeasure.Celsius"/> is not supported.</param>
    /// <returns>True if the string could be parsed as the specified unit, false otherwise.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="unit"/> is <see cref="UnitOfMeasure.Celsius"/>.</exception>
    public static bool TryParseAmount(string str, out float amount, UnitOfMeasure unit) {
        if (unit is UnitOfMeasure.Celsius) { throw new ArgumentException("Parsing to UnitOfMeasure.Celsius is not supported.", nameof(unit)); }

        var (mul, _) = Project.current.ResolveUnitOfMeasure(unit);
        float multiplier = unit is UnitOfMeasure.Megawatt or UnitOfMeasure.Megajoule ? 1e6f : 1f;

        str = str.Replace(" ", ""); // Remove spaces to support parsing from the "10 000" precise format, and to simplify the regex.
        var groups = ParseAmountRegex().Match(str).Groups;
        amount = 0;

        if (groups.Count < 4 || !float.TryParse(groups[1].Value, out amount)) {
            return false;
        }

        switch (groups[2].Value.SingleOrDefault()) { // μukMGT
            case 'u' or 'μ':
                multiplier = 1e-6f;
                break;
            case 'k' or 'K':
                multiplier = 1e3f;
                break;
            case 'm' or 'M':
                multiplier = 1e6f;
                break;
            case 'g' or 'G':
                multiplier = 1e9f;
                break;
            case 't' or 'T':
                multiplier = 1e12f;
                break;
            case 'U' or 'Μ' or 'K': // capital u or μ, or Kelvin symbol; false positive in the regex match
                return false;
        }

        switch (groups[3].Value.ToUpperInvariant()) { // JWsbp% or /hms
            case "W" when unit is UnitOfMeasure.Megawatt:
            case "J" when unit is UnitOfMeasure.Megajoule:
                if (groups[2].Value.Length == 0) {
                    // "10", "10M" and "10MW" should all be parsed as ten megawatts, but "10W" should be parsed as ten watts.
                    multiplier = 1;
                }
                break;
            case "S" when unit is UnitOfMeasure.Second:
            case "%" when unit is UnitOfMeasure.Percent:
                break;
            case "W" or "J" or "S" or "%":
                // Text units that don't match the expected units.
                return false;
            case not "" when unit is not UnitOfMeasure.ItemPerSecond and not UnitOfMeasure.FluidPerSecond and not UnitOfMeasure.PerSecond:
                // Time-based modifiers on non-time-based units.
                return false;
            case "B":
                if (unit != UnitOfMeasure.ItemPerSecond) {
                    return false; // allow belts for items only
                }
                if (Project.current.preferences.itemUnit > 0) {
                    mul = 1 / Project.current.preferences.itemUnit;
                }
                else if (Project.current.preferences.defaultBelt is not null) {
                    mul = 1 / Project.current.preferences.defaultBelt.beltItemsPerSecond;
                }
                else {
                    return false; // I don't know what to divide by when setting mul
                }
                break;
            case "P":
                // allow pipes only for fluids, and only when the pipe throughput is specified
                if (unit != UnitOfMeasure.FluidPerSecond || Project.current.preferences.fluidUnit == 0) {
                    return false;
                }
                mul = 1 / Project.current.preferences.fluidUnit;
                break;
            case "/S":
                mul = 1;
                break;
            case "/M":
                mul = 60;
                break;
            case "/H":
                mul = 3600;
                break;
            case "/T":
                (mul, _) = Project.current.preferences.GetPerTimeUnit();
                break;
        }

        multiplier /= mul;
        amount *= multiplier;

        return amount is <= 1e15f and >= -1e15f;
    }

    /// <summary>
    /// Formats a range of amounts as "min–max", with the unit only after the maximum, like <see cref="FormatAmount"/>. If both are the same, this
    /// formats one amount. <see cref="TryParseAmountRange"/> can read the result.
    /// </summary>
    public static string FormatAmountRange(float min, float max, UnitOfMeasure unit) {
        if (min == max) {
            return FormatAmount(max, unit);
        }

        (float multiplier, _) = Project.current == null ? (1f, null) : Project.current.ResolveUnitOfMeasure(unit);

        return FormatAmountRaw(min, multiplier, null, FormatSpec) + "–" + FormatAmount(max, unit);
    }

    /// <summary>
    /// Tries to parse a user-supplied range of production rates: two amounts separated by "..", "–" or "-", such as "0..2", "0.5–1k/m" or
    /// "1-2", or a single amount. Each amount is parsed like <see cref="TryParseAmount"/>; a unit of time, belts or pipes after the maximum also
    /// applies to a minimum without one. The amounts must not be negative, and the minimum must not be above the maximum.
    /// </summary>
    /// <param name="str">The string to parse.</param>
    /// <param name="min">The parsed minimum, or <see langword="null"/> if the string is a single amount.</param>
    /// <param name="max">The parsed maximum, or the single amount.</param>
    /// <param name="unit">The unit that applies to the values.</param>
    /// <returns><see langword="true"/> if the string could be parsed as a range or as a single amount.</returns>
    public static bool TryParseAmountRange(string str, out float? min, out float max, UnitOfMeasure unit) {
        min = null;
        int separator = str.IndexOf("..", StringComparison.Ordinal);
        int separatorLength = 2;

        if (separator < 0) {
            separator = str.IndexOf('–');
            separatorLength = 1;
        }

        for (int i = 1; separator < 0 && i < str.Length; i++) {
            // A minus sign at the start is a negative amount, and after an e it is an exponent (1e-3).
            if (str[i] == '-' && str[i - 1] is not ('e' or 'E')) {
                separator = i;
            }
        }

        if (separator < 0) {
            return TryParseAmount(str, out max, unit);
        }

        max = 0;
        string minText = str[..separator];
        string maxText = str[(separator + separatorLength)..];

        // "1-60/m" means 1/m to 60/m, like FormatAmountRange writes it, and not 1 in the displayed unit.
        if (RateUnit(minText).Length == 0) {
            minText += RateUnit(maxText);
        }

        if (!TryParseAmount(minText, out float parsedMin, unit) || !TryParseAmount(maxText, out max, unit) || parsedMin < 0 || parsedMin > max) {
            return false;
        }

        min = parsedMin;

        return true;
    }

    /// <summary>
    /// Returns the unit of time, belts or pipes at the end of an amount typed by the user (such as "/m" in "1k/m"), or an empty string if it has
    /// none. Other units (W, J, s, %) are not returned: a number without them already has the expected unit.
    /// </summary>
    private static string RateUnit(string amount) {
        Match match = ParseAmountRegex().Match(amount.Replace(" ", ""));
        string rateUnit = match.Success ? match.Groups[3].Value : "";

        return rateUnit.StartsWith('/') || rateUnit is "b" or "B" or "p" or "P" ? rateUnit : "";
    }

    public static void WriteException(this TextWriter writer, Exception ex) {
        writer.WriteLine("Exception: " + ex.Message);
        writer.WriteLine(ex.StackTrace);
    }

    public static string? ReadLine(byte[] buffer, ref int position) {
        if (position > buffer.Length) {
            return null;
        }

        int nextPosition = Array.IndexOf(buffer, (byte)'\n', position);

        if (nextPosition == -1) {
            nextPosition = buffer.Length;
        }

        string str = Encoding.UTF8.GetString(buffer, position, nextPosition - position);
        position = nextPosition + 1;

        return str;
    }

    public static bool Match(this IObjectWithQuality<FactorioObject>? obj, SearchQuery query) => (obj?.target).Match(query);
    public static bool Match(this FactorioObject? obj, SearchQuery query) {
        if (query.empty) {
            return true;
        }

        if (obj == null) {
            return false;
        }

        foreach (string token in query.tokens) {
            if (obj.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0
                && obj.locName.IndexOf(token, StringComparison.InvariantCultureIgnoreCase) < 0
                && (obj.locDescr == null || obj.locDescr.IndexOf(token, StringComparison.InvariantCultureIgnoreCase) < 0)
                && (obj.factorioType == null || obj.factorioType.IndexOf(token, StringComparison.InvariantCultureIgnoreCase) < 0)) {

                return false;
            }
        }

        return true;
    }

    public static bool IsSourceResource(this FactorioObject? obj) => Project.current.preferences.sourceResources.Contains(obj!); // null-forgiving: non-nullable collections are happy to report they don't contain null values.
}

public enum UnitOfMeasure {
    None,
    Percent,
    Second,
    PerSecond,
    ItemPerSecond,
    FluidPerSecond,
    Megawatt,
    Megajoule,
    Celsius,
}
