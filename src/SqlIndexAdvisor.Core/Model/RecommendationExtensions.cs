using System;
using SqlIndexAdvisor.Core.Model;

namespace SqlIndexAdvisor.Core.Model
{
    /// <summary>
    /// Extension methods for <see cref="IndexRecommendation"/>.
    /// </summary>
    public static class RecommendationExtensions
    {
        /// <summary>
        /// Returns a concise, one‑line summary of the recommendation.
        /// </summary>
        /// <remarks>
        /// The implementation uses the suggested index name and the CREATE statement
        /// (defaulting to the SQL Server dialect). Adjust as needed for other dialects.
        /// </remarks>
        /// <returns>A one-line summary string.</returns>
        public static string ToOneLineSummary(this IndexRecommendation recommendation)
        {
            if (recommendation == null) throw new ArgumentNullException(nameof(recommendation));

            // Use the suggested name and a CREATE statement as a simple one‑line summary.
            // The dialect can be changed later if required.
            var createStatement = recommendation.ToCreateStatement(PlanDialect.SqlServer);
            return $"{recommendation.SuggestedName()}: {createStatement}";
        }

        /// <summary>
        /// Returns a markdown table row representing the recommendation.
        /// Columns: severity badge, index name, CREATE statement (escaped for markdown).
        /// </summary>
        /// <param name="recommendation">The recommendation to render.</param>
        /// <param name="dialect">The SQL dialect to use for the CREATE statement. Defaults to SQL Server.</param>
        public static string ToMarkdownRow(this IndexRecommendation recommendation, PlanDialect dialect = PlanDialect.SqlServer)
        {
            if (recommendation == null) throw new ArgumentNullException(nameof(recommendation));

            var badge = recommendation.GetSeverityBadge();
            var name = recommendation.SuggestedName();
            var statement = recommendation.ToCreateStatement(dialect)
                                          .Replace("\n", " ")
                                          .Replace("\r", string.Empty)
                                          .Replace("|", "\\|"); // escape markdown pipe

            // Render as a markdown table row.
            return $"| {badge} | {name} | `{statement}` |";
        }

        /// <summary>
        /// Returns a markdown badge for the recommendation's <see cref="IndexRecommendation.Confidence"/>:
        /// "🔴 High", "🟠 Medium" or "🟢 Low".
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <c>Confidence</c> holds a value outside the <see cref="Confidence"/> enum.</exception>
        public static string GetSeverityBadge(this IndexRecommendation recommendation)
        {
            if (recommendation == null) throw new ArgumentNullException(nameof(recommendation));

            return recommendation.Confidence switch
            {
                Confidence.High   => "🔴 High",
                Confidence.Medium => "🟠 Medium",
                Confidence.Low    => "🟢 Low",
                _ => throw new ArgumentOutOfRangeException(nameof(recommendation), recommendation.Confidence, "Unknown confidence level.")
            };
        }

        /// <summary>
        /// Returns a case-insensitive grouping key for the recommendation: the bare table name
        /// (schema stripped) followed by the key columns, e.g. <c>orders(customer_id,order_date)</c>.
        /// Recommendations with the same key target the same index shape and can be grouped together.
        /// </summary>
        /// <returns>A grouping key string. Does not modify the recommendation.</returns>
        public static string ToGroupKey(this IndexRecommendation recommendation)
        {
            if (recommendation == null) throw new ArgumentNullException(nameof(recommendation));

            var bare = recommendation.Table.Split('.').Last().ToLowerInvariant();
            var keys = string.Join(",", recommendation.KeyColumns.Select(c => c.ToLowerInvariant()));
            return $"{bare}({keys})";
        }

    }
}
