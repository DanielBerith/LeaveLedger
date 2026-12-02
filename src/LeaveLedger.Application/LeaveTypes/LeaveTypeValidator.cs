using System.Text.RegularExpressions;
using LeaveLedger.Application.Common;
using LeaveLedger.Domain.Common;
using LeaveLedger.Domain.LeaveTypes;

namespace LeaveLedger.Application.LeaveTypes;

public static partial class LeaveTypeValidator
{
    public const int SearchMaxLength = 100;

    public static ValidationResult Validate(CreateLeaveTypeRequest request) => new ValidationBuilder()
        .Required(request.Code, "code", LeaveType.CodeMaxLength)
        .Matches(request.Code, "code", CodePattern(), "Must be at least 2 characters: letters, digits, dashes or underscores.")
        .Required(request.Name, "name", LeaveType.NameMaxLength)
        .Rules(request.MonthlyAccrualRate, request.CarryOverLimit, request.CarryOverExpiryMonths, request.LowBalanceThreshold)
        .Build();

    public static ValidationResult Validate(UpdateLeaveTypeRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", LeaveType.NameMaxLength)
        .Rules(request.MonthlyAccrualRate, request.CarryOverLimit, request.CarryOverExpiryMonths, request.LowBalanceThreshold)
        .Build();

    public static ValidationResult Validate(LeaveTypeQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", SearchMaxLength)
        .Paging(query)
        .Build();

    private static ValidationBuilder Rules(this ValidationBuilder builder, decimal? rate, decimal? limit, int? expiryMonths, decimal? threshold) => builder
        .Required(rate, "monthlyAccrualRate")
        .Decimal(rate, "monthlyAccrualRate", 0m, AccrualRules.MaxMonthlyRate, LeaveDays.Decimals)
        .Decimal(limit, "carryOverLimit", 0m, AccrualRules.MaxDays, LeaveDays.Decimals, allowMinimum: true)
        .Range(expiryMonths, "carryOverExpiryMonths", 1, AccrualRules.MaxExpiryMonths)
        .Must(expiryMonths is null || limit != 0m, "carryOverExpiryMonths", "Needs a carry-over limit above zero.")
        .Decimal(threshold, "lowBalanceThreshold", 0m, AccrualRules.MaxDays, LeaveDays.Decimals, allowMinimum: true);

    [GeneratedRegex("^[A-Za-z0-9_-]{2,}$")]
    private static partial Regex CodePattern();
}
