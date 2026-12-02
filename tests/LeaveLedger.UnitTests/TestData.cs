using LeaveLedger.Domain.Accounts;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.Employees;
using LeaveLedger.Domain.LeaveTypes;
using LeaveLedger.Domain.Requests;

namespace LeaveLedger.UnitTests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 3, 16);
    public static readonly YearMonth January = new(2026, 1);
    public static readonly DateOnly NextMonday = new(2026, 4, 6);

    /// <summary>Gives an entity the identity the database would assign.</summary>
    public static T WithId<T>(this T entity, int id)
        where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id))!.SetValue(entity, id);
        return entity;
    }

    public static Employee Employee(int id = 1, DateOnly? startDate = null, bool active = true)
    {
        var employee = new Employee($"E{id:000}", $"Employee {id:000}", $"user{id}@example.com", "Department A", startDate ?? new DateOnly(2025, 1, 1)).WithId(id);
        if (!active)
        {
            employee.Deactivate();
        }

        return employee;
    }

    public static AccrualSettings Settings(decimal rate = 1.5m, decimal? limit = null, int? expiryMonths = null, decimal? threshold = null) =>
        new(rate, limit, expiryMonths, threshold);

    public static AccrualRules Rules(decimal rate = 1.5m, decimal? limit = null, int? expiryMonths = null, decimal? threshold = null) =>
        AccrualRules.Create(Settings(rate, limit, expiryMonths, threshold));

    public static LeaveType LeaveType(
        int id = 1,
        decimal rate = 1.5m,
        decimal? limit = null,
        int? expiryMonths = null,
        decimal? threshold = null,
        bool active = true)
    {
        var leaveType = new LeaveType($"TYPE{id}", $"Leave type {id}", Settings(rate, limit, expiryMonths, threshold)).WithId(id);
        if (!active)
        {
            leaveType.Deactivate();
        }

        return leaveType;
    }

    /// <summary>An account holding <paramref name="balance"/> days, accrued in January 2026.</summary>
    public static LeaveAccount Account(decimal balance = 10m, int employeeId = 1, int leaveTypeId = 1)
    {
        var account = new LeaveAccount(employeeId, leaveTypeId).WithId(employeeId * 100 + leaveTypeId);
        account.Accrue(January, balance, Now);
        return account;
    }

    public static LeaveRequest Request(int id = 1, DateOnly? start = null, DateOnly? end = null, decimal days = 2m)
    {
        var startDate = start ?? NextMonday;
        return new LeaveRequest(1, 1, startDate, end ?? startDate.AddDays(1), days, "Holiday", "employee1", Now).WithId(id);
    }
}
