using SqlIndexAdvisor.Core.Model;

namespace SqlIndexAdvisor.Tests;

/// <summary>
/// Unit tests for the <see cref="RecommendationExtensions"/> markdown rendering helpers,
/// covering <c>GetSeverityBadge</c> and <c>ToMarkdownRow</c>.
/// </summary>
public class RecommendationExtensionsTests
{
    private static IndexRecommendation CreateRecommendation(Confidence confidence, string table = "dbo.orders") => new()
    {
        Table = table,
        KeyColumns = new List<string> { "customer_id" },
        Confidence = confidence
    };

    /// <summary>
    /// Verifies that <c>GetSeverityBadge</c> maps each <see cref="Confidence"/> value to its matching badge.
    /// </summary>
    [Theory]
    [InlineData(Confidence.High, "🔴 High")]
    [InlineData(Confidence.Medium, "🟠 Medium")]
    [InlineData(Confidence.Low, "🟢 Low")]
    public void GetSeverityBadge_MapsConfidenceToBadge(Confidence confidence, string expected)
    {
        // Act
        var badge = CreateRecommendation(confidence).GetSeverityBadge();

        // Assert
        Assert.Equal(expected, badge);
    }

    /// <summary>
    /// Verifies that <c>GetSeverityBadge</c> throws for a <see cref="Confidence"/> value outside the enum
    /// instead of silently returning a default badge.
    /// </summary>
    [Fact]
    public void GetSeverityBadge_WithUndefinedConfidence_Throws()
    {
        // Arrange
        var recommendation = CreateRecommendation((Confidence)99);

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => recommendation.GetSeverityBadge());
    }

    /// <summary>
    /// Verifies that <c>ToMarkdownRow</c> places the badge matching the recommendation's confidence in the first column.
    /// </summary>
    [Theory]
    [InlineData(Confidence.High, "| 🔴 High |")]
    [InlineData(Confidence.Medium, "| 🟠 Medium |")]
    [InlineData(Confidence.Low, "| 🟢 Low |")]
    public void ToMarkdownRow_UsesBadgeForConfidence(Confidence confidence, string expectedPrefix)
    {
        // Act
        var row = CreateRecommendation(confidence).ToMarkdownRow();

        // Assert
        Assert.StartsWith(expectedPrefix, row);
    }

    /// <summary>
    /// Verifies that <c>ToMarkdownRow</c> escapes pipe characters in the table name so they do not
    /// break the markdown table, and that the row keeps exactly three cells.
    /// </summary>
    [Fact]
    public void ToMarkdownRow_EscapesPipeInTableName()
    {
        // Arrange
        var recommendation = CreateRecommendation(Confidence.High, table: "dbo.or|ders");

        // Act
        var row = recommendation.ToMarkdownRow();

        // Assert
        Assert.Contains(@"ON dbo.or\|ders (customer_id);", row);

        // Unescaped pipes: leading, two cell separators, trailing.
        var unescapedPipes = row.Replace(@"\|", string.Empty).Count(c => c == '|');
        Assert.Equal(4, unescapedPipes);
    }
}
