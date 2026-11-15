using CallCenter.Api.Features.Auth.Domain;
using CallCenter.Api.Features.Cases.Domain;
using CallCenter.Api.Features.Insurances.Domain;
using CallCenter.Api.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Features.Shared.Infrastructure.Seed;

public static class DbSeeder
{
    public static async Task SeedAsync(CallCenterDbContext db, IConfiguration configuration)
    {
        if (!await db.Insurances.AnyAsync())
        {
            db.Insurances.AddRange(
                new Insurance { Code = "AXA", Name = "AXA Assicurazioni" },
                new Insurance { Code = "GENERALI", Name = "Generali Italia" },
                new Insurance { Code = "UNIPOL", Name = "UnipolSai" });
            await db.SaveChangesAsync();
        }

        var axa = await db.Insurances.SingleAsync(x => x.Code == "AXA");
        var generali = await db.Insurances.SingleAsync(x => x.Code == "GENERALI");
        var unipol = await db.Insurances.SingleAsync(x => x.Code == "UNIPOL");

        var devSub = configuration["Auth:DevUser:Sub"] ?? "dev-operator";
        var devOperator = await db.Operators
            .Include(x => x.Insurance)
            .SingleOrDefaultAsync(x => x.CognitoSub == devSub);

        if (devOperator is null)
        {
            devOperator = new Operator
            {
                CognitoSub = devSub,
                DisplayName = configuration["Auth:DevUser:DisplayName"] ?? "Giulia Ferri",
                Email = configuration["Auth:DevUser:Email"],
                InsuranceId = axa.Id,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            db.Operators.Add(devOperator);
            await db.SaveChangesAsync();
        }

        var hasExtension = await db.OperatorExtensions
            .AnyAsync(x => x.OperatorId == devOperator.Id && x.ValidToUtc == null);
        if (!hasExtension)
        {
            db.OperatorExtensions.Add(new OperatorExtension
            {
                OperatorId = devOperator.Id,
                Extension = "201",
                ValidFromUtc = DateTime.UtcNow
            });
        }

        if (!await db.Cases.AnyAsync())
        {
            var now = DateTime.UtcNow;
            db.Cases.AddRange(
                NewCase("AXA-2026-0001", axa, "Mario", "Rossi", "RSSMRA80A01F205X", new DateOnly(1980, 1, 1), "+393466932939", CasePriority.High, CaseStatus.New, now),
                NewCase("AXA-2026-0002", axa, "Giulia", "Verdi", "VRDGLI75D45F205K", new DateOnly(1975, 4, 5), "+393359876543", CasePriority.Normal, CaseStatus.Assigned, now, devOperator.Id),
                NewCase("AXA-2026-0003", axa, "Marco", "Ferrari", "FRRMRC88B12L219X", new DateOnly(1988, 2, 12), "+390212345678", CasePriority.Low, CaseStatus.New, now),
                NewCase("AXA-2026-0004", axa, "Elena", "Moretti", "MRTLNE83F41F839P", new DateOnly(1983, 6, 1), "+393331119999", CasePriority.High, CaseStatus.InProgress, now, devOperator.Id),
                NewCase("GEN-2026-0101", generali, "Lucia", "Bianchi", "BNCLCU85M41H501Z", new DateOnly(1985, 8, 1), "+393331234567", CasePriority.Normal, CaseStatus.New, now),
                NewCase("GEN-2026-0102", generali, "Sara", "Conti", "CNTSRA92H52H501Y", new DateOnly(1992, 6, 12), "+393481234567", CasePriority.High, CaseStatus.New, now),
                NewCase("UNI-2026-0201", unipol, "Ahmed", "El Sayed", "LSYHMD90C15Z336Q", new DateOnly(1990, 3, 15), "+393401112233", CasePriority.Normal, CaseStatus.New, now),
                NewCase("UNI-2026-0202", unipol, "Paolo", "Greco", "GRCPLA79E10D612R", new DateOnly(1979, 5, 10), "+393291234567", CasePriority.Low, CaseStatus.New, now));
        }

        await db.SaveChangesAsync();
    }

    private static CaseFile NewCase(
        string externalRef,
        Insurance insurance,
        string firstName,
        string lastName,
        string taxCode,
        DateOnly birthDate,
        string phone,
        CasePriority priority,
        CaseStatus status,
        DateTime now,
        int? assignedOperatorId = null) => new()
    {
        ExternalRef = externalRef,
        InsuranceId = insurance.Id,
        FirstName = firstName,
        LastName = lastName,
        TaxCode = taxCode,
        BirthDate = birthDate,
        Phone = phone,
        Priority = priority,
        Status = status,
        AssignedOperatorId = assignedOperatorId,
        CreatedAtUtc = now,
        UpdatedAtUtc = now
    };
}
