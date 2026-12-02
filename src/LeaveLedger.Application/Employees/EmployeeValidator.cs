using System.Text.RegularExpressions;
using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Employees;

namespace LeaveLedger.Application.Employees;

public static partial class EmployeeValidator
{
    public const int SearchMaxLength = 100;

    public static ValidationResult Validate(CreateEmployeeRequest request, DateOnly latestStartDate) => new ValidationBuilder()
        .Required(request.EmployeeNumber, "employeeNumber", Employee.EmployeeNumberMaxLength)
        .Matches(request.EmployeeNumber, "employeeNumber", EmployeeNumberPattern(), "Can only contain letters, digits and dashes.")
        .Required(request.DisplayName, "displayName", Employee.DisplayNameMaxLength)
        .Email(request.Email, "email", Employee.EmailMaxLength)
        .Required(request.Department, "department", Employee.DepartmentMaxLength)
        .Required(request.StartDate, "startDate")
        .Date(request.StartDate, "startDate")
        .Must(request.StartDate is null || request.StartDate <= latestStartDate, "startDate", $"Must be on or before {latestStartDate:yyyy-MM-dd}.")
        .Build();

    public static ValidationResult Validate(UpdateEmployeeRequest request) => new ValidationBuilder()
        .Required(request.DisplayName, "displayName", Employee.DisplayNameMaxLength)
        .Email(request.Email, "email", Employee.EmailMaxLength)
        .Required(request.Department, "department", Employee.DepartmentMaxLength)
        .Build();

    public static ValidationResult Validate(EmployeeQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", SearchMaxLength)
        .Optional(query.Department, "department", Employee.DepartmentMaxLength)
        .DateRange(query.StartedFrom, query.StartedTo, "startedTo", "startedFrom")
        .Paging(query)
        .Build();

    [GeneratedRegex("^[A-Za-z0-9-]+$")]
    private static partial Regex EmployeeNumberPattern();
}
