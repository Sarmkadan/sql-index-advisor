namespace SqlIndexAdvisor.Core.Parsing;

internal static class PlanInputConstants
{
    /// <summary>
    /// Largest accepted plan input in bytes (10 MiB). Applies to plan files by their on-disk size
    /// and to stdin by its UTF-8 size, so every dialect shares one bound on memory use.
    /// </summary>
    public const long MaxInputSizeBytes = 10 * 1024 * 1024;
}
