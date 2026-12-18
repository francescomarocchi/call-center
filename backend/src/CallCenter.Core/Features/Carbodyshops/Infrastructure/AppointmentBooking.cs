using System.Data;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CallCenter.Core.Features.Carbodyshops.Infrastructure;

/// <summary>
/// Authoritative appointment exclusivity check + reservation insert.
/// On MySQL it relies on an explicit transaction started by the caller:
/// 1. locks the carbodyshop row with SELECT ... FOR UPDATE (serializes closes
///    for the same workshop),
/// 2. checks overlapping reservations with a locking read,
/// 3. inserts a reservation row protected by a unique index
///    (carbodyshop_id, slot_start_utc, slot_end_utc) and unique case_id.
/// On the EF InMemory provider used by unit tests the same overlap predicate is
/// checked without raw SQL.
/// </summary>
public static class AppointmentBooking
{
    public static async Task<bool> TryBookAsync(
        CallCenterDbContext db,
        int carbodyshopId,
        int caseId,
        string slotKey,
        DateTime slotStartUtc,
        DateTime slotEndUtc,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var start = CarbodyshopSlots.NormalizeUtc(slotStartUtc);
        var end = CarbodyshopSlots.NormalizeUtc(slotEndUtc);

        if (db.Database.IsRelational())
        {
            await LockWorkshopAndCheckOverlapAsync(
                db, carbodyshopId, start, end, ct);
        }
        else
        {
            var hasOverlap = await db.CarbodyshopAppointments.AnyAsync(
                x =>
                    x.CarbodyshopId == carbodyshopId &&
                    x.SlotStartUtc < end &&
                    x.SlotEndUtc > start,
                ct);
            if (hasOverlap)
            {
                return false;
            }
        }

        db.CarbodyshopAppointments.Add(new CarbodyshopAppointment
        {
            CarbodyshopId = carbodyshopId,
            CaseId = caseId,
            SlotKey = slotKey,
            SlotStartUtc = start,
            SlotEndUtc = end,
            CreatedAtUtc = nowUtc,
        });
        return true;
    }

    private static async Task LockWorkshopAndCheckOverlapAsync(
        CallCenterDbContext db,
        int carbodyshopId,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        var transaction = db.Database.CurrentTransaction?.GetDbTransaction();

        await using (var lockCommand = connection.CreateCommand())
        {
            lockCommand.Transaction = transaction;
            lockCommand.CommandText = "SELECT id FROM carbodyshops WHERE id = @id FOR UPDATE";
            AddParameter(lockCommand, "@id", carbodyshopId);
            var found = await lockCommand.ExecuteScalarAsync(ct);
            if (found is null || found is DBNull)
            {
                throw new InvalidOperationException("Carbodyshop no longer exists.");
            }
        }

        await using (var overlapCommand = connection.CreateCommand())
        {
            overlapCommand.Transaction = transaction;
            overlapCommand.CommandText =
                "SELECT id FROM carbodyshop_appointments " +
                "WHERE carbodyshop_id = @shopId " +
                "AND slot_start_utc < @endUtc AND slot_end_utc > @startUtc " +
                "LIMIT 1 FOR UPDATE";
            AddParameter(overlapCommand, "@shopId", carbodyshopId);
            AddParameter(overlapCommand, "@startUtc", startUtc);
            AddParameter(overlapCommand, "@endUtc", endUtc);
            var existing = await overlapCommand.ExecuteScalarAsync(ct);
            if (existing is not null && existing is not DBNull)
            {
                throw new AppointmentSlotConflictException();
            }
        }
    }

    private static void AddParameter(System.Data.Common.DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value is DateTime dt ? CarbodyshopSlots.NormalizeUtc(dt) : value;
        command.Parameters.Add(parameter);
    }
}

public sealed class AppointmentSlotConflictException : Exception
{
    public AppointmentSlotConflictException()
        : base("The selected appointment slot overlaps an existing booking.")
    {
    }
}
