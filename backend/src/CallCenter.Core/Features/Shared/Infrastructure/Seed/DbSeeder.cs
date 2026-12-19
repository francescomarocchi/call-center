using System.Text.Json;
using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Settings.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Shared.Infrastructure.Seed;

public static class DbSeeder
{
    public static async Task SeedAsync(CallCenterDbContext db, IConfiguration configuration)
    {
        if (!await db.Insurances.AnyAsync())
        {
            db.Insurances.AddRange(
                new Insurance { Code = "AXA", Name = "AXA Assicurazioni", ContactPhone = "800 000 000" },
                new Insurance { Code = "GENERALI", Name = "Generali Italia", ContactPhone = "800 111 111" },
                new Insurance { Code = "UNIPOL", Name = "UnipolSai", ContactPhone = "800 222 222" });
            await db.SaveChangesAsync();
        }

        // Backfill the fictional contact number for databases seeded before it existed.
        var insurancesWithoutPhone = await db.Insurances
            .Where(x => x.ContactPhone == null)
            .ToListAsync();
        foreach (var insurance in insurancesWithoutPhone)
        {
            insurance.ContactPhone = insurance.Code switch
            {
                "AXA" => "800 000 000",
                "GENERALI" => "800 111 111",
                "UNIPOL" => "800 222 222",
                _ => null,
            };
        }

        if (!await db.AppSettings.AnyAsync())
        {
            db.AppSettings.Add(new AppSettings
            {
                CallWindowEnabled = true,
                CallWindowStartHour = configuration.GetValue(
                    "CallWindow:StartHour", AppDefaults.CallWindowStartHour),
                CallWindowEndHour = configuration.GetValue(
                    "CallWindow:EndHour", AppDefaults.CallWindowEndHour),
                CallWindowTimeZone =
                    configuration["CallWindow:TimeZone"] ?? AppDefaults.CallWindowTimeZone,
                DefaultMaxAttempts = AppDefaults.MaxAttempts,
                WrapUpSeconds = configuration.GetValue(
                    "WrapUp:Seconds", AppDefaults.WrapUpSeconds),
                CallbackReminderMinutes = AppDefaults.CallbackReminderMinutes,
                CallbackWarningMinutes = AppDefaults.CallbackWarningMinutes,
                CallbackUrgentMinutes = AppDefaults.CallbackUrgentMinutes,
                CallbackBannerRefreshSeconds = AppDefaults.CallbackBannerRefreshSeconds,
                CallbackReminderRefreshSeconds = AppDefaults.CallbackReminderRefreshSeconds,
                AgendaRefreshSeconds = AppDefaults.AgendaRefreshSeconds,
                CallbackListHorizonHours = AppDefaults.CallbackListHorizonHours,
                CallbackListLimit = AppDefaults.CallbackListLimit,
                ListPageSize = AppDefaults.ListPageSize,
                ListMaxPageSize = AppDefaults.ListMaxPageSize,
                CaseSearchMinChars = AppDefaults.CaseSearchMinChars,
                CaseSearchLimit = AppDefaults.CaseSearchLimit,
                CaseNotesLimit = AppDefaults.CaseNotesLimit,
                WorkshopMaxDistanceKm = configuration.GetValue(
                    "Workshop:MaxDistanceKm", AppDefaults.WorkshopMaxDistanceKm),
                UpdatedAtUtc = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var axa = await db.Insurances.SingleAsync(x => x.Code == "AXA");
        var generali = await db.Insurances.SingleAsync(x => x.Code == "GENERALI");
        var unipol = await db.Insurances.SingleAsync(x => x.Code == "UNIPOL");

        await SeedCarbodyshopsAsync(db, axa, generali, unipol);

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

        // Second operator used only to demo the single-worker lock on a case.
        var seedColleague = await db.Operators
            .SingleOrDefaultAsync(x => x.CognitoSub == "seed-giulia-b");
        if (seedColleague is null)
        {
            seedColleague = new Operator
            {
                CognitoSub = "seed-giulia-b",
                DisplayName = "Giulia B.",
                InsuranceId = axa.Id,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            db.Operators.Add(seedColleague);
            await db.SaveChangesAsync();
        }

        var demoAddresses = new Dictionary<string, DemoAddress>
        {
            ["AXA-2026-0101"] = new("Via Esempio", "1", "Torino", "TO", "10121", 45.0703, 7.6869),
            ["AXA-2026-0102"] = new("Via Roma", "12", "Milano", "MI", "20121", 45.4642, 9.1900),
            ["AXA-2026-0103"] = new("Corso Francia", "40", "Torino", "TO", "10138", 45.0740, 7.6350),
            ["AXA-2026-0104"] = new("Via Torino", "10", "Milano", "MI", "20123", 45.4618, 9.1857),
            ["AXA-2026-0105"] = new("Via Garibaldi", "5", "Bologna", "BO", "40121", 44.4949, 11.3426),
            ["AXA-2026-0106"] = new("Via Dante", "22", "Firenze", "FI", "50122", 43.7696, 11.2558),
            ["AXA-2026-0107"] = new("Via Verdi", "3", "Napoli", "NA", "80134", 40.8518, 14.2681),
            ["AXA-2026-0108"] = new("Via Manzoni", "9", "Roma", "RM", "00185", 41.9028, 12.4964),
            ["GEN-2026-0201"] = new("Piazza Duomo", "1", "Milano", "MI", "20122", 45.4642, 9.1900),
            ["GEN-2026-0202"] = new("Via Po", "18", "Torino", "TO", "10123", 45.0667, 7.6900),
            ["UNI-2026-0301"] = new("Via Toledo", "100", "Napoli", "NA", "80134", 40.8437, 14.2494),
            ["UNI-2026-0302"] = new("Via Etnea", "4", "Catania", "CT", "95124", 37.5079, 15.0830),
        };

        // Idempotent: adds the wireframe demo cases even when older seed rows
        // already exist, without touching them.
        if (!await db.Cases.AnyAsync(x => x.ExternalRef == "AXA-2026-0101"))
        {
            var now = DateTime.UtcNow;
            var today = now.Date;
            var tomorrow = today.AddDays(1);
            var cases = new List<CaseFile>
            {
                NewCase("AXA-2026-0101", axa, "Mario", "Bianchi", "BNCMRA80A01F205X", new DateOnly(1980, 1, 1), "+393330000001", CasePriority.High, CaseStatus.InProgress, now, devOperator.Id),
                NewCase("AXA-2026-0102", axa, "Anna", "Rossi", "RSSNNA75D45F205K", new DateOnly(1975, 4, 5), "+393330000002", CasePriority.High, CaseStatus.InProgress, now, devOperator.Id),
                NewCase("AXA-2026-0103", axa, "Paolo", "Verdi", "VRDPLA88B12L219X", new DateOnly(1988, 2, 12), "+393330000003", CasePriority.High, CaseStatus.Assigned, now),
                NewCase("AXA-2026-0104", axa, "Sara", "Gallo", "GLLSRA83F41F839P", new DateOnly(1983, 6, 1), "+393330000004", CasePriority.Normal, CaseStatus.InProgress, now, devOperator.Id),
                NewCase("AXA-2026-0105", axa, "Luigi", "Conti", "CNTLGU85M41H501Z", new DateOnly(1985, 8, 1), "+393330000005", CasePriority.Normal, CaseStatus.InProgress, now, devOperator.Id),
                NewCase("AXA-2026-0106", axa, "Elena", "Riva", "RVILNE92H52H501Y", new DateOnly(1992, 6, 12), "+393330000006", CasePriority.Normal, CaseStatus.InProgress, now, devOperator.Id),
                NewCase("AXA-2026-0107", axa, "Marco", "Testa", "TSTMRC90C15Z336Q", new DateOnly(1990, 3, 15), "+393330000007", CasePriority.Low, CaseStatus.New, now),
                NewCase("AXA-2026-0108", axa, "Luca", "Neri", "NRELCU79E10D612R", new DateOnly(1979, 5, 10), "+393330000008", CasePriority.High, CaseStatus.InProgress, now, devOperator.Id),
            };

            // 1. Mario Bianchi — richiamare, sinistro non aperto, 2/5, scade oggi 17:00.
            cases[0].State = CaseState.ToCallBack;
            cases[0].ClaimLevel = 1;
            cases[0].ClaimType = "RCA";
            cases[0].Plate = "AB 123 CD";
            cases[0].AttemptCount = 2;
            cases[0].DueAtUtc = today.AddHours(17);
            cases[0].WorkshopName = "Carrozzeria Carsafe";
            cases[0].WorkshopDistanceKm = 4;

            // 2. Anna Rossi — sinistro aperto SN-000118, livello 2.
            cases[1].State = CaseState.ToCallBack;
            cases[1].ClaimStatus = ClaimStatus.Open;
            cases[1].ClaimNumber = "SN-000118";
            cases[1].ClaimLevel = 2;
            cases[1].ClaimType = "RCA";
            cases[1].Plate = "CD 456 EF";
            cases[1].AttemptCount = 1;
            cases[1].DueAtUtc = today.AddHours(18);
            cases[1].WorkshopName = "Carrozzeria Carsafe";
            cases[1].WorkshopDistanceKm = 4;

            // 3. Paolo Verdi — bloccata da un altro operatore.
            cases[2].State = CaseState.NewContact;
            cases[2].ClaimLevel = 1;
            cases[2].ClaimType = "RCA";
            cases[2].Plate = "GH 789 JK";
            cases[2].AttemptCount = 0;
            cases[2].DueAtUtc = tomorrow;
            cases[2].WorkshopName = "Carrozzeria Carsafe";
            cases[2].WorkshopDistanceKm = 7;
            cases[2].LockedByOperatorId = seedColleague.Id;
            cases[2].LockedAtUtc = now.AddHours(-1);

            // 4. Sara Gallo — ricontatto personale alle 16:00.
            cases[3].State = CaseState.ToCallBack;
            cases[3].ClaimLevel = 1;
            cases[3].ClaimType = "RCA";
            cases[3].AttemptCount = 1;
            cases[3].DueAtUtc = tomorrow;
            cases[3].Callbacks.Add(new CaseCallback
            {
                Kind = CallbackKind.Mine,
                CallbackAtUtc = today.AddHours(16),
                CreatedByOperatorId = devOperator.Id,
                CreatedAtUtc = now,
            });
            cases[3].WorkshopName = "Carrozzeria Carsafe";
            cases[3].WorkshopDistanceKm = 9;

            // 5. Luigi Conti — sinistro aperto SN-000097, 3/5.
            cases[4].State = CaseState.ToCallBack;
            cases[4].ClaimStatus = ClaimStatus.Open;
            cases[4].ClaimNumber = "SN-000097";
            cases[4].ClaimLevel = 2;
            cases[4].ClaimType = "RCA";
            cases[4].AttemptCount = 3;
            cases[4].DueAtUtc = tomorrow;
            cases[4].WorkshopName = "Carrozzeria Carsafe";
            cases[4].WorkshopDistanceKm = 9;

            // 6. Elena Riva — 1/5, scade tra 2 giorni.
            cases[5].State = CaseState.ToCallBack;
            cases[5].ClaimLevel = 1;
            cases[5].ClaimType = "RCA";
            cases[5].AttemptCount = 1;
            cases[5].DueAtUtc = today.AddDays(2);
            cases[5].WorkshopName = "Carrozzeria Carsafe";
            cases[5].WorkshopDistanceKm = 12;

            // 7. Marco Testa — nuovo contatto, 0/5, tra 3 giorni.
            cases[6].State = CaseState.NewContact;
            cases[6].ClaimLevel = 1;
            cases[6].ClaimType = "RCA";
            cases[6].AttemptCount = 0;
            cases[6].DueAtUtc = today.AddDays(3);
            cases[6].WorkshopName = "Carrozzeria Carsafe";
            cases[6].WorkshopDistanceKm = 14;

            // 8. Luca Neri — ricontatto concordato alle 11:30.
            cases[7].State = CaseState.ToCallBack;
            cases[7].ClaimLevel = 1;
            cases[7].ClaimType = "RCA";
            cases[7].AttemptCount = 0;
            cases[7].DueAtUtc = today.AddHours(11.5);
            cases[7].Callbacks.Add(new CaseCallback
            {
                Kind = CallbackKind.Agreed,
                CallbackAtUtc = today.AddHours(11.5),
                CreatedByOperatorId = devOperator.Id,
                CreatedAtUtc = now,
            });
            cases[7].WorkshopName = "Carrozzeria Carsafe";
            cases[7].WorkshopDistanceKm = 6;

            cases.AddRange(new[]
            {
                NewCase("GEN-2026-0201", generali, "Lucia", "Bianchi", "BNCLCU85M41H501Z", new DateOnly(1985, 8, 1), "+393331234567", CasePriority.Normal, CaseStatus.New, now),
                NewCase("GEN-2026-0202", generali, "Sara", "Conti", "CNTSRA92H52H501Y", new DateOnly(1992, 6, 12), "+393481234567", CasePriority.High, CaseStatus.New, now),
                NewCase("UNI-2026-0301", unipol, "Ahmed", "El Sayed", "LSYHMD90C15Z336Q", new DateOnly(1990, 3, 15), "+393401112233", CasePriority.Normal, CaseStatus.New, now),
                NewCase("UNI-2026-0302", unipol, "Paolo", "Greco", "GRCPLA79E10D612R", new DateOnly(1979, 5, 10), "+393291234567", CasePriority.Low, CaseStatus.New, now),
            });

            foreach (var item in cases)
            {
                if (item.ExternalRef is not null &&
                    demoAddresses.TryGetValue(item.ExternalRef, out var address))
                {
                    ApplyDemoAddress(item, address, now);
                }
            }

            db.Cases.AddRange(cases);
        }

        // Backfill legacy/demo rows created before structured addresses existed.
        var withoutAddress = await db.Cases
            .Where(x => x.Address == null)
            .ToListAsync();
        foreach (var item in withoutAddress)
        {
            if (item.ExternalRef is not null &&
                demoAddresses.TryGetValue(item.ExternalRef, out var address))
            {
                ApplyDemoAddress(item, address, DateTime.UtcNow);
            }
        }

        // Existing demo rows migrated from free-text addresses get structured
        // fields and deterministic seed coordinates (useful for offline demos).
        var withoutStructured = await db.Cases
            .Where(x => x.GeocodingStatus == null && x.ExternalRef != null)
            .ToListAsync();
        foreach (var item in withoutStructured)
        {
            if (item.ExternalRef is not null &&
                demoAddresses.TryGetValue(item.ExternalRef, out var address))
            {
                ApplyDemoAddress(item, address, DateTime.UtcNow);
            }
        }

        await db.SaveChangesAsync();
    }

    private static void ApplyDemoAddress(CaseFile item, DemoAddress address, DateTime now)
    {
        item.AddressStreet = address.Street;
        item.AddressHouseNumber = address.HouseNumber;
        item.AddressCity = address.City;
        item.AddressProvince = address.Province;
        item.AddressPostalCode = address.PostalCode;
        item.AddressCountry = "Italia";
        item.Address = new PostalAddress(
            address.Street,
            address.HouseNumber,
            address.City,
            address.Province,
            address.PostalCode,
            "Italia").Format();
        item.Latitude = address.Latitude;
        item.Longitude = address.Longitude;
        item.GeocodingProvider = "Seed";
        item.GeocodingAccuracy = "Approximate";
        item.GeocodingStatus = GeocodingStatuses.Success;
        item.GeocodingError = null;
        item.GeocodedAtUtc = now;
    }

    private static async Task SeedCarbodyshopsAsync(
        CallCenterDbContext db,
        Insurance axa,
        Insurance generali,
        Insurance unipol)
    {
        if (await db.Carbodyshops.AnyAsync())
        {
            return;
        }

        var now = DateTime.UtcNow;
        var slotsJson = BuildDemoSlotsJson(now);

        var torino = new Carbodyshop
        {
            Name = "Carrozzeria Carsafe Torino",
            ContactName = "Luca Bianco",
            ContactPhone = "+390111234567",
            ContactEmail = "torino@carsafe.example",
            Street = "Via Prova",
            HouseNumber = "10",
            City = "Torino",
            Province = "TO",
            PostalCode = "10121",
            Country = "Italia",
            Latitude = 45.0710,
            Longitude = 7.6860,
            GeocodingProvider = "Seed",
            GeocodingAccuracy = "Approximate",
            GeocodingStatus = GeocodingStatuses.Success,
            GeocodedAtUtc = now,
            IsActive = true,
            Notes = "Officina demo con appuntamenti disponibili.",
            SlotsJson = slotsJson,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        torino.Insurances.Add(new CarbodyshopInsurance { Carbodyshop = torino, Insurance = axa, InsuranceId = axa.Id });
        torino.Insurances.Add(new CarbodyshopInsurance { Carbodyshop = torino, Insurance = generali, InsuranceId = generali.Id });
        torino.Insurances.Add(new CarbodyshopInsurance { Carbodyshop = torino, Insurance = unipol, InsuranceId = unipol.Id });

        var milano = new Carbodyshop
        {
            Name = "Carrozzeria Demo Milano",
            ContactName = "Elena Verdi",
            ContactPhone = "+390211234567",
            ContactEmail = "milano@carsafe.example",
            Street = "Via Roma",
            HouseNumber = "20",
            City = "Milano",
            Province = "MI",
            PostalCode = "20121",
            Country = "Italia",
            Latitude = 45.4642,
            Longitude = 9.1900,
            GeocodingProvider = "Seed",
            GeocodingAccuracy = "Approximate",
            GeocodingStatus = GeocodingStatuses.Success,
            GeocodedAtUtc = now,
            IsActive = true,
            Notes = "Officina demo Milano.",
            SlotsJson = slotsJson,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        milano.Insurances.Add(new CarbodyshopInsurance { Carbodyshop = milano, Insurance = axa, InsuranceId = axa.Id });
        milano.Insurances.Add(new CarbodyshopInsurance { Carbodyshop = milano, Insurance = generali, InsuranceId = generali.Id });

        var bologna = new Carbodyshop
        {
            Name = "Carrozzeria Demo Bologna",
            ContactName = "Marco Neri",
            ContactPhone = "+390511234567",
            ContactEmail = "bologna@carsafe.example",
            Street = "Via Garibaldi",
            HouseNumber = "10",
            City = "Bologna",
            Province = "BO",
            PostalCode = "40121",
            Country = "Italia",
            Latitude = 44.4949,
            Longitude = 11.3426,
            GeocodingProvider = "Seed",
            GeocodingAccuracy = "Approximate",
            GeocodingStatus = GeocodingStatuses.Success,
            GeocodedAtUtc = now,
            IsActive = true,
            Notes = "Officina demo Bologna.",
            SlotsJson = slotsJson,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        bologna.Insurances.Add(new CarbodyshopInsurance { Carbodyshop = bologna, Insurance = axa, InsuranceId = axa.Id });
        bologna.Insurances.Add(new CarbodyshopInsurance { Carbodyshop = bologna, Insurance = unipol, InsuranceId = unipol.Id });

        var portaRomana = NewDemoCarbodyshop(
            "Carrozzeria Demo Porta Romana",
            "Stefano Conti",
            "+390255501201",
            "portaromana@carsafe.example",
            "Corso Lodi",
            "12",
            "Milano",
            "MI",
            "20135",
            45.4502012,
            9.2051678,
            "Officina demo zona Porta Romana, vicino a Via Torino.",
            slotsJson,
            now,
            axa,
            generali,
            unipol);

        var cittaStudi = NewDemoCarbodyshop(
            "Carrozzeria Demo Città Studi",
            "Laura Rinaldi",
            "+390255501202",
            "cittastudi@carsafe.example",
            "Via Antonio Grossich",
            "15",
            "Milano",
            "MI",
            "20131",
            45.4819999,
            9.2341673,
            "Officina demo zona Città Studi.",
            slotsJson,
            now,
            axa,
            generali,
            unipol);

        var sempione = NewDemoCarbodyshop(
            "Carrozzeria Demo Sempione",
            "Davide Ferri",
            "+390255501203",
            "sempione@carsafe.example",
            "Corso Sempione",
            "40",
            "Milano",
            "MI",
            "20154",
            45.4817804,
            9.1652235,
            "Officina demo zona Sempione.",
            slotsJson,
            now,
            axa,
            generali,
            unipol);

        db.Carbodyshops.AddRange(torino, milano, bologna, portaRomana, cittaStudi, sempione);
        await db.SaveChangesAsync();
    }

    private static Carbodyshop NewDemoCarbodyshop(
        string name,
        string contactName,
        string contactPhone,
        string contactEmail,
        string street,
        string houseNumber,
        string city,
        string province,
        string postalCode,
        double latitude,
        double longitude,
        string notes,
        string slotsJson,
        DateTime now,
        params Insurance[] insurances)
    {
        var shop = new Carbodyshop
        {
            Name = name,
            ContactName = contactName,
            ContactPhone = contactPhone,
            ContactEmail = contactEmail,
            Street = street,
            HouseNumber = houseNumber,
            City = city,
            Province = province,
            PostalCode = postalCode,
            Country = "Italia",
            Latitude = latitude,
            Longitude = longitude,
            GeocodingProvider = "Seed",
            GeocodingAccuracy = "Approximate",
            GeocodingStatus = GeocodingStatuses.Success,
            GeocodedAtUtc = now,
            IsActive = true,
            Notes = notes,
            SlotsJson = slotsJson,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        foreach (var insurance in insurances)
        {
            shop.Insurances.Add(new CarbodyshopInsurance
            {
                Carbodyshop = shop,
                Insurance = insurance,
                InsuranceId = insurance.Id,
            });
        }

        return shop;
    }

    private static string BuildDemoSlotsJson(DateTime now)
    {
        var day = now.Date;
        var slots = new List<CarbodyshopSlotDefinition>();
        foreach (var offset in new[] { 1, 2, 3 })
        {
            var date = day.AddDays(offset);
            foreach (var hour in new[] { 9, 11, 15 })
            {
                var start = DateTime.SpecifyKind(date.AddHours(hour), DateTimeKind.Utc);
                var end = start.AddHours(1);
                slots.Add(new CarbodyshopSlotDefinition
                {
                    Key = $"{start:yyyy-MM-dd}-{hour:00}00",
                    StartUtc = start,
                    EndUtc = end,
                });
            }
        }

        var document = new CarbodyshopSlotsDocument
        {
            OpeningHours = new Dictionary<string, CarbodyshopOpeningHours>
            {
                ["monday"] = new() { OpensAt = "08:30", ClosesAt = "18:00" },
                ["tuesday"] = new() { OpensAt = "08:30", ClosesAt = "18:00" },
                ["wednesday"] = new() { OpensAt = "08:30", ClosesAt = "18:00" },
                ["thursday"] = new() { OpensAt = "08:30", ClosesAt = "18:00" },
                ["friday"] = new() { OpensAt = "08:30", ClosesAt = "18:00" },
                ["saturday"] = new() { OpensAt = "09:00", ClosesAt = "12:00" },
            },
            Slots = slots,
        };

        return JsonSerializer.Serialize(document, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private sealed record DemoAddress(
        string Street,
        string HouseNumber,
        string City,
        string Province,
        string PostalCode,
        double Latitude,
        double Longitude);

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
