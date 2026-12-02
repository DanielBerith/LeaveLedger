using LeaveLedger.Application.Abstractions;
using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Employees;
using Microsoft.EntityFrameworkCore;

namespace LeaveLedger.Application.Employees;

public sealed class EmployeeService(IAppDbContext db, TimeProvider timeProvider)
{
    public const string EntityName = "Employee";

    /// <summary>How far ahead a start date may be set, for people who have signed but not started.</summary>
    public const int MaxDaysAheadForStartDate = 366;

    public async Task<PagedResult<EmployeeDto>> ListAsync(EmployeeQuery query, CancellationToken cancellationToken)
    {
        EmployeeValidator.Validate(query).ThrowIfInvalid();

        var employees = db.Employees.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            employees = employees.Where(e =>
                EF.Functions.Like(e.DisplayName, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(e.EmployeeNumber, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(e.Email, pattern, SearchPattern.EscapeCharacter));
        }

        if (!string.IsNullOrWhiteSpace(query.Department))
        {
            var department = SearchPattern.Exact(query.Department);
            employees = employees.Where(e => EF.Functions.Like(e.Department, department, SearchPattern.EscapeCharacter));
        }

        if (query.IsActive is { } isActive)
        {
            employees = employees.Where(e => e.IsActive == isActive);
        }

        if (query.StartedFrom is { } from)
        {
            employees = employees.Where(e => e.StartDate >= from);
        }

        if (query.StartedTo is { } to)
        {
            employees = employees.Where(e => e.StartDate <= to);
        }

        return await employees
            .OrderBy(e => e.EmployeeNumber)
            .ToPagedResultAsync(query, EmployeeDto.From, cancellationToken);
    }

    public async Task<EmployeeDto> GetAsync(int id, CancellationToken cancellationToken) =>
        EmployeeDto.From(await db.Employees.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken));

    public async Task<EmployeeDto> CreateAsync(CreateEmployeeRequest request, CancellationToken cancellationToken)
    {
        EmployeeValidator.Validate(request, timeProvider.Today().AddDays(MaxDaysAheadForStartDate)).ThrowIfInvalid();

        var employee = new Employee(request.EmployeeNumber!, request.DisplayName!, request.Email!, request.Department!, request.StartDate!.Value);
        if (await db.Employees.AnyAsync(e => e.EmployeeNumber == employee.EmployeeNumber, cancellationToken))
        {
            throw new ConflictException($"Employee number {employee.EmployeeNumber} is already in use.");
        }

        await EnsureEmailIsFreeAsync(employee.Email, null, cancellationToken);
        db.Employees.Add(employee);
        await db.SaveChangesAsync(cancellationToken);
        return EmployeeDto.From(employee);
    }

    public async Task<EmployeeDto> UpdateAsync(int id, UpdateEmployeeRequest request, CancellationToken cancellationToken)
    {
        EmployeeValidator.Validate(request).ThrowIfInvalid();

        var employee = await db.Employees.FindRequiredAsync(id, EntityName, cancellationToken);
        employee.UpdateDetails(request.DisplayName!, request.Email!, request.Department!);
        await EnsureEmailIsFreeAsync(employee.Email, employee.Id, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return EmployeeDto.From(employee);
    }

    public async Task<EmployeeDto> DeactivateAsync(int id, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.FindRequiredAsync(id, EntityName, cancellationToken);
        employee.Deactivate();
        await db.SaveChangesAsync(cancellationToken);
        return EmployeeDto.From(employee);
    }

    public async Task<EmployeeDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.FindRequiredAsync(id, EntityName, cancellationToken);
        employee.Activate();
        await db.SaveChangesAsync(cancellationToken);
        return EmployeeDto.From(employee);
    }

    private async Task EnsureEmailIsFreeAsync(string email, int? exceptEmployeeId, CancellationToken cancellationToken)
    {
        var taken = await db.Employees.AnyAsync(
            e => e.Email == email && (exceptEmployeeId == null || e.Id != exceptEmployeeId),
            cancellationToken);
        if (taken)
        {
            throw new ConflictException($"Email {email} is already used by another employee.");
        }
    }
}
