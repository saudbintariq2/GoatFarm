using GoatFarm.Application.ViewModels.Finance;

namespace GoatFarm.Application.Interfaces;

public interface IFinanceService
{
    Task<FinancePageViewModel> GetFinancePageAsync(string? month, CancellationToken cancellationToken = default);
    Task<FinancePageViewModel> GetFinancePageAsync(string? month, FinancePageLoadOptions options, CancellationToken cancellationToken = default);
    Task<FinanceMonthSnapshotViewModel> GetFinanceMonthSnapshotAsync(string? month, CancellationToken cancellationToken = default);
    Task<AssetViewModel> AddAssetAsync(CreateAssetViewModel model, CancellationToken cancellationToken = default);
    Task<IncomeViewModel> AddIncomeAsync(CreateIncomeViewModel model, CancellationToken cancellationToken = default);
    Task<ExpenseViewModel> AddExpenseAsync(CreateExpenseViewModel model, CancellationToken cancellationToken = default);
    Task<OwnerInvestmentViewModel> AddOwnerInvestmentAsync(CreateOwnerInvestmentViewModel model, CancellationToken cancellationToken = default);
    Task<RecurringCostViewModel> AddRecurringCostAsync(CreateRecurringCostViewModel model, CancellationToken cancellationToken = default);
    Task<EmployeeViewModel> AddEmployeeAsync(CreateEmployeeViewModel model, CancellationToken cancellationToken = default);
    Task<EmployeeViewModel?> UpdateEmployeeAsync(int id, CreateEmployeeViewModel model, CancellationToken cancellationToken = default);
    Task<bool> DeleteEmployeeAsync(int id, CancellationToken cancellationToken = default);
    decimal GetStaffSalaryMonthlyTotal();
    Task<AssetViewModel?> UpdateAssetAsync(int id, CreateAssetViewModel model, CancellationToken cancellationToken = default);
    Task<IncomeViewModel?> UpdateIncomeAsync(int id, CreateIncomeViewModel model, CancellationToken cancellationToken = default);
    Task<ExpenseViewModel?> UpdateExpenseAsync(int id, CreateExpenseViewModel model, CancellationToken cancellationToken = default);
    Task<OwnerInvestmentViewModel?> UpdateOwnerInvestmentAsync(int id, CreateOwnerInvestmentViewModel model, CancellationToken cancellationToken = default);
    Task<RecurringCostViewModel?> UpdateRecurringCostAsync(int id, CreateRecurringCostViewModel model, CancellationToken cancellationToken = default);
    Task<bool> DeleteAssetAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> DeleteIncomeAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> DeleteExpenseAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> DeleteOwnerInvestmentAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> DeleteRecurringCostAsync(int id, CancellationToken cancellationToken = default);
    decimal GetLivestockValue();
    decimal GetAssetsValue();
    decimal GetCapital();
    decimal GetRecurringMonthlyTotal();
    Task<SalaryReconciliationViewModel> GetSalaryReconciliationAsync(CancellationToken cancellationToken = default);
    Task<PayrollPaymentResultViewModel> RecordPayrollPaymentAsync(RecordPayrollPaymentViewModel model, CancellationToken cancellationToken = default);
    Task<FinanceStatementViewModel> GetStatementAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
    Task<FinanceIntegrityViewModel> GetIntegrityCheckAsync(CancellationToken cancellationToken = default);
    Task<FinanceIntegrityViewModel> RefreshBooksAsync(CancellationToken cancellationToken = default);
    Task<RelinkUnpostedMoneyResultViewModel> RelinkUnpostedMoneyAsync(RelinkUnpostedMoneyViewModel model, CancellationToken cancellationToken = default);
    Task<FundLivestockResultViewModel> FundLivestockAsOwnerContributionAsync(FundLivestockAsOwnerViewModel model, CancellationToken cancellationToken = default);
    Task<ExpenseViewModel> AddPartnerWithdrawalAsync(CreatePartnerWithdrawalViewModel model, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetClosedFinanceMonthsAsync(CancellationToken cancellationToken = default);
    Task CloseFinanceMonthAsync(string monthKey, CancellationToken cancellationToken = default);
    Task CloseFinanceMonthAsync(CloseFinanceMonthRequest request, CancellationToken cancellationToken = default);
    Task ReopenFinanceMonthAsync(string monthKey, CancellationToken cancellationToken = default);
    Task SaveMonthlyCashCountAsync(SaveMonthlyCashCountViewModel model, CancellationToken cancellationToken = default);
    Task<MonthlyCashCountViewModel> BuildMonthlyCashCountAsync(string month, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PartnerEquityRowViewModel>> GetPartnerEquityRowsAsync(decimal monthProfit, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetActiveFundingPartnerNamesAsync(CancellationToken cancellationToken = default);
}
