using System;
using System.Collections.Generic;
using System.Globalization;
using SqlIndexAdvisor.Core.Model;
using SqlIndexAdvisor.Core.Reporting;
using SqlIndexAdvisor.Core.Rules;
using Xunit;

namespace SqlIndexAdvisor.Tests;

/// <summary>
/// Regression tests that verify report output and rule reason text use invariant number formatting.
/// Under a comma-decimal culture such as <c>de-DE</c>, decimal values must still be written with <c>.</c>.
/// </summary>
public class ReportCultureTests
{
    private const string GermanCultureName = "de-DE";
    private const double StatementCost = 4.5;
    private const double ImpactPercent = 82.5;

    /// <summary>
    /// Tests that the HTML report writes the statement cost and impact with <c>.</c> as the decimal separator under <c>de-DE</c>.
    /// </summary>
    [Fact]
    public void RenderHtml_UnderGermanCulture_UsesDotDecimalSeparator()
    {
        var plan = BuildPlan();
        var recs = new List<IndexRecommendation> { BuildRecommendation(ImpactPercent) };

        var html = WithCulture(GermanCultureName, () => HtmlReportRenderer.RenderHtml(plan, recs));

        Assert.Contains("<strong>Statement cost:</strong> 4.5</p>", html);
        Assert.Contains("<td>82.5%</td>", html);
        Assert.DoesNotContain("4,5", html);
        Assert.DoesNotContain("82,5", html);
    }

    /// <summary>
    /// Tests that the text report writes the statement cost and impact with <c>.</c> as the decimal separator under <c>de-DE</c>.
    /// </summary>
    [Fact]
    public void RenderText_UnderGermanCulture_UsesDotDecimalSeparator()
    {
        var plan = BuildPlan();
        var recs = new List<IndexRecommendation> { BuildRecommendation(ImpactPercent) };

        var text = WithCulture(GermanCultureName, () => ReportRenderer.RenderText(plan, recs));

        Assert.Contains("Statement cost: 4.5", text);
        Assert.Contains("~82.5% estimated impact", text);
        Assert.DoesNotContain("4,5", text);
        Assert.DoesNotContain("82,5", text);
    }

    /// <summary>
    /// Tests that the Markdown report writes the statement cost and impact with <c>.</c> as the decimal separator under <c>de-DE</c>.
    /// </summary>
    [Fact]
    public void RenderMarkdown_UnderGermanCulture_UsesDotDecimalSeparator()
    {
        var plan = BuildPlan();
        var recs = new List<IndexRecommendation> { BuildRecommendation(ImpactPercent) };

        var markdown = WithCulture(GermanCultureName, () => MarkdownReportRenderer.RenderMarkdown(plan, recs));

        Assert.Contains("4.5", markdown);
        Assert.Contains("| 82.5 |", markdown);
        Assert.DoesNotContain("4,5", markdown);
        Assert.DoesNotContain("82,5", markdown);
    }

    /// <summary>
    /// Tests that the reason text built by <see cref="EngineHintRule"/> carries the impact with <c>.</c> as the decimal separator under <c>de-DE</c>,
    /// and that the text report shows that reason unchanged.
    /// </summary>
    [Fact]
    public void EngineHintReason_UnderGermanCulture_UsesDotDecimalSeparator()
    {
        var plan = BuildPlan();
        plan.EngineMissingIndexes.Add(new EngineMissingIndex
        {
            Table = "dbo.Orders",
            ImpactPercent = ImpactPercent,
            EqualityColumns = new List<string> { "CustomerId" }
        });

        var recs = WithCulture(GermanCultureName, () => new EngineHintRule().Evaluate(plan));
        var rec = Assert.Single(recs);
        var reason = Assert.Single(rec.Reasons);

        Assert.Equal("Optimizer reported a missing index with 82.5% estimated impact.", reason);

        var text = WithCulture(GermanCultureName, () => ReportRenderer.RenderText(plan, new List<IndexRecommendation> { rec }));
        Assert.Contains(reason, text);
    }

    /// <summary>
    /// Builds a SQL Server plan with a fractional statement cost.
    /// </summary>
    /// <returns>An execution plan with one operator and cost <see cref="StatementCost"/>.</returns>
    private static ExecutionPlan BuildPlan() => new()
    {
        Dialect = PlanDialect.SqlServer,
        EstimatedTotalCost = StatementCost,
        Nodes = { new PlanNode { Operator = "Clustered Index Scan", TableName = "dbo.Orders" } }
    };

    /// <summary>
    /// Builds a create-index recommendation with a fractional impact.
    /// </summary>
    /// <param name="impactPercent">The estimated impact to assign.</param>
    /// <returns>A recommendation on <c>dbo.Orders</c> keyed on <c>CustomerId</c>.</returns>
    private static IndexRecommendation BuildRecommendation(double impactPercent) => new()
    {
        Table = "dbo.Orders",
        KeyColumns = new List<string> { "CustomerId" },
        IncludeColumns = new List<string>(),
        EstimatedImpactPercent = impactPercent,
        Confidence = Confidence.High,
        Reasons = new List<string> { "Test reason." }
    };

    /// <summary>
    /// Runs <paramref name="action"/> with the given current culture and restores the previous culture afterwards.
    /// </summary>
    /// <typeparam name="T">The result type of the action.</typeparam>
    /// <param name="cultureName">The culture to apply, such as <c>de-DE</c>.</param>
    /// <param name="action">The work to run under the culture.</param>
    /// <returns>The value returned by <paramref name="action"/>.</returns>
    private static T WithCulture<T>(string cultureName, Func<T> action)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(cultureName);
        try
        {
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
