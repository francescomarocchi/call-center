using System.Text.Json;
using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Carbodyshops;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Carbodyshops.Infrastructure;
using CallCenter.Core.Features.Cases;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Settings.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Shared.Infrastructure.State;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Tests;

public sealed class CarbodyshopSlotsTests
{
    [Fact]
    public void Valid_document_is_normalized_to_canonical_json()
    {
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var end = start.AddHours(1);
        var json = JsonSerializer.Serialize(new
        {
            openingHours = new
            {
                monday = new { opensAt = "08:30", closesAt = "18:00" },
            },
            slots = new[]
            {
                new { key = "slot-1", startUtc = start, endUtc = end },
            },
        });

        Assert.True(CarbodyshopSlots.TryValidateRawJson(json, out var canonical, out var errors));
        Assert.Empty(errors);
        Assert.Contains("slot-1", canonical);
        Assert.True(CarbodyshopSlots.TryParse(canonical, out var parsed, out _));
        Assert.NotNull(parsed);
        Assert.Single(parsed!.Slots);
        Assert.Equal(start, parsed.Slots[0].StartUtc);
        Assert.Equal(end, parsed.Slots[0].EndUtc);
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("{\"slots\":[{\"key\":\"a\",\"startUtc\":\"2026-01-01T10:00:00Z\",\"endUtc\":\"2026-01-01T09:00:00Z\"}]}")]
    [InlineData("{\"slots\":[{\"key\":\"a\",\"startUtc\":\"2026-01-01T10:00:00Z\",\"endUtc\":\"2026-01-01T11:00:00Z\"},{\"key\":\"a\",\"startUtc\":\"2026-01-02T10:00:00Z\",\"endUtc\":\"2026-01-02T11:00:00Z\"}]}")]
    [InlineData("{\"slots\":[{\"key\":\"a\",\"startUtc\":\"2026-01-01T10:00:00Z\",\"endUtc\":\"2026-01-01T12:00:00Z\"},{\"key\":\"b\",\"startUtc\":\"2026-01-01T11:00:00Z\",\"endUtc\":\"2026-01-01T13:00:00Z\"}]}")]
    [InlineData("{\"openingHours\":{\"monday\":{\"opensAt\":\"25:00\",\"closesAt\":\"18:00\"}}}")]
    public void Invalid_documents_are_rejected(string json)
    {
        Assert.False(CarbodyshopSlots.TryValidateRawJson(json, out _, out var errors));
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Availability_marks_past_and_overlapping_slots()
    {
        var now = new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
        var definition = new NormalizedCarbodyshopSlots(
            new Dictionary<string, (string, string)>(),
            [
                new NormalizedSlot("past", now.AddHours(-2), now.AddHours(-1)),
                new NormalizedSlot("free", now.AddHours(1), now.AddHours(2)),
                new NormalizedSlot("busy", now.AddHours(3), now.AddHours(4)),
            ]);

        var availability = CarbodyshopSlots.GetAvailability(
            definition,
            [(now.AddHours(3.5), now.AddHours(4.5))],
            now);

        Assert.Equal("Past", availability.Single(x => x.Key == "past").UnavailableReason);
        Assert.True(availability.Single(x => x.Key == "free").Available);
        Assert.Equal("Occupied", availability.Single(x => x.Key == "busy").UnavailableReason);
    }

    [Fact]
    public void Overlap_rule_treats_touching_intervals_as_non_overlapping()
    {
        var start = new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
        Assert.True(CarbodyshopSlots.Overlaps(start, start.AddHours(1), start.AddMinutes(30), start.AddHours(2)));
        Assert.False(CarbodyshopSlots.Overlaps(start, start.AddHours(1), start.AddHours(1), start.AddHours(2)));
        Assert.False(CarbodyshopSlots.Overlaps(start, start.AddHours(1), start.AddHours(-1), start));
    }
}

public sealed class GeoProviderParsingTests
{
    [Fact]
    public void Parses_nominatim_and_osrm_and_ors_payloads()
    {
        var geocode = NominatimGeocodingProvider.ParseNominatimResponse(
            "[{\"lat\":\"45.0703\",\"lon\":\"7.6869\",\"type\":\"house\"}]",
            "Via Roma 1, Torino");
        Assert.True(geocode.Success);
        Assert.Equal(45.0703, geocode.Latitude);
        Assert.Equal(7.6869, geocode.Longitude);
        Assert.Equal("house", geocode.Accuracy);

        var osrm = OsrmRoutingProvider.ParseOsrmResponse(
            "{\"code\":\"Ok\",\"routes\":[{\"distance\":4250,\"duration\":720}]}");
        Assert.True(osrm.Success);
        Assert.Equal(4.25, osrm.DistanceKm);
        Assert.Equal(12, osrm.DurationMinutes);

        var ors = OpenRouteServiceRoutingProvider.ParseOpenRouteServiceResponse(
            "{\"features\":[{\"properties\":{\"summary\":{\"distance\":6800,\"duration\":1080}}}]}");
        Assert.True(ors.Success);
        Assert.Equal(6.8, ors.DistanceKm);
        Assert.Equal(18, ors.DurationMinutes);
    }

    [Fact]
    public async Task Demo_routing_is_deterministic_offline_driving_like()
    {
        var provider = new DemoRoutingProvider(
            Microsoft.Extensions.Options.Options.Create(new RoutingOptions
            {
                DemoRoadFactor = 1.3,
                DemoAverageSpeedKmh = 35,
            }));

        var route = await provider.GetDrivingRouteAsync(
            new GeoPoint(45.0703, 7.6869),
            new GeoPoint(45.4642, 9.1900),
            CancellationToken.None);

        Assert.True(route.Success);
        Assert.True(route.DistanceKm > 125);
        Assert.True(route.DurationMinutes > 200);
        Assert.Null(route.Error);

        var samePoint = await provider.GetDrivingRouteAsync(
            new GeoPoint(45.0703, 7.6869),
            new GeoPoint(45.0703, 7.6869),
            CancellationToken.None);
        Assert.Equal(0.2, samePoint.DistanceKm);
        Assert.Equal(1, samePoint.DurationMinutes);
    }
}

public sealed class CarbodyshopsFeatureTests
{
    private sealed record TestUser(string Sub) : ICurrentUser
    {
        public string? Name => "Test";
        public string? Email => null;
    }

    private sealed class FakeGeocoder : IGeocodingProvider
    {
        public Func<PostalAddress, GeocodeResponse> Handler { get; set; } =
            _ => GeocodeResponse.Ok(45.0703, 7.6869, "Fake", "house");

        public int Calls { get; private set; }

        public Task<GeocodeResponse> GeocodeAsync(PostalAddress address, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Handler(address));
        }
    }

    private sealed class FakeRouter : IRoutingProvider
    {
        public Func<GeoPoint, GeoPoint, RouteResponse> Handler { get; set; } =
            (_, _) => RouteResponse.Ok(5, 12);

        public int Calls { get; private set; }

        public Task<RouteResponse> GetDrivingRouteAsync(
            GeoPoint origin,
            GeoPoint destination,
            CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Handler(origin, destination));
        }
    }

    private sealed record Fixture(
        CallCenterDbContext Db,
        Operator Operator,
        Insurance Insurance,
        Insurance OtherInsurance,
        CaseFile CaseFile,
        AppSettings Settings);

    private static CallCenterDbContext NewDb() =>
        new(new DbContextOptionsBuilder<CallCenterDbContext>()
            .UseInMemoryDatabase($"carbodyshops-{Guid.NewGuid()}")
            .Options);

    private static string SlotsJson(params (string Key, DateTime Start, DateTime End)[] slots) =>
        JsonSerializer.Serialize(new
        {
            openingHours = new Dictionary<string, object>(),
            slots = slots.Select(x => new
            {
                key = x.Key,
                startUtc = x.Start,
                endUtc = x.End,
            }),
        });

    private static async Task<Fixture> SeedAsync(
        bool withCustomerCoordinates = true,
        int maxDistanceKm = 20)
    {
        var db = NewDb();
        var axa = new Insurance { Code = "AXA", Name = "AXA" };
        var generali = new Insurance { Code = "GENERALI", Name = "Generali" };
        var op = new Operator
        {
            CognitoSub = "dev-operator",
            DisplayName = "Giulia Ferri",
            Insurance = axa,
            IsActive = true,
        };
        var settings = new AppSettings
        {
            Id = AppSettings.SingletonId,
            DefaultMaxAttempts = 5,
            WorkshopMaxDistanceKm = maxDistanceKm,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        var now = DateTime.UtcNow;
        var caseFile = new CaseFile
        {
            ExternalRef = "AXA-TEST-1",
            Insurance = axa,
            FirstName = "Mario",
            LastName = "Bianchi",
            Phone = "+393330000001",
            Address = "Via Roma 1, Torino",
            AddressStreet = "Via Roma",
            AddressHouseNumber = "1",
            AddressCity = "Torino",
            AddressProvince = "TO",
            AddressPostalCode = "10121",
            AddressCountry = "Italia",
            Latitude = withCustomerCoordinates ? 45.0703 : null,
            Longitude = withCustomerCoordinates ? 7.6869 : null,
            GeocodingStatus = withCustomerCoordinates ? GeocodingStatuses.Success : null,
            Status = CaseStatus.InProgress,
            State = CaseState.NewContact,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        db.AddRange(axa, generali, op, settings, caseFile);
        await db.SaveChangesAsync();
        caseFile.AssignedOperatorId = op.Id;
        await db.SaveChangesAsync();
        return new Fixture(db, op, axa, generali, caseFile, settings);
    }

    private static async Task<Carbodyshop> AddShopAsync(
        CallCenterDbContext db,
        Insurance insurance,
        string name,
        double latitude,
        double longitude,
        string slotsJson,
        bool isActive = true,
        params Insurance[] extraInsurances)
    {
        var now = DateTime.UtcNow;
        var shop = new Carbodyshop
        {
            Name = name,
            Street = "Via Officina",
            HouseNumber = "1",
            City = "Torino",
            Province = "TO",
            PostalCode = "10121",
            Country = "Italia",
            Latitude = latitude,
            Longitude = longitude,
            GeocodingStatus = GeocodingStatuses.Success,
            IsActive = isActive,
            SlotsJson = slotsJson,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        shop.Insurances.Add(new CarbodyshopInsurance
        {
            Carbodyshop = shop,
            InsuranceId = insurance.Id,
        });
        foreach (var extra in extraInsurances)
        {
            shop.Insurances.Add(new CarbodyshopInsurance
            {
                Carbodyshop = shop,
                InsuranceId = extra.Id,
            });
        }
        db.Carbodyshops.Add(shop);
        await db.SaveChangesAsync();
        return shop;
    }

    private static T Value<T>(IResult result)
    {
        var valueResult = Assert.IsAssignableFrom<IValueHttpResult>(result);
        return Assert.IsType<T>(valueResult.Value);
    }

    private static int Status(IResult result) =>
        Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode ?? 0;

    private static JsonElement SlotsElement(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task ManageCarbodyshops_create_geocodes_address_and_validates_slots()
    {
        var fixture = await SeedAsync();
        var geocoder = new FakeGeocoder();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var slots = SlotsElement(SlotsJson(("slot-1", start, start.AddHours(1))));

        var created = await ManageCarbodyshops.Create(
            new CarbodyshopRequest(
                "Officina Nuova", "Luca", "+390111234567", "luca@example.com",
                "Via Nuova", "5", "Torino", "TO", "10121", "Italia",
                true, "Note", [fixture.Insurance.Id], slots),
            fixture.Db,
            new TestUser("dev-operator"),
            geocoder,
            CancellationToken.None);

        var dto = Value<CarbodyshopDto>(created);
        Assert.Equal(45.0703, dto.Latitude);
        Assert.Equal(7.6869, dto.Longitude);
        Assert.Equal(GeocodingStatuses.Success, dto.GeocodingStatus);
        Assert.Contains(fixture.Insurance.Id, dto.InsuranceIds);
        Assert.Equal(1, geocoder.Calls);

        var invalid = await ManageCarbodyshops.Create(
            new CarbodyshopRequest(
                "Officina Invalida", null, null, null,
                "Via Nuova", null, "Torino", null, null, "Italia",
                true, null, [fixture.Insurance.Id],
                SlotsElement("{\"slots\":[{\"key\":\"a\",\"startUtc\":\"2026-01-01T10:00:00Z\",\"endUtc\":\"2026-01-01T09:00:00Z\"}]}")),
            fixture.Db,
            new TestUser("dev-operator"),
            geocoder,
            CancellationToken.None);
        Assert.Equal(400, Status(invalid));
        Assert.Equal(1, geocoder.Calls);
    }

    [Fact]
    public async Task ManageCarbodyshops_create_keeps_address_when_geocoding_fails()
    {
        var fixture = await SeedAsync();
        var geocoder = new FakeGeocoder
        {
            Handler = _ => GeocodeResponse.Fail("Fake", "Service unavailable"),
        };

        var created = await ManageCarbodyshops.Create(
            new CarbodyshopRequest(
                "Officina Offline", null, null, null,
                "Via Nuova", "5", "Torino", "TO", "10121", "Italia",
                true, null, [fixture.Insurance.Id], null),
            fixture.Db,
            new TestUser("dev-operator"),
            geocoder,
            CancellationToken.None);

        var dto = Value<CarbodyshopDto>(created);
        Assert.Equal(GeocodingStatuses.Failed, dto.GeocodingStatus);
        Assert.Null(dto.Latitude);
        Assert.Equal("Via Nuova", dto.Street);
        Assert.Equal("Service unavailable", dto.GeocodingError);
    }

    [Fact]
    public async Task UpdateCaseAddress_geocodes_and_updates_legacy_address()
    {
        var fixture = await SeedAsync();
        var geocoder = new FakeGeocoder
        {
            Handler = _ => GeocodeResponse.Ok(45.1, 7.7, "Fake", "street"),
        };
        var router = new FakeRouter();

        var result = await UpdateCaseAddress.Handle(
            fixture.CaseFile.Id,
            new UpdateCaseAddressRequest("Via Po", "18", "Torino", "TO", "10123", "Italia"),
            fixture.Db,
            new TestUser("dev-operator"),
            geocoder,
            router,
            CancellationToken.None);

        var dto = Value<CaseDto>(result);
        Assert.Equal("Via Po", dto.AddressStreet);
        Assert.Equal("18", dto.AddressHouseNumber);
        Assert.Equal("Torino", dto.AddressCity);
        Assert.Equal("Via Po 18, 10123 Torino, TO, Italia", dto.Address);
        Assert.Equal(45.1, dto.Latitude);
        Assert.Equal(7.7, dto.Longitude);
        Assert.Equal(GeocodingStatuses.Success, dto.GeocodingStatus);
        Assert.Equal(1, geocoder.Calls);
        Assert.Equal(0, router.Calls);
    }

    [Fact]
    public async Task UpdateCaseAddress_recomputes_selected_workshop_and_flags_stale()
    {
        var fixture = await SeedAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var shop = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Officina Vicina",
            45.05,
            7.70,
            SlotsJson(("slot-1", start, start.AddHours(1))));
        fixture.CaseFile.CarbodyshopId = shop.Id;
        fixture.CaseFile.WorkshopName = shop.Name;
        fixture.CaseFile.WorkshopDistanceKm = 4;
        fixture.CaseFile.WorkshopDurationMinutes = 10;
        fixture.CaseFile.AppointmentStartUtc = start;
        fixture.CaseFile.AppointmentEndUtc = start.AddHours(1);
        fixture.CaseFile.AppointmentSlotKey = "slot-1";
        await fixture.Db.SaveChangesAsync();

        var geocoder = new FakeGeocoder();
        var router = new FakeRouter
        {
            Handler = (_, _) => RouteResponse.Ok(28.5, 40),
        };

        var result = await UpdateCaseAddress.Handle(
            fixture.CaseFile.Id,
            new UpdateCaseAddressRequest("Via Lontana", "1", "Milano", "MI", "20121", "Italia"),
            fixture.Db,
            new TestUser("dev-operator"),
            geocoder,
            router,
            CancellationToken.None);

        var dto = Value<CaseDto>(result);
        Assert.True(dto.WorkshopSelectionStale);
        Assert.Equal(28.5, dto.WorkshopDistanceKm);
        Assert.Equal(40, dto.WorkshopDurationMinutes);

        router.Handler = (_, _) => RouteResponse.Ok(6.5, 15);
        var second = await UpdateCaseAddress.Handle(
            fixture.CaseFile.Id,
            new UpdateCaseAddressRequest("Via Vicina", "2", "Torino", "TO", "10121", "Italia"),
            fixture.Db,
            new TestUser("dev-operator"),
            geocoder,
            router,
            CancellationToken.None);
        var secondDto = Value<CaseDto>(second);
        Assert.False(secondDto.WorkshopSelectionStale);
        Assert.Equal(6.5, secondDto.WorkshopDistanceKm);
    }

    [Fact]
    public async Task UpdateCaseAddress_geocoding_failure_saves_address_and_marks_selection_stale()
    {
        var fixture = await SeedAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var shop = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Officina",
            45.05,
            7.70,
            SlotsJson(("slot-1", start, start.AddHours(1))));
        fixture.CaseFile.CarbodyshopId = shop.Id;
        fixture.CaseFile.AppointmentStartUtc = start;
        fixture.CaseFile.AppointmentEndUtc = start.AddHours(1);
        fixture.CaseFile.AppointmentSlotKey = "slot-1";
        await fixture.Db.SaveChangesAsync();

        var geocoder = new FakeGeocoder
        {
            Handler = _ => GeocodeResponse.NoMatch("Fake", "Address not found"),
        };

        var result = await UpdateCaseAddress.Handle(
            fixture.CaseFile.Id,
            new UpdateCaseAddressRequest("Via Inesistente", "999", "Torino", "TO", "10121", "Italia"),
            fixture.Db,
            new TestUser("dev-operator"),
            geocoder,
            new FakeRouter(),
            CancellationToken.None);

        var dto = Value<CaseDto>(result);
        Assert.Equal(GeocodingStatuses.NotFound, dto.GeocodingStatus);
        Assert.Null(dto.Latitude);
        Assert.True(dto.WorkshopSelectionStale);
        Assert.Equal("Via Inesistente", dto.AddressStreet);
    }

    [Fact]
    public async Task UpdateCaseAddress_rejects_closed_case()
    {
        var fixture = await SeedAsync();
        fixture.CaseFile.Status = CaseStatus.Closed;
        await fixture.Db.SaveChangesAsync();

        var result = await UpdateCaseAddress.Handle(
            fixture.CaseFile.Id,
            new UpdateCaseAddressRequest("Via Roma", "1", "Torino", "TO", "10121", "Italia"),
            fixture.Db,
            new TestUser("dev-operator"),
            new FakeGeocoder(),
            new FakeRouter(),
            CancellationToken.None);

        Assert.Equal(409, Status(result));
    }

    [Fact]
    public async Task ListCaseCarbodyshops_filters_by_insurance_active_and_driving_distance()
    {
        var fixture = await SeedAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var freeSlots = SlotsJson(
            ("slot-free", start, start.AddHours(1)),
            ("slot-occupied", start.AddHours(2), start.AddHours(3)));
        var near = await AddShopAsync(fixture.Db, fixture.Insurance, "Vicina", 45.01, 7.69, freeSlots);
        await AddShopAsync(fixture.Db, fixture.Insurance, "Lontana", 45.05, 7.69, freeSlots);
        await AddShopAsync(fixture.Db, fixture.OtherInsurance, "Altra Compagnia", 45.02, 7.69, freeSlots);
        await AddShopAsync(fixture.Db, fixture.Insurance, "Inattiva", 45.015, 7.69, freeSlots, isActive: false);
        var unavailable = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Senza Slot",
            45.03,
            7.69,
            SlotsJson(("past-slot", DateTime.UtcNow.AddDays(-2), DateTime.UtcNow.AddDays(-2).AddHours(1))));

        var otherCase = new CaseFile
        {
            ExternalRef = "AXA-OTHER",
            InsuranceId = fixture.Insurance.Id,
            FirstName = "Anna",
            LastName = "Rossi",
            Phone = "+393330000002",
            Status = CaseStatus.Closed,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        fixture.Db.Cases.Add(otherCase);
        await fixture.Db.SaveChangesAsync();
        fixture.Db.CarbodyshopAppointments.Add(new CarbodyshopAppointment
        {
            CarbodyshopId = near.Id,
            CaseId = otherCase.Id,
            SlotKey = "slot-occupied",
            SlotStartUtc = start.AddHours(2),
            SlotEndUtc = start.AddHours(3),
            CreatedAtUtc = DateTime.UtcNow,
        });
        await fixture.Db.SaveChangesAsync();

        var router = new FakeRouter
        {
            Handler = (_, destination) => destination.Latitude switch
            {
                < 45.012 => RouteResponse.Ok(5, 10),
                < 45.025 => RouteResponse.Ok(3, 7),
                < 45.04 => RouteResponse.Ok(8, 18),
                _ => RouteResponse.Ok(25, 35),
            },
        };

        var result = await ListCaseCarbodyshops.Handle(
            fixture.CaseFile.Id,
            fixture.Db,
            new TestUser("dev-operator"),
            new FakeGeocoder(),
            router,
            CancellationToken.None);

        var response = Value<CaseCarbodyshopsResponse>(result);
        Assert.Equal(20, response.MaxDistanceKm);
        Assert.Equal(2, response.Carbodyshops.Count);
        Assert.Equal("Vicina", response.Carbodyshops[0].Name);
        Assert.Equal(5, response.Carbodyshops[0].DistanceKm);
        Assert.Equal(10, response.Carbodyshops[0].DurationMinutes);
        Assert.True(response.Carbodyshops[0].IsAvailable);
        Assert.Equal("slot-free", response.Carbodyshops[0].Slots.Single(x => x.Key == "slot-free").Key);
        Assert.False(response.Carbodyshops[0].Slots.Single(x => x.Key == "slot-occupied").Available);
        Assert.Equal("Senza Slot", response.Carbodyshops[1].Name);
        Assert.Equal(unavailable.Id, response.Carbodyshops[1].Id);
        Assert.False(response.Carbodyshops[1].IsAvailable);
        Assert.DoesNotContain(response.Carbodyshops, x => x.Name == "Lontana");
        Assert.DoesNotContain(response.Carbodyshops, x => x.Name == "Altra Compagnia");
        Assert.DoesNotContain(response.Carbodyshops, x => x.Name == "Inattiva");
    }

    [Fact]
    public async Task ListCaseCarbodyshops_geocodes_legacy_address_and_reports_routing_failures()
    {
        var fixture = await SeedAsync(withCustomerCoordinates: false);
        fixture.CaseFile.GeocodingStatus = null;
        await fixture.Db.SaveChangesAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Officina",
            45.05,
            7.70,
            SlotsJson(("slot-1", start, start.AddHours(1))));

        var geocoder = new FakeGeocoder();
        var router = new FakeRouter
        {
            Handler = (_, _) => RouteResponse.Fail("OSRM down"),
        };

        var result = await ListCaseCarbodyshops.Handle(
            fixture.CaseFile.Id,
            fixture.Db,
            new TestUser("dev-operator"),
            geocoder,
            router,
            CancellationToken.None);

        var response = Value<CaseCarbodyshopsResponse>(result);
        Assert.Equal(1, geocoder.Calls);
        Assert.Equal(45.0703, response.CustomerLatitude);
        Assert.Empty(response.Carbodyshops);
        Assert.Contains("routing_failed", response.Warnings);
    }

    [Fact]
    public async Task StageCaseCarbodyshop_stages_and_overwrites_without_creating_reservations()
    {
        var fixture = await SeedAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var shop = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Officina",
            45.05,
            7.70,
            SlotsJson(
                ("slot-1", start, start.AddHours(1)),
                ("slot-2", start.AddHours(2), start.AddHours(3))));
        var router = new FakeRouter { Handler = (_, _) => RouteResponse.Ok(6.4, 14) };

        var result = await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id,
            new StageCarbodyshopRequest(shop.Id, "slot-1"),
            fixture.Db,
            new TestUser("dev-operator"),
            new FakeGeocoder(),
            router,
            CancellationToken.None);

        var dto = Value<CaseDto>(result);
        Assert.Equal(shop.Id, dto.CarbodyshopId);
        Assert.Equal("Officina", dto.WorkshopName);
        Assert.Equal(6.4, dto.WorkshopDistanceKm);
        Assert.Equal(14, dto.WorkshopDurationMinutes);
        Assert.Equal("slot-1", dto.AppointmentSlotKey);
        Assert.Equal(start, dto.AppointmentStartUtc);
        Assert.Equal(start.AddHours(1), dto.AppointmentEndUtc);
        Assert.False(dto.WorkshopSelectionStale);
        Assert.Empty(await fixture.Db.CarbodyshopAppointments.ToListAsync());

        var second = await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id,
            new StageCarbodyshopRequest(shop.Id, "slot-2"),
            fixture.Db,
            new TestUser("dev-operator"),
            new FakeGeocoder(),
            router,
            CancellationToken.None);
        var secondDto = Value<CaseDto>(second);
        Assert.Equal("slot-2", secondDto.AppointmentSlotKey);
        Assert.Equal(start.AddHours(2), secondDto.AppointmentStartUtc);
        Assert.Empty(await fixture.Db.CarbodyshopAppointments.ToListAsync());

        var cleared = await StageCaseCarbodyshop.Clear(
            fixture.CaseFile.Id,
            fixture.Db,
            new TestUser("dev-operator"),
            CancellationToken.None);
        var clearedDto = Value<CaseDto>(cleared);
        Assert.Null(clearedDto.CarbodyshopId);
        Assert.Null(clearedDto.AppointmentSlotKey);
        Assert.Null(clearedDto.WorkshopDistanceKm);
    }

    [Fact]
    public async Task StageCaseCarbodyshop_rejects_invalid_choices_and_closed_cases()
    {
        var fixture = await SeedAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var shop = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Officina",
            45.05,
            7.70,
            SlotsJson(
                ("slot-1", start, start.AddHours(1)),
                ("past", DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(-1))));
        var otherShop = await AddShopAsync(
            fixture.Db,
            fixture.OtherInsurance,
            "Altra",
            45.05,
            7.70,
            SlotsJson(("slot-1", start, start.AddHours(1))));
        var inactiveShop = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Inattiva",
            45.05,
            7.70,
            SlotsJson(("slot-1", start, start.AddHours(1))),
            isActive: false);

        var geocoder = new FakeGeocoder();
        var router = new FakeRouter();
        var user = new TestUser("dev-operator");

        Assert.Equal(400, Status(await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id, new StageCarbodyshopRequest(shop.Id, "missing"),
            fixture.Db, user, geocoder, router, CancellationToken.None)));
        Assert.Equal(400, Status(await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id, new StageCarbodyshopRequest(shop.Id, "past"),
            fixture.Db, user, geocoder, router, CancellationToken.None)));
        Assert.Equal(400, Status(await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id, new StageCarbodyshopRequest(otherShop.Id, "slot-1"),
            fixture.Db, user, geocoder, router, CancellationToken.None)));
        Assert.Equal(400, Status(await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id, new StageCarbodyshopRequest(inactiveShop.Id, "slot-1"),
            fixture.Db, user, geocoder, router, CancellationToken.None)));

        router.Handler = (_, _) => RouteResponse.Ok(35, 50);
        Assert.Equal(400, Status(await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id, new StageCarbodyshopRequest(shop.Id, "slot-1"),
            fixture.Db, user, geocoder, router, CancellationToken.None)));

        fixture.CaseFile.Status = CaseStatus.Closed;
        await fixture.Db.SaveChangesAsync();
        Assert.Equal(409, Status(await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id, new StageCarbodyshopRequest(shop.Id, "slot-1"),
            fixture.Db, user, geocoder, router, CancellationToken.None)));
    }

    [Fact]
    public async Task WrapUp_channeled_requires_selection_and_closes_with_reservation()
    {
        var fixture = await SeedAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var shop = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Officina",
            45.05,
            7.70,
            SlotsJson(("slot-1", start, start.AddHours(1))));
        var user = new TestUser("dev-operator");
        var workState = new OperatorWorkState(new InMemorySharedStateStore());

        var missing = await WrapUpCase.Handle(
            fixture.CaseFile.Id,
            new WrapUpRequest("DecisionTaken", null, null, "Channeled", null, null, null, null, null),
            fixture.Db,
            user,
            workState,
            CancellationToken.None);
        Assert.Equal(400, Status(missing));

        await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id,
            new StageCarbodyshopRequest(shop.Id, "slot-1"),
            fixture.Db,
            user,
            new FakeGeocoder(),
            new FakeRouter(),
            CancellationToken.None);

        var result = await WrapUpCase.Handle(
            fixture.CaseFile.Id,
            new WrapUpRequest("DecisionTaken", null, null, "Channeled", null, null, null, null, null),
            fixture.Db,
            user,
            workState,
            CancellationToken.None);

        var dto = Value<CaseDto>(result);
        Assert.Equal("Closed", dto.Status);
        Assert.Equal("Channeled", dto.Outcome);
        Assert.Equal("slot-1", dto.AppointmentSlotKey);
        var appointment = await fixture.Db.CarbodyshopAppointments.SingleAsync();
        Assert.Equal(fixture.CaseFile.Id, appointment.CaseId);
        Assert.Equal(shop.Id, appointment.CarbodyshopId);
    }

    [Fact]
    public async Task WrapUp_channeled_rejects_overlapping_booking_and_keeps_case_open()
    {
        var fixture = await SeedAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var shop = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Officina",
            45.05,
            7.70,
            SlotsJson(
                ("slot-1", start, start.AddHours(1)),
                ("slot-2", start.AddHours(2), start.AddHours(3))));
        var otherCase = new CaseFile
        {
            ExternalRef = "AXA-OTHER",
            InsuranceId = fixture.Insurance.Id,
            FirstName = "Anna",
            LastName = "Rossi",
            Phone = "+393330000002",
            Status = CaseStatus.Closed,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        fixture.Db.Cases.Add(otherCase);
        await fixture.Db.SaveChangesAsync();

        var user = new TestUser("dev-operator");
        var workState = new OperatorWorkState(new InMemorySharedStateStore());
        await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id,
            new StageCarbodyshopRequest(shop.Id, "slot-1"),
            fixture.Db,
            user,
            new FakeGeocoder(),
            new FakeRouter(),
            CancellationToken.None);

        // Simulate a competing operator winning the slot after staging but
        // before the losing operator submits wrap-up.
        fixture.Db.CarbodyshopAppointments.Add(new CarbodyshopAppointment
        {
            CarbodyshopId = shop.Id,
            CaseId = otherCase.Id,
            SlotKey = "overlap",
            SlotStartUtc = start.AddMinutes(30),
            SlotEndUtc = start.AddHours(1).AddMinutes(30),
            CreatedAtUtc = DateTime.UtcNow,
        });
        await fixture.Db.SaveChangesAsync();

        var conflict = await WrapUpCase.Handle(
            fixture.CaseFile.Id,
            new WrapUpRequest("DecisionTaken", null, null, "Channeled", null, null, null, null, null),
            fixture.Db,
            user,
            workState,
            CancellationToken.None);

        Assert.Equal(409, Status(conflict));
        var stored = await fixture.Db.Cases.AsNoTracking().SingleAsync(x => x.Id == fixture.CaseFile.Id);
        Assert.Equal(CaseStatus.InProgress, stored.Status);
        Assert.Null(stored.Outcome);
        Assert.Equal(1, await fixture.Db.CarbodyshopAppointments.CountAsync(x => x.CarbodyshopId == shop.Id));

        // The operator can choose another non-overlapping slot and close.
        await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id,
            new StageCarbodyshopRequest(shop.Id, "slot-2"),
            fixture.Db,
            user,
            new FakeGeocoder(),
            new FakeRouter(),
            CancellationToken.None);
        var success = await WrapUpCase.Handle(
            fixture.CaseFile.Id,
            new WrapUpRequest("DecisionTaken", null, null, "Channeled", null, null, null, null, null),
            fixture.Db,
            user,
            workState,
            CancellationToken.None);
        var dto = Value<CaseDto>(success);
        Assert.Equal("Closed", dto.Status);
        Assert.Equal("slot-2", dto.AppointmentSlotKey);
    }

    [Fact]
    public async Task WrapUp_channeled_rejects_inactive_workshop_and_past_slot()
    {
        var fixture = await SeedAsync();
        var start = DateTime.UtcNow.AddDays(1).Date.AddHours(9);
        var shop = await AddShopAsync(
            fixture.Db,
            fixture.Insurance,
            "Officina",
            45.05,
            7.70,
            SlotsJson(("slot-1", start, start.AddHours(1))));
        var user = new TestUser("dev-operator");
        var workState = new OperatorWorkState(new InMemorySharedStateStore());
        await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id,
            new StageCarbodyshopRequest(shop.Id, "slot-1"),
            fixture.Db,
            user,
            new FakeGeocoder(),
            new FakeRouter(),
            CancellationToken.None);

        shop.IsActive = false;
        await fixture.Db.SaveChangesAsync();
        var inactive = await WrapUpCase.Handle(
            fixture.CaseFile.Id,
            new WrapUpRequest("DecisionTaken", null, null, "Channeled", null, null, null, null, null),
            fixture.Db,
            user,
            workState,
            CancellationToken.None);
        Assert.Equal(400, Status(inactive));

        shop.IsActive = true;
        fixture.CaseFile.AppointmentStartUtc = DateTime.UtcNow.AddHours(-3);
        fixture.CaseFile.AppointmentEndUtc = DateTime.UtcNow.AddHours(-2);
        fixture.CaseFile.AppointmentAtUtc = fixture.CaseFile.AppointmentStartUtc;
        shop.SlotsJson = SlotsJson((
            "slot-1",
            fixture.CaseFile.AppointmentStartUtc.Value,
            fixture.CaseFile.AppointmentEndUtc.Value));
        await fixture.Db.SaveChangesAsync();
        var past = await WrapUpCase.Handle(
            fixture.CaseFile.Id,
            new WrapUpRequest("DecisionTaken", null, null, "Channeled", null, null, null, null, null),
            fixture.Db,
            user,
            workState,
            CancellationToken.None);
        Assert.Equal(400, Status(past));
    }

    [Fact]
    public async Task Closed_case_rejects_mutations()
    {
        var fixture = await SeedAsync();
        fixture.CaseFile.Status = CaseStatus.Closed;
        fixture.CaseFile.Outcome = CaseOutcome.NotChanneled;
        await fixture.Db.SaveChangesAsync();
        var user = new TestUser("dev-operator");

        Assert.Equal(409, Status(await UpdateCaseAddress.Handle(
            fixture.CaseFile.Id,
            new UpdateCaseAddressRequest("Via Roma", "1", "Torino", "TO", "10121", "Italia"),
            fixture.Db, user, new FakeGeocoder(), new FakeRouter(), CancellationToken.None)));
        Assert.Equal(409, Status(await StageCaseCarbodyshop.Stage(
            fixture.CaseFile.Id, new StageCarbodyshopRequest(1, "slot-1"),
            fixture.Db, user, new FakeGeocoder(), new FakeRouter(), CancellationToken.None)));
        Assert.Equal(409, Status(await WrapUpCase.Handle(
            fixture.CaseFile.Id,
            new WrapUpRequest("DecisionTaken", null, null, "Channeled", null, null, null, null, null),
            fixture.Db, user, new OperatorWorkState(new InMemorySharedStateStore()), CancellationToken.None)));
        Assert.Equal(409, Status(await CreateCaseNote.Handle(
            fixture.CaseFile.Id,
            new CreateCaseNoteRequest("Note", "Internal"),
            fixture.Db, user, CancellationToken.None)));
        Assert.Equal(409, Status(await SetClaimNumber.Handle(
            fixture.CaseFile.Id,
            new SetClaimNumberRequest("SN-1"),
            fixture.Db, user, CancellationToken.None)));
    }
}
