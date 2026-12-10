using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using SqlIndexAdvisor.Core.Model;

namespace SqlIndexAdvisor.Core.Reporting;

/// <summary>
/// Provides rendering capabilities for execution plans and index recommendations into various output formats.
/// </summary>
public static class ReportRenderer
{
    /// <summary>
    /// JSON serialization options configured for human‑readable output with proper indentation.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// Renders an execution plan and its index recommendations as a human‑readable text report.
    /// </summary>
    /// <param name="plan">The execution plan containing dialect and cost information.</param>
    /// <param name="recs">The list of index recommendations to include in the report.</param>
    /// <returns>A formatted text report string.</returns>
    /// <exception cref="ArgumentNullException">Thrown when plan or recs is null.</exception>
    public static string RenderText(ExecutionPlan plan, IReadOnlyList<IndexRecommendation> recs)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(recs);

        var sb = new StringBuilder();
        sb.AppendLine($"Dialect : {plan.Dialect}");
        sb.AppendLine($"Statement cost: {plan.EstimatedTotalCost.ToString("0.###", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"Operators : {plan.Nodes.Count}");
        sb.AppendLine();

        if (recs.Count == 0)
        {
            sb.AppendLine("No index recommendations. The plan looks fine or lacks the detail needed to suggest one.");
            return sb.ToString();
        }

        sb.AppendLine($"{recs.Count} recommendation(s):");
        sb.AppendLine();
        var i = 1;
        foreach (var r in recs)
        {
            sb.AppendLine($"[{i}] {r.Confidence} confidence | ~{r.EstimatedImpactPercent.ToString("0.#", CultureInfo.InvariantCulture)}% estimated impact");
            sb.AppendLine($" {r.ToCreateStatement(plan.Dialect)}");
            foreach (var reason in r.Reasons)
            {
                sb.AppendLine($" - {reason}");
            }
            sb.AppendLine();
            i++;
        }

        sb.AppendLine("Impact figures are rough heuristics, not measured gains. Validate before applying.");
        return sb.ToString();
    }

    /// <summary>
    /// Renders an execution plan and its index recommendations as a JSON string.
    /// The JSON includes schema version, dialect, statement cost, operator count,
    /// and a list of recommendations with rule IDs, table, key columns, include columns,
    /// estimated impact, confidence, rationale, the generated CREATE statement, and DDL.
    /// </summary>
    /// <param name="plan">The execution plan containing dialect and cost information.</param>
    /// <param name="recs">The list of index recommendations to include in the report.</param>
    /// <param name="schemaVersion">The schema version to include in the output.</param>
    /// <returns>A JSON‑formatted report string.</returns>
    /// <exception cref="ArgumentNullException">Thrown when plan, recs, or schemaVersion is null.</exception>
    public static string RenderJson(ExecutionPlan plan, IReadOnlyList<IndexRecommendation> recs, string schemaVersion = "1.0")
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(recs);
        ArgumentNullException.ThrowIfNull(schemaVersion);

        var payload = new
        {
            schemaVersion = schemaVersion,
            dialect = plan.Dialect.ToString(),
            estimatedTotalCost = plan.EstimatedTotalCost,
            operatorCount = plan.Nodes.Count,
            recommendations = recs.Select((r, index) => new
            {
                id = $"rec-{index + 1}",
                table = r.Table,
                keyColumns = r.KeyColumns,
                includeColumns = r.IncludeColumns,
                estimatedImpactPercent = r.EstimatedImpactPercent,
                confidence = r.Confidence.ToString(),
                reasons = r.Reasons,
                createStatement = r.ToCreateStatement(plan.Dialect),
                ddl = DdlRenderer.RenderCreateIndex(r, plan.Dialect),
                originatingRule = r.Rule
            })
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }
}