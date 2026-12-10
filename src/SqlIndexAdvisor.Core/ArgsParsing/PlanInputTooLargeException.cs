using System;
using System.IO;

namespace SqlIndexAdvisor.Core.ArgsParsing;

/// <summary>
/// Thrown when a plan file or stdin stream exceeds the maximum accepted input size.
/// The reader stops as soon as the limit is crossed, so the rest of the input is not consumed.
/// </summary>
public sealed class PlanInputTooLargeException : IOException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PlanInputTooLargeException"/> class.
    /// </summary>
    /// <param name="message">The message that describes the size limit that was exceeded.</param>
    public PlanInputTooLargeException(string message) : base(message) { }
}
