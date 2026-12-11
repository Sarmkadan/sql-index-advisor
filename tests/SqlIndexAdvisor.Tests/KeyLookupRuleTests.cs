using SqlIndexAdvisor.Core.Model;
using SqlIndexAdvisor.Core.Rules;
using Xunit;

namespace SqlIndexAdvisor.Tests;

/// <summary>
/// Tests for <see cref="KeyLookupRule"/>, which turns a SQL Server Key Lookup (or RID Lookup) that follows an
/// index seek into a covering-index recommendation. Plans are built by hand: a Nested Loops join with an
/// index seek and a lookup as its two inputs.
/// </summary>
public class KeyLookupRuleTests
{
    private const string NestedLoopsOperator = "Nested Loops";
    private const string SeekOperator = "Index Seek";
    private const string KeyLookupOperator = "Key Lookup";
    private const string RidLookupOperator = "RID Lookup";

    private const string OrdersTable = "orders";
    private const string CustomerIdColumn = "customer_id";
    private const string SeekIndexName = "IX_orders_customer_id";

    private const double TotalCost = 100.0;
    private const double SeekCost = 0.05;
    private const double MinRelativeCost = 0.10;
    private const double LowCost = 0.05;
    private const double MediumCost = 0.45;

    private static readonly string[] SeekPredicates = { CustomerIdColumn };
    private static readonly string[] LookupOutputs = { "id", CustomerIdColumn, "total", "status" };

    private readonly KeyLookupRule _rule = new();

    [Fact]
    public void Evaluate_LookupAfterSeekWithPredicates_RecommendsCoveringIndexWithOutputAsInclude()
    {
        // Arrange
        var plan = BuildPlan(MediumCost, KeyLookupOperator, SeekPredicates, LookupOutputs);

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        var recommendation = Assert.Single(recommendations);
        Assert.Equal(OrdersTable, recommendation.Table);
        Assert.Equal(new[] { CustomerIdColumn }, recommendation.KeyColumns);
        // The seek column is already a key, so it must not be repeated as an INCLUDE.
        Assert.Equal(new[] { "id", "total", "status" }, recommendation.IncludeColumns);
        Assert.Equal(SeekIndexName, recommendation.ExistingIndexName);
        Assert.Equal(45.0, recommendation.EstimatedImpactPercent);
        Assert.Equal(MediumCost, recommendation.SourceNodeCost);
        Assert.Equal(Confidence.Medium, recommendation.Confidence);
        Assert.Equal(
            "Key Lookup on orders follows an index seek with equality on (customer_id) and then performs a lookup; a covering index could avoid the extra lookup.",
            Assert.Single(recommendation.Reasons));
    }

    [Fact]
    public void Evaluate_RidLookupAfterSeekWithPredicates_IsTreatedAsKeyLookup()
    {
        // Arrange
        var plan = BuildPlan(MediumCost, RidLookupOperator, SeekPredicates, LookupOutputs);

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        var recommendation = Assert.Single(recommendations);
        Assert.Equal(new[] { CustomerIdColumn }, recommendation.KeyColumns);
    }

    [Fact]
    public void Evaluate_LookupBelowMinRelativeCost_ReturnsNoRecommendation()
    {
        // Arrange
        var plan = BuildPlan(LowCost, KeyLookupOperator, SeekPredicates, LookupOutputs);

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Evaluate_LookupJustBelowMinRelativeCost_ReturnsNoRecommendation()
    {
        // Arrange
        var plan = BuildPlan(MinRelativeCost - 0.0001, KeyLookupOperator, SeekPredicates, LookupOutputs);

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    [Theory]
    [InlineData(0.60, Confidence.High)]
    [InlineData(0.59, Confidence.Medium)]
    [InlineData(0.30, Confidence.Medium)]
    [InlineData(0.29, Confidence.Low)]
    [InlineData(0.10, Confidence.Low)]
    public void Evaluate_ConfidenceBoundaries_MapRelativeCostToConfidence(double relativeCost, Confidence expected)
    {
        // Arrange
        var plan = BuildPlan(relativeCost, KeyLookupOperator, SeekPredicates, LookupOutputs);

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Equal(expected, Assert.Single(recommendations).Confidence);
    }

    [Fact]
    public void Evaluate_LookupWithoutSiblingSeek_FallsBackToParentPredicateColumns()
    {
        // Arrange - the join itself carries the equality predicate; no seek sibling exists.
        var join = new PlanNode
        {
            Operator = NestedLoopsOperator,
            RelativeCost = 0.0,
            PredicateColumns = { CustomerIdColumn }
        };
        var lookup = new PlanNode
        {
            Operator = KeyLookupOperator,
            TableName = OrdersTable,
            RelativeCost = MediumCost,
            OutputColumns = { "id", "total" }
        };
        lookup.Parent = join;
        var plan = new ExecutionPlan
        {
            Dialect = PlanDialect.SqlServer,
            EstimatedTotalCost = TotalCost,
            Nodes = new List<PlanNode> { join, lookup }
        };

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        var recommendation = Assert.Single(recommendations);
        Assert.Equal(new[] { CustomerIdColumn }, recommendation.KeyColumns);
        Assert.Equal(new[] { "id", "total" }, recommendation.IncludeColumns);
        Assert.Null(recommendation.ExistingIndexName);
    }

    [Fact]
    public void Evaluate_LookupWithoutAnyPredicateColumns_ReturnsNoRecommendation()
    {
        // Arrange - neither the seek sibling nor the parent carries equality columns.
        var plan = BuildPlan(MediumCost, KeyLookupOperator, Array.Empty<string>(), LookupOutputs);

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Evaluate_LookupWithoutTableName_ReturnsNoRecommendation()
    {
        // Arrange
        var plan = BuildPlan(MediumCost, KeyLookupOperator, SeekPredicates, LookupOutputs, lookupTable: null);

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Evaluate_RootLookupWithoutParent_ReturnsNoRecommendation()
    {
        // Arrange - a lookup with no parent has no seek to pair with.
        var lookup = new PlanNode
        {
            Operator = KeyLookupOperator,
            TableName = OrdersTable,
            RelativeCost = MediumCost,
            OutputColumns = { "total" }
        };
        var plan = new ExecutionPlan
        {
            Dialect = PlanDialect.SqlServer,
            EstimatedTotalCost = TotalCost,
            Nodes = new List<PlanNode> { lookup }
        };

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Evaluate_PlanWithoutLookupOperator_ReturnsNoRecommendation()
    {
        // Arrange - a seek that is expensive but has no lookup after it.
        var plan = BuildPlan(MediumCost, SeekOperator, SeekPredicates, LookupOutputs);

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    /// <summary>
    /// Builds a Nested Loops join whose children are an index seek on <c>orders(customer_id)</c>
    /// and a single operator (the lookup under test) on the same table.
    /// </summary>
    private static ExecutionPlan BuildPlan(
        double lookupCost,
        string lookupOperator,
        string[] seekPredicates,
        string[] lookupOutputs,
        string? lookupTable = OrdersTable)
    {
        var join = new PlanNode
        {
            Operator = NestedLoopsOperator,
            RelativeCost = 0.0
        };
        var seek = new PlanNode
        {
            Operator = SeekOperator,
            TableName = OrdersTable,
            IndexName = SeekIndexName,
            RelativeCost = SeekCost,
            PredicateColumns = seekPredicates.ToList()
        };
        var lookup = new PlanNode
        {
            Operator = lookupOperator,
            TableName = lookupTable,
            RelativeCost = lookupCost,
            OutputColumns = lookupOutputs.ToList()
        };
        seek.Parent = join;
        lookup.Parent = join;

        return new ExecutionPlan
        {
            Dialect = PlanDialect.SqlServer,
            EstimatedTotalCost = TotalCost,
            Nodes = new List<PlanNode> { join, seek, lookup }
        };
    }
}
