using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Accruals;
using LeaveLedger.Domain.Auditing;
using LeaveLedger.Domain.Employees;
using LeaveLedger.Domain.Holidays;
using LeaveLedger.Domain.LeaveTypes;
using LeaveLedger.Domain.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LeaveLedger.Infrastructure.Persistence.Configurations;

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("Employees");
        builder.Property(e => e.EmployeeNumber).HasMaxLength(Employee.EmployeeNumberMaxLength).IsRequired();
        builder.Property(e => e.DisplayName).HasMaxLength(Employee.DisplayNameMaxLength).IsRequired();
        builder.Property(e => e.Email).HasMaxLength(Employee.EmailMaxLength).IsRequired();
        builder.Property(e => e.Department).HasMaxLength(Employee.DepartmentMaxLength).IsRequired();
        builder.HasIndex(e => e.EmployeeNumber).IsUnique();
        builder.HasIndex(e => e.Email).IsUnique();
    }
}

internal sealed class LeaveTypeConfiguration : IEntityTypeConfiguration<LeaveType>
{
    public void Configure(EntityTypeBuilder<LeaveType> builder)
    {
        builder.ToTable("LeaveTypes");
        builder.Property(t => t.Code).HasMaxLength(LeaveType.CodeMaxLength).IsRequired();
        builder.Property(t => t.Name).HasMaxLength(LeaveType.NameMaxLength).IsRequired();
        builder.ComplexProperty(t => t.Rules);
        builder.HasIndex(t => t.Code).IsUnique();
    }
}

internal sealed class PublicHolidayConfiguration : IEntityTypeConfiguration<PublicHoliday>
{
    public void Configure(EntityTypeBuilder<PublicHoliday> builder)
    {
        builder.ToTable("Holidays");
        builder.Property(h => h.Name).HasMaxLength(PublicHoliday.NameMaxLength).IsRequired();
        builder.HasIndex(h => h.Date).IsUnique();
    }
}

internal sealed class LeaveAccountConfiguration : IEntityTypeConfiguration<LeaveAccount>
{
    public void Configure(EntityTypeBuilder<LeaveAccount> builder)
    {
        builder.ToTable("LeaveAccounts");
        builder.HasOne<Employee>().WithMany().HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LeaveType>().WithMany().HasForeignKey(a => a.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(a => a.Entries).WithOne().HasForeignKey(e => e.LeaveAccountId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(a => a.Entries).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(a => new { a.EmployeeId, a.LeaveTypeId }).IsUnique();
    }
}

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("LedgerEntries");
        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Description).HasMaxLength(LedgerEntry.DescriptionMaxLength).IsRequired();
        builder.HasOne<LeaveRequest>().WithMany().HasForeignKey(e => e.LeaveRequestId).OnDelete(DeleteBehavior.Restrict);

        // A month is accrued, forfeited or expired at most once per account. Entries without a period
        // (taken and restored leave) are not limited, because SQLite treats every NULL as distinct.
        builder.HasIndex(e => new { e.LeaveAccountId, e.Kind, e.Period }).IsUnique();
    }
}

internal sealed class LeaveRequestConfiguration : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> builder)
    {
        builder.ToTable("LeaveRequests");
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Reason).HasMaxLength(LeaveRequest.ReasonMaxLength);
        builder.Property(r => r.SubmittedBy).HasMaxLength(LeaveRequest.ActorMaxLength).IsRequired();
        builder.Property(r => r.DecidedBy).HasMaxLength(LeaveRequest.ActorMaxLength);
        builder.Property(r => r.DecisionComment).HasMaxLength(LeaveRequest.CommentMaxLength);
        builder.Property(r => r.CancelledBy).HasMaxLength(LeaveRequest.ActorMaxLength);
        builder.Property(r => r.CancellationReason).HasMaxLength(LeaveRequest.CommentMaxLength);
        builder.HasOne<Employee>().WithMany().HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LeaveType>().WithMany().HasForeignKey(r => r.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.EmployeeId, r.Status, r.StartDate });
        builder.HasIndex(r => r.Status);
    }
}

internal sealed class AccrualRunConfiguration : IEntityTypeConfiguration<AccrualRun>
{
    public void Configure(EntityTypeBuilder<AccrualRun> builder)
    {
        builder.ToTable("AccrualRuns");
        builder.Property(r => r.Trigger).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.RunBy).HasMaxLength(AccrualRun.RunByMaxLength).IsRequired();
        builder.HasIndex(r => r.Period);
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(a => a.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsRequired();
        builder.Property(a => a.EntityId).HasMaxLength(50).IsRequired();
        builder.Property(a => a.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Summary).HasMaxLength(AuditEntry.SummaryMaxLength).IsRequired();
        builder.Property(a => a.Changes).IsRequired();
        builder.Property(a => a.Actor).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasIndex(a => new { a.EntityType, a.EntityId });
        builder.HasIndex(a => a.OccurredAt);
    }
}
