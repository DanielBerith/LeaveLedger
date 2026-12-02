using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Employees;

namespace LeaveLedger.Application.Employees;

public sealed record EmployeeDto(
    int Id,
    string EmployeeNumber,
    string DisplayName,
    string Email,
    string Department,
    DateOnly StartDate,
    bool IsActive)
{
    public static EmployeeDto From(Employee employee) => new(
        employee.Id,
        employee.EmployeeNumber,
        employee.DisplayName,
        employee.Email,
        employee.Department,
        employee.StartDate,
        employee.IsActive);
}

public sealed record CreateEmployeeRequest(
    string? EmployeeNumber,
    string? DisplayName,
    string? Email,
    string? Department,
    DateOnly? StartDate);

public sealed record UpdateEmployeeRequest(string? DisplayName, string? Email, string? Department);

public sealed record EmployeeQuery(
    string? Search = null,
    string? Department = null,
    bool? IsActive = null,
    DateOnly? StartedFrom = null,
    DateOnly? StartedTo = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
