using CallCenter.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace CallCenter.Api.Infrastructure.Persistence;

public sealed class CallCenterDbContext(DbContextOptions<CallCenterDbContext> options) : DbContext(options)
{
    public DbSet<Insurance> Insurances => Set<Insurance>();
    public DbSet<Operator> Operators => Set<Operator>();
    public DbSet<OperatorExtension> OperatorExtensions => Set<OperatorExtension>();
    public DbSet<CaseFile> Cases => Set<CaseFile>();
    public DbSet<RoutingDecision> RoutingDecisions => Set<RoutingDecision>();
    public DbSet<CallRecord> CallRecords => Set<CallRecord>();
    public DbSet<CallflowSession> CallflowSessions => Set<CallflowSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Insurance>(entity =>
        {
            entity.ToTable("insurances");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<Operator>(entity =>
        {
            entity.ToTable("operators");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CognitoSub).HasMaxLength(128).IsRequired();
            entity.Property(x => x.DisplayName).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(256);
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
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16);
            entity.HasIndex(x => x.ExternalRef).IsUnique();
            entity.HasIndex(x => new { x.InsuranceId, x.Status });
            entity.HasOne(x => x.Insurance)
                .WithMany(x => x.Cases)
                .HasForeignKey(x => x.InsuranceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.AssignedOperator)
                .WithMany()
                .HasForeignKey(x => x.AssignedOperatorId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<RoutingDecision>(entity =>
        {
            entity.ToTable("routing_decisions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CallerPhone).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Did).HasMaxLength(32);
            entity.Property(x => x.Extension).HasMaxLength(16);
            entity.Property(x => x.Reason).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.Error).HasMaxLength(512);
            entity.HasIndex(x => x.CreatedAtUtc);
            entity.HasIndex(x => x.CallerPhone);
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

        modelBuilder.Entity<CallRecord>(entity =>
        {
            entity.ToTable("call_records");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Direction).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Phone).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Extension).HasMaxLength(16);
            entity.Property(x => x.Error).HasMaxLength(512);
            entity.HasIndex(x => new { x.InsuranceId, x.StartedAtUtc });
            entity.HasIndex(x => new { x.CaseId, x.StartedAtUtc });
            entity.HasIndex(x => x.ThreeCxCallId);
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

        modelBuilder.Entity<CallflowSession>(entity =>
        {
            entity.ToTable("callflow_sessions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CallflowCallId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.CallerNumber).HasMaxLength(32).IsRequired();
            entity.Property(x => x.CallerName).HasMaxLength(128);
            entity.Property(x => x.Did).HasMaxLength(32);
            entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
            entity.Property(x => x.ReasonCode).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Extension).HasMaxLength(16);
            entity.Property(x => x.EndReason).HasMaxLength(64);
            entity.HasIndex(x => x.CallflowCallId).IsUnique();
            entity.HasIndex(x => x.ReceivedAtUtc);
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
            entity.HasOne(x => x.CallRecord)
                .WithMany()
                .HasForeignKey(x => x.CallRecordId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
