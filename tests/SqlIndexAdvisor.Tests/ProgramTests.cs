using System;
using System.IO;
using System.Reflection;
using Xunit;

namespace SqlIndexAdvisor.Tests;

/// <summary>
/// Collection that runs without parallelization, because the CLI tests swap <see cref="Console"/> streams.
/// </summary>
[CollectionDefinition(CliExitCodeCollection.Name, DisableParallelization = true)]
public static class CliExitCodeCollection
{
    /// <summary>Name shared by the collection definition and <see cref="ProgramTests"/>.</summary>
    public const string Name = "CliExitCodes";
}

/// <summary>
/// Runs the CLI entry point in-process and checks the exit-code contract documented in README.md:
/// 0 success, 1 usage or I/O error or a tripped gate, 2 parse failure.
/// </summary>
[Collection(CliExitCodeCollection.Name)]
public sealed class ProgramTests : IDisposable
{
    private const string CliAssemblyName = "SqlIndexAdvisor.Cli";
    private const string SqlServerScanSample = "samples/sqlserver_orders_scan.sqlplan";
    private const string PostgresCleanSample = "samples/postgres_indexonly_clean.json";
    private const string MissingFile = "samples/does_not_exist.sqlplan";

    private readonly string _originalDirectory;
    private readonly MethodInfo _entryPoint;

    public ProgramTests()
    {
        // Plan paths must be relative to the current directory, and the samples are copied next to the test binaries.
        _originalDirectory = Environment.CurrentDirectory;
        Environment.CurrentDirectory = AppContext.BaseDirectory;

        _entryPoint = Assembly.Load(CliAssemblyName).EntryPoint
            ?? throw new InvalidOperationException($"{CliAssemblyName} has no entry point.");
    }

    public void Dispose() => Environment.CurrentDirectory = _originalDirectory;

    [Fact]
    public void Version_ReturnsZero()
    {
        var result = Run("--version");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("sql-index-advisor version", result.Stdout);
    }

    [Fact]
    public void Help_ReturnsZero()
    {
        Assert.Equal(0, Run("--help").ExitCode);
    }

    [Fact]
    public void NoArguments_ReturnsOne()
    {
        Assert.Equal(1, Run().ExitCode);
    }

    [Fact]
    public void MissingFile_ReturnsOne()
    {
        var result = Run(MissingFile);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("not found", result.Stderr);
    }

    [Fact]
    public void GarbageFile_ReturnsTwo()
    {
        var fileName = $"garbage-{Guid.NewGuid():N}.txt";
        var path = Path.Combine(AppContext.BaseDirectory, fileName);
        File.WriteAllText(path, "this is not a query plan");
        try
        {
            Assert.Equal(2, Run(fileName).ExitCode);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CleanPlan_WithFailOnFindings_ReturnsZero()
    {
        Assert.Equal(0, Run(PostgresCleanSample, "--fail-on-findings").ExitCode);
    }

    [Fact]
    public void PlanWithFindings_WithFailOnFindings_ReturnsOne()
    {
        Assert.Equal(1, Run(SqlServerScanSample, "--fail-on-findings").ExitCode);
    }

    // The sample's only recommendation is High confidence, so "low" and "high" both trip on it.
    // The clean plan has no recommendations, so neither gate trips.
    [Theory]
    [InlineData(SqlServerScanSample, "low", 1)]
    [InlineData(SqlServerScanSample, "high", 1)]
    [InlineData(PostgresCleanSample, "low", 0)]
    [InlineData(PostgresCleanSample, "high", 0)]
    public void FailOn_Severity_ReturnsExpectedExitCode(string sample, string severity, int expected)
    {
        Assert.Equal(expected, Run(sample, "--fail-on", severity).ExitCode);
    }

    [Fact]
    public void MinImpactHidingEverything_WithFailOnFindings_ReturnsZero()
    {
        // The sample's recommendation is about 82.5% impact, so a 100% threshold hides it.
        Assert.Equal(0, Run(SqlServerScanSample, "--min-impact", "100", "--fail-on-findings").ExitCode);
    }

    [Fact]
    public void MinImpactOutOfRange_ReturnsOne()
    {
        // --min-impact accepts 0..100 only; 101 is a usage error.
        var result = Run(SqlServerScanSample, "--min-impact", "101", "--fail-on-findings");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("--min-impact must be between 0 and 100", result.Stderr);
    }

    [Fact]
    public void UnknownFormat_ReturnsOne()
    {
        Assert.Equal(1, Run(SqlServerScanSample, "--format", "bogus").ExitCode);
    }

    [Fact]
    public void MarkdownFormat_IsRejectedAsUsageError()
    {
        // README documents that the CLI rejects markdown, so this exits 1 rather than 0.
        var result = Run(SqlServerScanSample, "--format", "markdown");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("got 'markdown'", result.Stderr);
    }

    private (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var exitCode = (int)_entryPoint.Invoke(null, new object[] { args })!;
            return (exitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
}
