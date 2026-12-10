using System.Runtime.CompilerServices;
using SqlIndexAdvisor.Core.Engine;
using SqlIndexAdvisor.Core.Parsing;
using SqlIndexAdvisor.Core.Model;
using SqlIndexAdvisor.Core.Rules;
using Xunit;

namespace SqlIndexAdvisor.Tests;

/// <summary>
/// Tests for <see cref="MissingJoinIndexRule"/>, which flags a scan on the inner side of a join when the scan
/// reads join predicate columns. Plans are built by hand so the parent/child shape is explicit.
/// </summary>
public class MissingJoinIndexRuleTests
{
    private const string PgNestedLoop = "Nested Loop";
    private const string PgHashJoin = "Hash Join";
    private const string PgHash = "Hash";
    private const string PgSeqScan = "Seq Scan";
    private const string SqlNestedLoops = "Nested Loops";
    private const string SqlClusteredIndexScan = "Clustered Index Scan";
    private const string SortOperator = "Sort";

    private const string CustomersTable = "customers";
    private const string CountryColumn = "country";
    private const string CustomerIdColumn = "customer_id";
    private const string NameColumn = "name";

    private const double TotalCost = 100.0;
    private const double ScanCost = 60.0;
    private const double JoinCost = 80.0;
    private const double ScanCardinality = 100_000;
    private const double ScanOutputRows = 10_000;

    private readonly MissingJoinIndexRule _rule = new();

    [Fact]
    public void Evaluate_PostgresNestedLoopOverSeqScan_ReturnsJoinRecommendation()
    {
        // Arrange
        var join = CreateNode(PgNestedLoop, parent: null, cost: JoinCost);
        var scan = CreateScan(PgSeqScan, join);
        var plan = CreatePlan(join, scan);

        // Act
        var recommendation = Assert.Single(_rule.Evaluate(plan));

        // Assert
        AssertJoinRecommendation(recommendation, PgNestedLoop);
    }

    [Fact]
    public void Evaluate_PostgresHashJoinOverHashAndSeqScan_ReturnsJoinRecommendation()
    {
        // Arrange: Hash Join -> Hash -> Seq Scan, the shape Postgres emits for a hash join's build side.
        var join = CreateNode(PgHashJoin, parent: null, cost: JoinCost);
        var hash = CreateNode(PgHash, join, cost: JoinCost);
        var scan = CreateScan(PgSeqScan, hash);
        var plan = CreatePlan(join, hash, scan);

        // Act
        var recommendation = Assert.Single(_rule.Evaluate(plan));

        // Assert
        AssertJoinRecommendation(recommendation, PgHashJoin);
    }

    [Fact]
    public void Evaluate_PostgresHashNodeNotUnderHashJoin_ReturnsNoRecommendation()
    {
        // Arrange: a Hash node whose parent is not a join gives the scan no join above it.
        var sort = CreateNode(SortOperator, parent: null, cost: JoinCost);
        var hash = CreateNode(PgHash, sort, cost: JoinCost);
        var scan = CreateScan(PgSeqScan, hash);
        var plan = CreatePlan(sort, hash, scan);

        // Act
        var recommendations = _rule.Evaluate(plan);

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Evaluate_SqlServerNestedLoopsOverClusteredIndexScan_ReturnsJoinRecommendation()
    {
        // Arrange
        var join = CreateNode(SqlNestedLoops, parent: null, cost: JoinCost);
        var scan = CreateScan(SqlClusteredIndexScan, join);
        var plan = CreatePlan(join, scan);

        // Act
        var recommendation = Assert.Single(_rule.Evaluate(plan));

        // Assert
        AssertJoinRecommendation(recommendation, SqlNestedLoops);
    }

    [Fact]
    public void Evaluate_ScanUnderNonJoinParent_ReturnsNoRecommendation()
    {
        // Arrange
        var sort = CreateNode(SortOperator, parent: null, cost: JoinCost);
        var scan = CreateScan(PgSeqScan, sort);
        var plan = CreatePlan(sort, scan);

        // Act
        var recommendations = _rule.Evaluate(plan);

        // Assert
        Assert.Empty(recommendations);
    }

    [Fact]
    public void Analyze_PostgresHashJoinFixture_ProducesJoinRecommendationForCustomers()
    {
        // Arrange
        var planJson = LoadPostgresFixture("03_hash_join_without_index.json");
        var plan = new PlanParserFactory().Parse(planJson).Single();

        // Act
        var recommendations = new RecommendationEngine().Analyze(plan);

        // Assert
        // PredicateColumnScanner quotes Postgres identifiers, so the key column keeps its quotes.
        var customers = recommendations.Single(rec => rec.Table == CustomersTable);
        Assert.Equal(new[] { $"\"{CountryColumn}\"" }, customers.KeyColumns);
        Assert.Contains(
            customers.Reasons,
            reason => reason.Contains("is part of a Hash Join join", StringComparison.Ordinal));
    }

    private static string LoadPostgresFixture(string fileName, [CallerFilePath] string callerFilePath = "")
    {
        var testsDir = Path.GetDirectoryName(callerFilePath)!;
        return File.ReadAllText(Path.Combine(testsDir, "Fixtures", "PostgreSQL", fileName));
    }

    private static void AssertJoinRecommendation(IndexRecommendation recommendation, string joinOperator)
    {
        Assert.Equal(CustomersTable, recommendation.Table);
        Assert.Equal(new[] { CountryColumn }, recommendation.KeyColumns);
        Assert.Equal(new[] { CustomerIdColumn, NameColumn }, recommendation.IncludeColumns);
        Assert.Contains(
            recommendation.Reasons,
            reason => reason.Contains($"is part of a {joinOperator} join", StringComparison.Ordinal));
    }

    private static PlanNode CreateNode(string operatorName, PlanNode? parent, double cost) =>
        new()
        {
            Operator = operatorName,
            RelativeCost = cost / TotalCost,
            Parent = parent
        };

    private static PlanNode CreateScan(string operatorName, PlanNode parent) =>
        new()
        {
            Operator = operatorName,
            TableName = CustomersTable,
            TableCardinality = ScanCardinality,
            EstimatedRows = ScanOutputRows,
            RelativeCost = ScanCost / TotalCost,
            PredicateColumns = { CountryColumn },
            OutputColumns = { CustomerIdColumn, NameColumn, CountryColumn },
            Parent = parent
        };

    private static ExecutionPlan CreatePlan(params PlanNode[] nodes) =>
        new()
        {
            Dialect = PlanDialect.Postgres,
            EstimatedTotalCost = TotalCost,
            Nodes = nodes.ToList()
        };
}
