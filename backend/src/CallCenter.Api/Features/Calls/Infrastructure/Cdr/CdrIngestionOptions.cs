namespace CallCenter.Api.Features.Calls.Infrastructure.Cdr;

public sealed class CdrIngestionOptions
{
    public const string SectionName = "CdrIngestion";

    public bool Enabled { get; set; } = true;

    /// <summary>First run: backfill this many minutes (default 24h).</summary>
    public int InitialLookbackMinutes { get; set; } = 1_440;

    /// <summary>Later runs: overlapping window to catch late CDR writes.</summary>
    public int LookbackMinutes { get; set; } = 15;

    public int IntervalSeconds { get; set; } = 120;

    public int PageSize { get; set; } = 500;

    public int MaxPages { get; set; } = 40;
}
