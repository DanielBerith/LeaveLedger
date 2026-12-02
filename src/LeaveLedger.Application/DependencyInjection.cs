using LeaveLedger.Application.Accruals;
using LeaveLedger.Application.Audit;
using LeaveLedger.Application.Balances;
using LeaveLedger.Application.Employees;
using LeaveLedger.Application.Holidays;
using LeaveLedger.Application.LeaveTypes;
using LeaveLedger.Application.Requests;
using LeaveLedger.Domain.Accruals;
using LeaveLedger.Domain.Requests;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveLedger.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<LeaveRequestEvaluator>();
        services.AddSingleton<MonthEndProcessor>();
        services.AddScoped<EmployeeService>();
        services.AddScoped<LeaveTypeService>();
        services.AddScoped<HolidayService>();
        services.AddScoped<LeaveRequestService>();
        services.AddScoped<BalanceService>();
        services.AddScoped<AccrualService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
