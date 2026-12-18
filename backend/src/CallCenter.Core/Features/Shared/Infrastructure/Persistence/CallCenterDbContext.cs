using CallCenter.Core.Features.Auth.Domain;
using CallCenter.Core.Features.Carbodyshops.Domain;
using CallCenter.Core.Features.Cases.Domain;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Insurances.Domain;
using CallCenter.Core.Features.Settings.Domain;
using CallCenter.Core.Features.Shared.Domain;
using CallCenter.Core.Features.Shared.Infrastructure.State;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Core.Features.Shared.Infrastructure.Persistence;

public sealed class CallCenterDbContext(DbContextOptions<CallCenterDbContext> options) : DbContext(options)
{
    public DbSet<Insurance> Insurances => Set<Insurance>();
    public DbSet<Operator> Operators => Set<Operator>();
    public DbSet<OperatorExtension> OperatorExtensions => Set<OperatorExtension>();
    public DbSet<CaseFile> Cases => Set<CaseFile>();
    public DbSet<CaseNote> CaseNotes => Set<CaseNote>();
    public DbSet<CaseCallback> CaseCallbacks => Set<CaseCallback>();
    public DbSet<Carbodyshop> Carbodyshops => Set<Carbodyshop>();
    public DbSet<CarbodyshopInsurance> CarbodyshopInsurances => Set<CarbodyshopInsurance>();
    public DbSet<CarbodyshopAppointment> CarbodyshopAppointments => Set<CarbodyshopAppointment>();
    public DbSet<CallRecord> CallRecords => Set<CallRecord>();
    public DbSet<CallSegment> CallSegments => Set<CallSegment>();
    public DbSet<AppSettings> AppSettings => Set<AppSettings>();
    public DbSet<SharedStateRow> SharedStateEntries => Set<SharedStateRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SharedStateRow>(entity =>
        {
            entity.ToTable("shared_state");
            entity.HasKey(x => x.Key);
            entity.Property(x => x.Key)
                .HasColumnName("state_key")
                .HasMaxLength(255)
                .IsRequired();
            entity.Property(x => x.Value)
                .HasColumnName("value")
                .HasColumnType("longtext")
                .IsRequired();
            entity.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
            entity.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            entity.HasIndex(x => x.ExpiresAtUtc);
        });

        modelBuilder.Entity<Insurance>(entity =>
        {
            entity.ToTable("insurances");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(128).IsRequired();
            entity.Property(x => x.ContactPhone).HasMaxLength(32);
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<AppSettings>(entity =>
        {
            entity.ToTable("app_settings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CallWindowTimeZone).HasMaxLength(64).IsRequired();
            entity.Property(x => x.DefaultMaxAttempts).HasDefaultValue(AppDefaults.MaxAttempts);
            entity.Property(x => x.WrapUpSeconds).HasDefaultValue(AppDefaults.WrapUpSeconds);
            entity.Property(x => x.CallbackReminderMinutes).HasDefaultValue(AppDefaults.CallbackReminderMinutes);
            entity.Property(x => x.CallbackWarningMinutes).HasDefaultValue(AppDefaults.CallbackWarningMinutes);
            entity.Property(x => x.CallbackUrgentMinutes).HasDefaultValue(AppDefaults.CallbackUrgentMinutes);
            entity.Property(x => x.CallbackBannerRefreshSeconds).HasDefaultValue(AppDefaults.CallbackBannerRefreshSeconds);
            entity.Property(x => x.CallbackReminderRefreshSeconds).HasDefaultValue(AppDefaults.CallbackReminderRefreshSeconds);
            entity.Property(x => x.AgendaRefreshSeconds).HasDefaultValue(AppDefaults.AgendaRefreshSeconds);
            entity.Property(x => x.CallbackListHorizonHours).HasDefaultValue(AppDefaults.CallbackListHorizonHours);
            entity.Property(x => x.CallbackListLimit).HasDefaultValue(AppDefaults.CallbackListLimit);
            entity.Property(x => x.ListPageSize).HasDefaultValue(AppDefaults.ListPageSize);
            entity.Property(x => x.ListMaxPageSize).HasDefaultValue(AppDefaults.ListMaxPageSize);
            entity.Property(x => x.CaseSearchMinChars).HasDefaultValue(AppDefaults.CaseSearchMinChars);
            entity.Property(x => x.CaseSearchLimit).HasDefaultValue(AppDefaults.CaseSearchLimit);
            entity.Property(x => x.CaseNotesLimit).HasDefaultValue(AppDefaults.CaseNotesLimit);
            entity.Property(x => x.WorkshopMaxDistanceKm)
                .HasDefaultValue(AppDefaults.WorkshopMaxDistanceKm);
        });

        modelBuilder.Entity<Operator>(entity =>
        {
            entity.ToTable("operators");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CognitoSub).HasMaxLength(128).IsRequired();
            entity.Property(x => x.DisplayName).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(256);
            entity.Property(x => x.IsPaused).HasDefaultValue(false);
            entity.HasIndex(x => x.CognitoSub).IsUnique();
            entity.HasOne(x => x.Insurance)
                .WithMany(x => x.Operators)
                .HasForeignKey(x => x.InsuranceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OperatorExtension>(entity =>
        {
            entity.ToTable("operator_extensions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Extension).HasMaxLength(16).IsRequired();
            entity.HasIndex(x => new { x.OperatorId, x.ValidToUtc });
            entity.HasOne(x => x.Operator)
                .WithMany(x => x.Extensions)
                .HasForeignKey(x => x.OperatorId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CaseFile>(entity =>
        {
            entity.ToTable("cases");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ExternalRef).HasMaxLength(64);
            entity.Property(x => x.FirstName).HasMaxLength(128).IsRequired();
            entity.Property(x => x.LastName).HasMaxLength(128).IsRequired();
            entity.Property(x => x.TaxCode).HasMaxLength(32);
            entity.Property(x => x.Phone).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(256);
            entity.Property(x => x.Address).HasMaxLength(256);
            entity.Property(x => x.AddressStreet).HasMaxLength(256);
            entity.Property(x => x.AddressHouseNumber).HasMaxLength(32);
            entity.Property(x => x.AddressCity).HasMaxLength(128);
            entity.Property(x => x.AddressProvince).HasMaxLength(64);
            entity.Property(x => x.AddressPostalCode).HasMaxLength(16);
            entity.Property(x => x.AddressCountry).HasMaxLength(64);
            entity.Property(x => x.GeocodingProvider).HasMaxLength(32);
            entity.Property(x => x.GeocodingAccuracy).HasMaxLength(64);
            entity.Property(x => x.GeocodingStatus).HasMaxLength(24);
            entity.Property(x => x.GeocodingError).HasMaxLength(300);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.State).HasConversion<string>().HasMaxLength(24)
                .HasDefaultValue(CaseState.NewContact);
            entity.Property(x => x.ClaimStatus).HasConversion<string>().HasMaxLength(16)
                .HasDefaultValue(ClaimStatus.NotOpen);
            entity.Property(x => x.ClaimLevel).HasDefaultValue(1);
            entity.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.ClaimNumber).HasMaxLength(AppLimits.MaxClaimNumberLength);
            entity.Property(x => x.ClaimType).HasMaxLength(AppLimits.MaxClaimNumberLength);
            entity.Property(x => x.Plate).HasMaxLength(16);
            entity.Property(x => x.WorkshopName).HasMaxLength(128);
            entity.Property(x => x.WorkshopAddress).HasMaxLength(256);
            entity.Property(x => x.AppointmentSlotKey).HasMaxLength(64);
            entity.Property(x => x.WorkshopSelectionStale).HasDefaultValue(false);
            entity.Property(x => x.OutcomeSubstate).HasMaxLength(AppLimits.MaxSubstateLength);
            entity.HasIndex(x => x.ExternalRef).IsUnique();
            entity.HasIndex(x => new { x.InsuranceId, x.Status });
            entity.HasIndex(x => new { x.InsuranceId, x.State });
            entity.HasIndex(x => new { x.InsuranceId, x.ClaimStatus });
            entity.HasIndex(x => x.DueAtUtc);
            entity.HasIndex(x => x.LockedByOperatorId);
            entity.HasOne(x => x.Insurance)
                .WithMany(x => x.Cases)
                .HasForeignKey(x => x.InsuranceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.AssignedOperator)
                .WithMany()
                .HasForeignKey(x => x.AssignedOperatorId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.LockedByOperator)
                .WithMany()
                .HasForeignKey(x => x.LockedByOperatorId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasIndex(x => x.CarbodyshopId);
            entity.HasOne(x => x.Carbodyshop)
                .WithMany()
                .HasForeignKey(x => x.CarbodyshopId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Carbodyshop>(entity =>
        {
            entity.ToTable("carbodyshops");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(128).IsRequired();
            entity.Property(x => x.ContactName).HasMaxLength(128);
            entity.Property(x => x.ContactPhone).HasMaxLength(AppLimits.MaxPhoneLength);
            entity.Property(x => x.ContactEmail).HasMaxLength(256);
            entity.Property(x => x.Street).HasMaxLength(256).IsRequired();
            entity.Property(x => x.HouseNumber).HasMaxLength(32);
            entity.Property(x => x.City).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Province).HasMaxLength(64);
            entity.Property(x => x.PostalCode).HasMaxLength(16);
            entity.Property(x => x.Country).HasMaxLength(64).IsRequired();
            entity.Property(x => x.GeocodingProvider).HasMaxLength(32);
            entity.Property(x => x.GeocodingAccuracy).HasMaxLength(64);
            entity.Property(x => x.GeocodingStatus).HasMaxLength(24).IsRequired();
            entity.Property(x => x.GeocodingError).HasMaxLength(300);
            entity.Property(x => x.Notes).HasMaxLength(AppLimits.MaxNoteLength);
            entity.Property(x => x.SlotsJson)
                .HasColumnName("slots")
                .HasColumnType("json")
                .IsRequired();
            entity.Property(x => x.IsActive).HasDefaultValue(true);
            entity.HasIndex(x => x.Name);
        });

        modelBuilder.Entity<CarbodyshopInsurance>(entity =>
        {
            entity.ToTable("carbodyshop_insurances");
            entity.HasKey(x => new { x.CarbodyshopId, x.InsuranceId });
            entity.HasIndex(x => x.InsuranceId);
            entity.HasOne(x => x.Carbodyshop)
                .WithMany(x => x.Insurances)
                .HasForeignKey(x => x.CarbodyshopId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Insurance)
                .WithMany()
                .HasForeignKey(x => x.InsuranceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CarbodyshopAppointment>(entity =>
        {
            entity.ToTable("carbodyshop_appointments");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SlotKey).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.CaseId).IsUnique();
            entity.HasIndex(x => new { x.CarbodyshopId, x.SlotStartUtc, x.SlotEndUtc }).IsUnique();
            entity.HasIndex(x => new { x.CarbodyshopId, x.SlotEndUtc, x.SlotStartUtc });
            entity.HasOne(x => x.Carbodyshop)
                .WithMany(x => x.Appointments)
                .HasForeignKey(x => x.CarbodyshopId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Case)
                .WithMany()
                .HasForeignKey(x => x.CaseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CaseNote>(entity =>
        {
            entity.ToTable("case_notes");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Body).HasMaxLength(CaseNote.MaxBodyLength).IsRequired();
            entity.Property(x => x.Visibility).HasConversion<string>().HasMaxLength(16)
                .HasDefaultValue(CaseNoteVisibility.Internal);
            entity.HasIndex(x => new { x.CaseId, x.CreatedAtUtc });
            entity.HasOne(x => x.Case)
                .WithMany()
                .HasForeignKey(x => x.CaseId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Author)
                .WithMany()
                .HasForeignKey(x => x.AuthorOperatorId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CaseCallback>(entity =>
        {
            entity.ToTable("case_callbacks");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Note).HasMaxLength(AppLimits.MaxNoteLength);
            entity.HasIndex(x => new { x.CaseId, x.CreatedAtUtc });
            entity.HasIndex(x => new { x.CaseId, x.SupersededAtUtc, x.DeletedAtUtc });
            entity.HasOne(x => x.Case)
                .WithMany(x => x.Callbacks)
                .HasForeignKey(x => x.CaseId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Call)
                .WithMany()
                .HasForeignKey(x => x.CallId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.CreatedByOperator)
                .WithMany()
                .HasForeignKey(x => x.CreatedByOperatorId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.DeletedByOperator)
                .WithMany()
                .HasForeignKey(x => x.DeletedByOperatorId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CallRecord>(entity =>
        {
            entity.ToTable("call_records");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Direction).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Disposition).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.Summary).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.SummaryReason).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.SummaryNote).HasMaxLength(AppLimits.MaxNoteLength);
            entity.Property(x => x.Phone).HasMaxLength(AppLimits.MaxPhoneLength).IsRequired();
            entity.Property(x => x.Extension).HasMaxLength(16);
            entity.Property(x => x.QueueDn).HasMaxLength(32);
            entity.Property(x => x.TerminationReason).HasMaxLength(512);
            entity.Property(x => x.ThreeCxHistoryId).HasMaxLength(64);
            entity.Property(x => x.Error).HasMaxLength(512);
            entity.HasIndex(x => new { x.InsuranceId, x.StartedAtUtc });
            entity.HasIndex(x => new { x.CaseId, x.StartedAtUtc });
            entity.HasIndex(x => x.ThreeCxCallId);
            entity.HasIndex(x => x.ThreeCxHistoryId);
            entity.HasOne(x => x.Case)
                .WithMany()
                .HasForeignKey(x => x.CaseId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.Operator)
                .WithMany()
                .HasForeignKey(x => x.OperatorId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.Insurance)
                .WithMany()
                .HasForeignKey(x => x.InsuranceId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<CallSegment>(entity =>
        {
            entity.ToTable("call_segments");
            entity.HasKey(x => x.CdrId);
            entity.Property(x => x.CdrId).HasMaxLength(64);
            entity.Property(x => x.MainCallHistoryId).HasMaxLength(64);
            entity.Property(x => x.CallHistoryId).HasMaxLength(64);
            entity.Property(x => x.CallType).HasMaxLength(32);
            entity.Property(x => x.Direction).HasMaxLength(32);
            entity.Property(x => x.Status).HasMaxLength(32);
            entity.Property(x => x.SourceDn).HasMaxLength(32);
            entity.Property(x => x.DestinationDn).HasMaxLength(32);
            entity.Property(x => x.SourceCallerId).HasMaxLength(64);
            entity.Property(x => x.DestinationCallerId).HasMaxLength(64);
            entity.Property(x => x.Reason).HasMaxLength(1024);
            entity.HasIndex(x => x.MainCallHistoryId);
            entity.HasIndex(x => new { x.CallRecordId, x.StartedAtUtc });
            entity.HasIndex(x => x.StartedAtUtc);
            entity.HasOne(x => x.CallRecord)
                .WithMany(x => x.Segments)
                .HasForeignKey(x => x.CallRecordId)
                .OnDelete(DeleteBehavior.SetNull);
        });

    }
}
