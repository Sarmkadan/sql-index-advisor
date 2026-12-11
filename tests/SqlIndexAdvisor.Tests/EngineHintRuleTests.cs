using SqlIndexAdvisor.Core.Model;
using SqlIndexAdvisor.Core.Rules;
using Xunit;

namespace SqlIndexAdvisor.Tests;

/// <summary>
/// Tests for <see cref="EngineHintRule"/>, which converts the optimizer's own missing-index hints
/// (<see cref="ExecutionPlan.EngineMissingIndexes"/>) into recommendations with key columns ordered
/// equality-first, then inequality, and INCLUDE columns that do not repeat a key.
/// </summary>
public class EngineHintRuleTests
{
    private const string RuleName = "engine-hint";
    private const string OrdersTable = "orders";
    private const string CustomerIdColumn = "customer_id";
    private const string StatusColumn = "status";
    private const string TotalColumn = "total";
    private const string IdColumn = "id";
    private const double ImpactPercent = 42.5;

    private readonly EngineHintRule _rule = new();

    [Fact]
    public void Name_ReturnsEngineHintRuleName()
    {
        // The merger's IsOptimizerNativeHint matches this exact string, so it must not change.
        Assert.Equal(RuleName, _rule.Name);
    }

    [Fact]
    public void Evaluate_EqualityAndInequalityHint_OrdersKeysEqualityFirstAndKeepsImpact()
    {
        // Arrange
        var plan = PlanWith(new EngineMissingIndex
        {
            Table = OrdersTable,
            ImpactPercent = ImpactPercent,
            EqualityColumns = { CustomerIdColumn, StatusColumn },
            InequalityColumns = { TotalColumn },
            IncludeColumns = { IdColumn }
        });

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        var recommendation = Assert.Single(recommendations);
        Assert.Equal(OrdersTable, recommendation.Table);
        Assert.Equal(new[] { CustomerIdColumn, StatusColumn, TotalColumn }, recommendation.KeyColumns);
        Assert.Equal(new[] { IdColumn }, recommendation.IncludeColumns);
        Assert.Equal(ImpactPercent, recommendation.EstimatedImpactPercent);
        Assert.Equal(ImpactPercent / 100.0, recommendation.SourceNodeCost);
        Assert.Equal(Confidence.High, recommendation.Confidence);
        Assert.Equal(RuleName, recommendation.Rule);
        Assert.Equal(
            "Optimizer reported a missing index with 42.5% estimated impact.",
            Assert.Single(recommendation.Reasons));
    }

    [Fact]
    public void Evaluate_InequalityColumnAlreadyEquality_IsNotDuplicatedInKeys()
    {
        // Arrange
        var plan = PlanWith(new EngineMissingIndex
        {
            Table = OrdersTable,
            ImpactPercent = ImpactPercent,
            EqualityColumns = { CustomerIdColumn },
            InequalityColumns = { CustomerIdColumn, TotalColumn }
        });

        // Act
        var recommendation = Assert.Single(_rule.Evaluate(plan));

        // Assert
        Assert.Equal(new[] { CustomerIdColumn, TotalColumn }, recommendation.KeyColumns);
    }

    [Fact]
    public void Evaluate_IncludeColumnsOverlappingKeys_AreRemovedFromIncludes()
    {
        // Arrange
        var plan = PlanWith(new EngineMissingIndex
        {
            Table = OrdersTable,
            ImpactPercent = ImpactPercent,
            EqualityColumns = { CustomerIdColumn },
            InequalityColumns = { TotalColumn },
            IncludeColumns = { TotalColumn, IdColumn, CustomerIdColumn }
        });

        // Act
        var recommendation = Assert.Single(_rule.Evaluate(plan));

        // Assert
        Assert.Equal(new[] { CustomerIdColumn, TotalColumn }, recommendation.KeyColumns);
        Assert.Equal(new[] { IdColumn }, recommendation.IncludeColumns);
    }

    [Fact]
    public void Evaluate_HintWithOnlyIncludeColumns_ReturnsNoRecommendation()
    {
        // Arrange - without any key columns there is no index to recommend.
        var plan = PlanWith(new EngineMissingIndex
        {
            Table = OrdersTable,
            ImpactPercent = ImpactPercent,
            IncludeColumns = { IdColumn, TotalColumn }
        });

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Evaluate_EmptyHintList_ReturnsNoRecommendation()
    {
        // Arrange
        var plan = PlanWith();

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Evaluate_ZeroImpactHint_StillEmitsRecommendationWithZeroImpact()
    {
        // Arrange - the optimizer reported the hint with no estimated benefit. The rule keeps it as-is
        // (High confidence, 0% impact) rather than filtering it out.
        var plan = PlanWith(new EngineMissingIndex
        {
            Table = OrdersTable,
            ImpactPercent = 0.0,
            EqualityColumns = { CustomerIdColumn }
        });

        // Act
        var recommendation = Assert.Single(_rule.Evaluate(plan));

        // Assert
        Assert.Equal(new[] { CustomerIdColumn }, recommendation.KeyColumns);
        Assert.Equal(0.0, recommendation.EstimatedImpactPercent);
        Assert.Equal(0.0, recommendation.SourceNodeCost);
        Assert.Equal(Confidence.High, recommendation.Confidence);
    }

    [Theory]
    [InlineData(42.0, "Optimizer reported a missing index with 42% estimated impact.")]
    [InlineData(42.5, "Optimizer reported a missing index with 42.5% estimated impact.")]
    [InlineData(0.0, "Optimizer reported a missing index with 0% estimated impact.")]
    public void Evaluate_ImpactReason_FormatsWholeAndFractionalImpact(double impact, string expectedReason)
    {
        // Arrange
        var plan = PlanWith(new EngineMissingIndex
        {
            Table = OrdersTable,
            ImpactPercent = impact,
            EqualityColumns = { CustomerIdColumn }
        });

        // Act
        var recommendation = Assert.Single(_rule.Evaluate(plan));

        // Assert
        Assert.Equal(expectedReason, Assert.Single(recommendation.Reasons));
    }

    [Fact]
    public void Evaluate_MultipleHints_ReturnsOneRecommendationPerHintInOrder()
    {
        // Arrange
        var plan = PlanWith(
            new EngineMissingIndex
            {
                Table = OrdersTable,
                ImpactPercent = 80.0,
                EqualityColumns = { CustomerIdColumn }
            },
            new EngineMissingIndex
            {
                Table = "customers",
                ImpactPercent = 12.0,
                InequalityColumns = { TotalColumn }
            });

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Equal(2, recommendations.Count);
        Assert.Equal(OrdersTable, recommendations[0].Table);
        Assert.Equal(80.0, recommendations[0].EstimatedImpactPercent);
        Assert.Equal("customers", recommendations[1].Table);
        Assert.Equal(new[] { TotalColumn }, recommendations[1].KeyColumns);
    }

    [Fact]
    public void Evaluate_PlanNodesWithoutEngineHints_ReturnsNoRecommendation()
    {
        // Arrange - the rule only reads EngineMissingIndexes and never visits operator nodes.
        var plan = new ExecutionPlan
        {
            Dialect = PlanDialect.SqlServer,
            EstimatedTotalCost = 100.0,
            Nodes = new List<PlanNode>
            {
                new()
                {
                    Operator = "Clustered Index Scan",
                    TableName = OrdersTable,
                    RelativeCost = 0.9,
                    PredicateColumns = { StatusColumn }
                }
            }
        };

        // Act
        var recommendations = _rule.Evaluate(plan).ToList();

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Evaluate_NullPlan_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _rule.Evaluate(null!));
    }

    private static ExecutionPlan PlanWith(params EngineMissingIndex[] hints) => new()
    {
        Dialect = PlanDialect.SqlServer,
        EstimatedTotalCost = 100.0,
        EngineMissingIndexes = hints.ToList()
    };
}
