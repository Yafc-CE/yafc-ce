using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// A solver row that burns one of the fuels of a <see cref="RecipeRow"/> that can burn several fuels: it consumes one unit of the fuel, produces
/// its spent fuel, and gives the energy of the fuel to the <see cref="FuelEnergyLink"/> of the recipe row. The solver chooses how much of each
/// fuel the recipe row burns.
/// </summary>
/// <param name="row">The recipe row that burns the fuel.</param>
/// <param name="rowColumn">The solver row of the recipe row, which finds the links of the fuel and the spent fuel.</param>
/// <param name="burnedFuel">The fuel that this solver row burns.</param>
/// <param name="energyLink">The link of the energy of the recipe row.</param>
/// <param name="energy">The energy of one unit of the fuel, in units of the first fuel of the recipe row.</param>
/// <param name="energyMj">The energy of one unit of the fuel, in MJ.</param>
internal sealed class FuelConversion(RecipeRow row, ISolverRow rowColumn, IObjectWithQuality<Goods> burnedFuel, FuelEnergyLink energyLink, float energy,
    float energyMj) : ISolverRow {

    /// <summary>
    /// The cost of each MJ of each further fuel of a row with several fuels, in the order of <see cref="ISolverRow.BaseCost"/>. When the fuels cost
    /// the same, such as unlinked ones, it makes the solver burn them in that order instead of mixing them at random. It is far below the cost of
    /// energy in <see cref="CostAnalysis"/> (0.1 per MJ).
    /// </summary>
    private const double PriorityCostPerMj = 1e-5;

    public IObjectWithQuality<Goods> burnedFuel { get; } = burnedFuel;

    /// <summary>
    /// The spent fuel of the <see cref="burnedFuel"/>, or <see langword="null"/> if it has none or the building has no slot for it.
    /// </summary>
    public IObjectWithQuality<Item>? spentFuel { get; } = (row.entity?.target.hasBurntInventory ?? true) ? burnedFuel.FuelResult() : null;

    /// <summary>
    /// The amount of the <see cref="burnedFuel"/> that the recipe row burns per second, from the last solve.
    /// </summary>
    public double fuelPerSecond { get; private set; }

    public RecipeLinks links { get; } = new() { ingredients = [null] };
    public IProductionLink? fuelLink => links.ingredients[0];
    public IProductionLink? spentFuelLink => spentFuel is null ? null : links.products[0, spentFuel.quality];

    /// <summary>
    /// Whether the table or its <see cref="PageGroup"/> makes or gets the <see cref="burnedFuel"/>, so the row burns it before the fuels that it
    /// imports. A link without any supply counts as no link, as it does in the solver.
    /// </summary>
    private bool isSupplied => fuelLink?.flags.HasFlags(ProductionLink.Flags.HasProduction) ?? false;

    IObjectWithQuality<Goods>? ISolverRow.fuel => null;
    (IProductionLink link, float amount)? ISolverRow.fuelEnergy => (energyLink, energy);
    float ISolverRow.fixedBuildings => 0;
    IEnumerable<SolverIngredient> ISolverRow.IngredientsForSolver => [new SolverIngredient(burnedFuel, 1, null, 0, null)];
    IEnumerable<SolverProduct> ISolverRow.ProductsForSolver => spentFuel is null ? [] : [new SolverProduct(spentFuel, 1, null, 0, null)];
    string ISolverRow.SolverName => $"{row.recipe?.QualityName()} burns {burnedFuel.QualityName()}";
    // The supplied fuels first, then the imported ones, each in the order of the row. This needs the flags of the links.
    double ISolverRow.BaseCost => PriorityCostPerMj * energyMj * row.fuelConversions.OrderBy(c => !c.isSupplied).ToList().IndexOf(this);
    RecipeRow? ISolverRow.RecipeRow => row;
    // The warnings of the infeasibility diagnostics go to the recipe row.
    RecipeParameters ISolverRow.parameters => row.parameters;
    double ISolverRow.recipesPerSecond { set => fuelPerSecond = value; }

    bool ISolverRow.FindLink(IObjectWithQuality<Goods> goods, [MaybeNullWhen(false)] out IProductionLink link) => rowColumn.FindLink(goods, out link);
}

/// <summary>
/// The link of the energy that the fuels of a <see cref="RecipeRow"/> that can burn several fuels give to it (see <see cref="FuelConversion"/>).
/// The energy is counted in units of the first fuel of the row. The user does not see this link.
/// </summary>
internal sealed class FuelEnergyLink(RecipeRow row) : IProductionLink {
    public RecipeRow row { get; } = row;
    public LinkAlgorithm algorithm => LinkAlgorithm.Match;
    public IObjectWithQuality<Goods> goods { get; } = row.fuel!; // null-forgiving: only a row with several fuels has this link.
    public float amount => 0;
    public HashSet<ISolverRow> capturedRecipes { get; } = [];
    public int solverIndex { get; set; }
    public float linkFlow { set { } }
    public float notMatchedFlow { get; set; }
    public ProductionTable owner => row.owner;
    public ProductionLink.Flags flags { get; set; }
    public IEnumerable<string> LinkWarnings => [];
    public ProductionLink? DisplayLink => null;
}
