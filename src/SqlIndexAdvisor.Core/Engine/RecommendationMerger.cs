using SqlIndexAdvisor.Core.Model;

namespace SqlIndexAdvisor.Core.Engine;

/// <summary>
/// Provides operations for consolidating compatible index recommendations and suppressing indexes
/// whose key columns require schema fixes for implicit conversions.
/// </summary>
public static class RecommendationMerger
{
    /// <summary>
    /// Merges recommendations for the same table when one key-column sequence is a prefix of another,
    /// combining their included columns and reasons. Optimizer-native recommendations take precedence
    /// over heuristic recommendations, and indexes affected by implicit conversions are omitted.
    /// </summary>
    /// <param name="recommendations">The index and schema-fix recommendations to consolidate.</param>
    /// <returns>A new list containing the consolidated recommendations.</returns>
    public static List<IndexRecommendation> Merge(List<IndexRecommendation> recommendations)
    {
        ArgumentNullException.ThrowIfNull(recommendations);

        // First, collect the columns that have implicit conversions from SchemaFix recommendations, per table
        var implicitConversionColumns = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var rec in recommendations)
        {
            if (rec.Kind == RecommendationKind.SchemaFix)
            {
                if (!implicitConversionColumns.TryGetValue(rec.Table, out var columns))
                {
                    columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    implicitConversionColumns[rec.Table] = columns;
                }

                foreach (var column in rec.KeyColumns)
                {
                    columns.Add(column);
                }
            }
        }

        // Filter out index recommendations that include columns with implicit conversions on their own table
        var filteredRecommendations = recommendations
            .Where(rec => rec.Kind == RecommendationKind.SchemaFix ||
                          !IsAffectedByImplicitConversion(rec, implicitConversionColumns))
            .ToList();

        var kept = new List<IndexRecommendation>();

        foreach (var candidate in filteredRecommendations)
        {
            var dupIndex = FindMatchingIndex(kept, candidate);

            if (dupIndex < 0)
            {
                kept.Add(candidate);
                continue;
            }

            var existing = kept[dupIndex];
            kept[dupIndex] = MergeRecommendations(existing, candidate);
        }

        return kept;
    }

    /// <summary>
    /// Merges two recommendations for the same table into a single recommendation.
    /// When both an optimizer-native hint (EngineHintRule) and a heuristic rule fire for the same table,
    /// the optimizer hint is preferred as it has real Impact % from the query optimizer.
    /// </summary>
    /// <param name="existing">The existing recommendation.</param>
    /// <param name="candidate">The new recommendation to merge.</param>
    /// <returns>A merged recommendation.</returns>
    private static IndexRecommendation MergeRecommendations(IndexRecommendation existing, IndexRecommendation candidate)
    {
        // Keep the one with more key columns (wider covers the narrower).
        var winner = candidate.KeyColumns.Count >= existing.KeyColumns.Count ? candidate : existing;
        var loser = ReferenceEquals(winner, candidate) ? existing : candidate;

        var reasons = winner.Reasons
            .Concat(loser.Reasons)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Prefer optimizer-native hints (EngineHintRule) over heuristic rules
        // If either recommendation is from EngineHintRule, prefer it
        var isWinnerOptimizer = IsOptimizerNativeHint(winner);
        var isLoserOptimizer = IsOptimizerNativeHint(loser);

        if (isWinnerOptimizer && !isLoserOptimizer)
        {
            // Winner is optimizer, loser is heuristic - keep winner as-is
        }
        else if (!isWinnerOptimizer && isLoserOptimizer)
        {
            // Loser is optimizer, winner is heuristic - swap them
            (winner, loser) = (loser, winner);
        }
        else if (isWinnerOptimizer && isLoserOptimizer)
        {
            // Both are optimizer hints - keep the one with higher impact
            if (winner.EstimatedImpactPercent < loser.EstimatedImpactPercent)
            {
                (winner, loser) = (loser, winner);
            }
        }
        else
        {
            // Neither is optimizer-native, both are heuristic - merge as before
        }

        // Mark heuristic impact estimates distinctly in reasons when the winner is heuristic
        if (!IsOptimizerNativeHint(winner) && !isLoserOptimizer)
        {
            reasons.Add("Impact estimate is heuristic, not optimizer-reported.");
        }

        // Includes are computed after the swap so the final key set is the one being kept. Key columns of the
        // loser that the winner does not have (the wider side when an optimizer hint was narrower) become includes.
        var includes = winner.IncludeColumns
            .Concat(loser.IncludeColumns)
            .Concat(loser.KeyColumns)
            .Where(c => !winner.KeyColumns.Contains(c, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Use the winner's impact (which may have been swapped to be the optimizer hint)
        var impact = winner.EstimatedImpactPercent;

        return new IndexRecommendation
        {
            Table = winner.Table,
            KeyColumns = winner.KeyColumns,
            IncludeColumns = includes,
            EstimatedImpactPercent = impact,
            SourceNodeCost = winner.SourceNodeCost,
            Confidence = (Confidence)Math.Max((int)winner.Confidence, (int)loser.Confidence),
            Rule = winner.Rule ?? loser.Rule,
            Kind = winner.Kind,
            ExistingIndexName = winner.ExistingIndexName ?? loser.ExistingIndexName,
            Reasons = reasons
        };
    }

    /// <summary>
    /// Determines whether a recommendation's key columns include a column that has an implicit conversion
    /// on the same table.
    /// </summary>
    /// <param name="recommendation">The recommendation to check.</param>
    /// <param name="implicitConversionColumns">Implicit-conversion columns keyed by table name (case-insensitive).</param>
    /// <returns>True if any key column is flagged for its own table; otherwise false.</returns>
    private static bool IsAffectedByImplicitConversion(
        IndexRecommendation recommendation,
        Dictionary<string, HashSet<string>> implicitConversionColumns)
    {
        if (!implicitConversionColumns.TryGetValue(recommendation.Table, out var flagged))
        {
            return false;
        }

        return recommendation.KeyColumns.Any(col => flagged.Contains(col));
    }

    /// <summary>
    /// Determines if a recommendation comes from an optimizer-native source (EngineHintRule).
    /// These recommendations have real impact percentages from the query optimizer itself.
    /// </summary>
    /// <param name="recommendation">The recommendation to check.</param>
    /// <returns>True if the recommendation is from an optimizer-native source; otherwise false.</returns>
    private static bool IsOptimizerNativeHint(IndexRecommendation recommendation)
    {
        return string.Equals(recommendation.Rule, "engine-hint", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Finds an existing recommendation that matches the candidate (either same or prefix relationship).
    /// </summary>
    /// <param name="existingRecommendations">List of already processed recommendations.</param>
    /// <param name="candidate">The recommendation to find a match for.</param>
    /// <returns>Index of matching recommendation, or -1 if no match found.</returns>
    private static int FindMatchingIndex(List<IndexRecommendation> existingRecommendations, IndexRecommendation candidate)
    {
        for (var i = 0; i < existingRecommendations.Count; i++)
        {
            var existing = existingRecommendations[i];
            if (IsSameOrPrefix(existing, candidate))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// Determines if two index recommendations target the same table with key columns where one is a prefix of the other.
    /// </summary>
    /// <param name="a">First recommendation.</param>
    /// <param name="b">Second recommendation.</param>
    /// <returns>True if recommendations are the same or one is a prefix of the other; otherwise false.</returns>
    private static bool IsSameOrPrefix(IndexRecommendation a, IndexRecommendation b)
    {
        if (!string.Equals(a.Table, b.Table, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var min = Math.Min(a.KeyColumns.Count, b.KeyColumns.Count);
        if (min == 0)
        {
            return false;
        }

        // Check if all columns in the shorter list match the prefix of the longer list
        for (var i = 0; i < min; i++)
        {
            if (!string.Equals(a.KeyColumns[i], b.KeyColumns[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}
