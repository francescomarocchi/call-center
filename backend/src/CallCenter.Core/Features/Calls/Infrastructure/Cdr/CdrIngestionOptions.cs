namespace CallCenter.Core.Features.Calls.Infrastructure.Cdr;

public sealed class CdrIngestionOptions
{
    public const string SectionName = "CdrIngestion";

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Run the periodic poll inside this web host. Set false when the ingest is
    /// triggered by a scheduler calling POST /api/cdr/ingest (serverless mode).
    /// </summary>
    public bool RunInHost { get; set; } = true;

    /// <summary>First run: backfill this many minutes (default 24h).</summary>
    public int InitialLookbackMinutes { get; set; } = 1_440;

    /// <summary>Later runs: overlapping window to catch late CDR writes.</summary>
    public int LookbackMinutes { get; set; } = 15;

    public int IntervalSeconds { get; set; } = 120;

    public int PageSize { get; set; } = 500;

    public int MaxPages { get; set; } = 40;
}
