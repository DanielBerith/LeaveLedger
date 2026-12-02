using LeaveLedger.Domain.Common;

namespace LeaveLedger.Domain.LeaveTypes;

public sealed class LeaveType : AggregateRoot
{
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    private LeaveType()
    {
    }

    public LeaveType(string code, string name, AccrualSettings settings)
    {
        Code = Guard.Text(code, "Code", CodeMaxLength).ToUpperInvariant();
        Name = Guard.Text(name, "Name", NameMaxLength);
        Rules = AccrualRules.Create(settings);
        IsActive = true;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public AccrualRules Rules { get; private set; } = null!;

    public bool IsActive { get; private set; }

    public void Update(string name, AccrualSettings settings)
    {
        var rules = AccrualRules.Create(settings);
        Name = Guard.Text(name, "Name", NameMaxLength);
        Rules = rules;
    }

    public void Deactivate()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("leave_type_already_inactive", $"Leave type {Code} is already inactive.");
        }

        IsActive = false;
    }

    public void Activate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException("leave_type_already_active", $"Leave type {Code} is already active.");
        }

        IsActive = true;
    }
}
