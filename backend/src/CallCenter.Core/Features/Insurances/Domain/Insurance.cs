using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Cases.Domain;

namespace CallCenter.Core.Features.Insurances.Domain;

public sealed class Insurance
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ContactPhone { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Operator> Operators { get; set; } = new List<Operator>();
    public ICollection<CaseFile> Cases { get; set; } = new List<CaseFile>();
}
