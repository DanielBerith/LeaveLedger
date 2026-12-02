using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Accruals;
using LeaveLedger.Domain.Auditing;
using LeaveLedger.Domain.Employees;
using LeaveLedger.Domain.Holidays;
using LeaveLedger.Domain.LeaveTypes;
using LeaveLedger.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace LeaveLedger.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Employee> Employees { get; }

    DbSet<LeaveType> LeaveTypes { get; }

    DbSet<PublicHoliday> Holidays { get; }

    DbSet<LeaveAccount> LeaveAccounts { get; }

    DbSet<LedgerEntry> LedgerEntries { get; }

    DbSet<LeaveRequest> LeaveRequests { get; }

    DbSet<AccrualRun> AccrualRuns { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
