using LeaveLedger.Application.Abstractions;
using LeaveLedger.Application.Common;
using LeaveLedger.Domain.LeaveTypes;
using Microsoft.EntityFrameworkCore;

namespace LeaveLedger.Application.LeaveTypes;

public sealed class LeaveTypeService(IAppDbContext db)
{
    public const string EntityName = "Leave type";

    public async Task<PagedResult<LeaveTypeDto>> ListAsync(LeaveTypeQuery query, CancellationToken cancellationToken)
    {
        LeaveTypeValidator.Validate(query).ThrowIfInvalid();

        var leaveTypes = db.LeaveTypes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            leaveTypes = leaveTypes.Where(t =>
                EF.Functions.Like(t.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(t.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.IsActive is { } isActive)
        {
            leaveTypes = leaveTypes.Where(t => t.IsActive == isActive);
        }

        return await leaveTypes
            .OrderBy(t => t.Code)
            .ToPagedResultAsync(query, LeaveTypeDto.From, cancellationToken);
    }

    public async Task<LeaveTypeDto> GetAsync(int id, CancellationToken cancellationToken) =>
        LeaveTypeDto.From(await db.LeaveTypes.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken));

    public async Task<LeaveTypeDto> CreateAsync(CreateLeaveTypeRequest request, CancellationToken cancellationToken)
    {
        LeaveTypeValidator.Validate(request).ThrowIfInvalid();

        var leaveType = new LeaveType(request.Code!, request.Name!, request.ToSettings());
        if (await db.LeaveTypes.AnyAsync(t => t.Code == leaveType.Code, cancellationToken))
        {
            throw new ConflictException($"Leave type code {leaveType.Code} is already in use.");
        }

        db.LeaveTypes.Add(leaveType);
        await db.SaveChangesAsync(cancellationToken);
        return LeaveTypeDto.From(leaveType);
    }

    /// <summary>Changes apply from the next accrual or year end; existing ledger entries are not recalculated.</summary>
    public async Task<LeaveTypeDto> UpdateAsync(int id, UpdateLeaveTypeRequest request, CancellationToken cancellationToken)
    {
        LeaveTypeValidator.Validate(request).ThrowIfInvalid();

        var leaveType = await db.LeaveTypes.FindRequiredAsync(id, EntityName, cancellationToken);
        leaveType.Update(request.Name!, request.ToSettings());
        await db.SaveChangesAsync(cancellationToken);
        return LeaveTypeDto.From(leaveType);
    }

    public async Task<LeaveTypeDto> DeactivateAsync(int id, CancellationToken cancellationToken)
    {
        var leaveType = await db.LeaveTypes.FindRequiredAsync(id, EntityName, cancellationToken);
        leaveType.Deactivate();
        await db.SaveChangesAsync(cancellationToken);
        return LeaveTypeDto.From(leaveType);
    }

    public async Task<LeaveTypeDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var leaveType = await db.LeaveTypes.FindRequiredAsync(id, EntityName, cancellationToken);
        leaveType.Activate();
        await db.SaveChangesAsync(cancellationToken);
        return LeaveTypeDto.From(leaveType);
    }
}
