using GoatFarm.Application.Common;
using GoatFarm.Application.Interfaces;
using GoatFarm.Application.ViewModels.Finance;
using GoatFarm.Application.ViewModels.Ledger;
using GoatFarm.Domain.Constants;
using GoatFarm.Domain.Enums;
using GoatFarm.Infrastructure.Services;
using GoatFarm.Web.Helpers;
using Microsoft.AspNetCore.Mvc;

namespace GoatFarm.Web.Controllers;

public class FinanceController : Controller
{
    private static readonly HashSet<string> FullLedgerTabs = new(StringComparer.OrdinalIgnoreCase)
    {
        "bank", "salesar", "budget", "profitshare", "tx"
    };

    private static bool NeedsFullLedgerTab(string tab) => FullLedgerTabs.Contains(tab);

    private readonly IFinanceService _financeService;
    private readonly ILedgerService _ledgerService;
    private readonly ILookupService _lookupService;
    private readonly IDoubleEntryGuardService _doubleEntryGuard;
    private readonly DuplicateMoneyCheck _duplicateMoney;
    private readonly IApprovalService _approvalService;
    private readonly IPermissionService _permissionService;
    private readonly IAuditService _audit;

    private string UserId => User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "";
    private string UserDisplay => User?.Identity?.Name ?? UserId;

    public FinanceController(
        IFinanceService financeService,
        ILedgerService ledgerService,
        ILookupService lookupService,
        IDoubleEntryGuardService doubleEntryGuard,
        DuplicateMoneyCheck duplicateMoney,
        IApprovalService approvalService,
        IPermissionService permissionService,
        IAuditService audit)
    {
        _financeService = financeService;
        _ledgerService = ledgerService;
        _lookupService = lookupService;
        _doubleEntryGuard = doubleEntryGuard;
        _duplicateMoney = duplicateMoney;
        _approvalService = approvalService;
        _permissionService = permissionService;
        _audit = audit;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? month, CancellationToken cancellationToken)
    {
        ViewData["ActiveTab"] = "finance";
        ViewBag.IncomeTypes = await _lookupService.GetListAsync(LookupSettingKeys.IncomeTypes, cancellationToken);
        ViewBag.ExpenseTypes = await _lookupService.GetListAsync(LookupSettingKeys.ExpenseTypes, cancellationToken);
        ViewBag.AssetTypes = await _lookupService.GetListAsync(LookupSettingKeys.AssetTypes, cancellationToken);
        ViewBag.SaleTypes = await _lookupService.GetListAsync(LookupSettingKeys.SaleTypes, cancellationToken);
        var fundingPartners = await _financeService.GetActiveFundingPartnerNamesAsync(cancellationToken);
        ViewBag.FundingShareholders = fundingPartners.Count > 0
            ? fundingPartners
            : await _lookupService.GetListAsync(LookupSettingKeys.FundingShareholders, cancellationToken);
        var tab = Request.Query["tab"].ToString();
        tab = string.IsNullOrWhiteSpace(tab) ? "overview" : tab;
        tab = tab switch
        {
            "transactions" => "tx",
            "receivables" => "salesar",
            "payables" => "salesar",
            "salaries" => "salary",
            "fixed" => "people",
            _ => tab
        };
        ViewBag.FinanceTab = tab;
        ViewBag.SalaryReconciliation = await _financeService.GetSalaryReconciliationAsync(cancellationToken);

        var needsFullLedger = NeedsFullLedgerTab(tab);
        ViewBag.LedgerLoaded = needsFullLedger;
        if (needsFullLedger)
        {
            ViewBag.LedgerPage = await _ledgerService.GetPageAsync(month, cancellationToken);
            ViewBag.Statements = await GetStatementsWithProfitAsync(month, cancellationToken);
        }
        else
        {
            ViewBag.LedgerPage = await _ledgerService.GetAccountsOverviewAsync(cancellationToken);
            ViewBag.Statements = null;
        }

        var loadOptions = tab == "overview" ? FinancePageLoadOptions.Overview : FinancePageLoadOptions.Full;
        return View(await _financeService.GetFinancePageAsync(month, loadOptions, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> LedgerData(string? month, CancellationToken cancellationToken) =>
        Json(new
        {
            ledger = await _ledgerService.GetPageAsync(month, cancellationToken),
            statements = await GetStatementsWithProfitAsync(month, cancellationToken)
        });

    private async Task<FinancialStatementsViewModel> GetStatementsWithProfitAsync(string? month, CancellationToken cancellationToken)
    {
        var statements = await _ledgerService.GetStatementsAsync(month, cancellationToken);
        var snapshot = await _financeService.GetFinanceMonthSnapshotAsync(month, cancellationToken);
        statements.Revenue = snapshot.TotalIncome;
        statements.Expenses = snapshot.TotalExpense;
        statements.NetProfit = snapshot.Profit;
        return statements;
    }

    [HttpPost]
    public async Task<IActionResult> SaveMoneyAccount([FromBody] SaveMoneyAccountViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            return Json(await _ledgerService.SaveAccountAsync(model, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> SetOpeningBalance([FromBody] SetMoneyAccountOpeningViewModel model, CancellationToken cancellationToken)
    {
        try
        {
            return Json(await _ledgerService.SetOpeningBalanceAsync(model, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> SaveLedgerTransaction([FromBody] SaveLedgerTransactionViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        if (model.Kind is not LedgerTransactionKind.Transfer)
        {
            var ignoreId = model.Id is > 0 ? model.Id : (int?)null;
            var ledgerDup = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
                _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Amount, null,
                ignoreId is not null ? MoneyDuplicateTabs.LedgerManual : null, ignoreId, cancellationToken);
            if (ledgerDup is not null) return ledgerDup;
        }
        return Json(await _ledgerService.SaveTransactionAsync(model, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> SaveCustomerInvoice([FromBody] SaveCustomerInvoiceViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        return Json(await _ledgerService.SaveInvoiceAsync(model, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> SaveSupplierPayable([FromBody] SaveSupplierPayableViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        if (model.Id is null or 0)
        {
            var dupConflict = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
                _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Amount, model.SupplierName,
                MoneyDuplicateTabs.SupplierBill, null, cancellationToken);
            if (dupConflict is not null) return dupConflict;
        }

        try
        {
            return Json(await _ledgerService.SavePayableAsync(model, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> SaveBudgetLine([FromBody] SaveBudgetLineViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        return Json(await _ledgerService.SaveBudgetAsync(model, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> SaveProfitPartner([FromBody] SaveProfitSharePartnerViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        return Json(await _ledgerService.SaveProfitPartnerAsync(model, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> GetData(string? month, CancellationToken cancellationToken) =>
        Json(await _financeService.GetFinancePageAsync(month, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Statement(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from == default) from = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        if (to == default) to = DateOnly.FromDateTime(DateTime.Today);
        return Json(await _financeService.GetStatementAsync(from, to, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> SalaryReconciliation(CancellationToken cancellationToken) =>
        Json(await _financeService.GetSalaryReconciliationAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> RecordPayrollPayment([FromBody] RecordPayrollPaymentViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var result = await _financeService.RecordPayrollPaymentAsync(model, cancellationToken);
            if (!result.Success) return BadRequest(new { error = result.Message });
            if (model.ConfirmOverdraft)
                await _audit.LogAsync(FarmTabs.Finance, AuditAction.Create,
                    $"Below-zero payroll: {model.OverdraftReason}", UserId, UserDisplay, cancellationToken: cancellationToken);
            return Json(result);
        }
        catch (FarmAccountOverdraftException ex) { return OverdraftResult(ex); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet]
    public async Task<IActionResult> IntegrityCheck(CancellationToken cancellationToken) =>
        Json(await _financeService.GetIntegrityCheckAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> RefreshBooks(CancellationToken cancellationToken) =>
        Json(await _financeService.RefreshBooksAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> RelinkUnpostedMoney([FromBody] RelinkUnpostedMoneyViewModel model, CancellationToken cancellationToken)
    {
        try
        {
            return Json(await _financeService.RelinkUnpostedMoneyAsync(model, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> FundLivestockAsOwner([FromBody] FundLivestockAsOwnerViewModel model, CancellationToken cancellationToken)
    {
        try
        {
            return Json(await _financeService.FundLivestockAsOwnerContributionAsync(model, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> AddAsset([FromBody] CreateAssetViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        return Json(await _financeService.AddAssetAsync(model, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> AddIncome([FromBody] CreateIncomeViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var incomeDup = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
            _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Amount, null,
            MoneyDuplicateTabs.Income, null, cancellationToken);
        if (incomeDup is not null) return incomeDup;
        try { return Json(await _financeService.AddIncomeAsync(model, cancellationToken)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost]
    public async Task<IActionResult> AddExpense([FromBody] CreateExpenseViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            await _doubleEntryGuard.ValidateExpenseAsync(model, null, cancellationToken);
        }
        catch (DoubleEntryValidationException ex)
        {
            return DoubleEntryResult(ex);
        }
        var expenseDup = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
            _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Amount, null,
            MoneyDuplicateTabs.Expense, null, cancellationToken);
        if (expenseDup is not null) return expenseDup;
        try
        {
            var result = await _financeService.AddExpenseAsync(model, cancellationToken);
            if (model.ConfirmOverdraft)
                await _audit.LogAsync(FarmTabs.Finance, AuditAction.Create,
                    $"Below-zero expense ({model.Type}): {model.OverdraftReason}", UserId, UserDisplay,
                    cancellationToken: cancellationToken);
            return Json(result);
        }
        catch (FarmAccountOverdraftException ex) { return OverdraftResult(ex); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    private ObjectResult DoubleEntryResult(DoubleEntryValidationException ex) =>
        StatusCode(StatusCodes.Status409Conflict, new
        {
            error = ex.Message,
            severity = ex.Severity.ToString().ToLowerInvariant(),
            requiresConfirmation = ex.Severity == DoubleEntrySeverity.Warn
        });

    private ObjectResult OverdraftResult(FarmAccountOverdraftException ex) =>
        StatusCode(StatusCodes.Status409Conflict, new
        {
            error = ex.Message,
            requiresOverdraftConfirmation = true,
            projectedBalance = ex.ProjectedBalance
        });

    [HttpPost]
    public async Task<IActionResult> AddOwnerInvestment([FromBody] CreateOwnerInvestmentViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var fundingDup = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
            _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Amount, model.Shareholder,
            MoneyDuplicateTabs.OwnerFunding, null, cancellationToken);
        if (fundingDup is not null) return fundingDup;
        try { return Json(await _financeService.AddOwnerInvestmentAsync(model, cancellationToken)); }
        catch (FarmAccountOverdraftException ex) { return OverdraftResult(ex); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut]
    public async Task<IActionResult> UpdateAsset(int id, [FromBody] CreateAssetViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var pending = await ApprovalGate.GuardEditAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "Asset", id, model, cancellationToken);
        if (pending is not null) return pending;
        var result = await _financeService.UpdateAssetAsync(id, model, cancellationToken);
        return result is null ? NotFound() : Json(result);
    }

    [HttpPut]
    public async Task<IActionResult> UpdateIncome(int id, [FromBody] CreateIncomeViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var pending = await ApprovalGate.GuardEditAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "Income", id, model, cancellationToken);
        if (pending is not null) return pending;
        var incomeDup = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
            _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Amount, null,
            MoneyDuplicateTabs.Income, id, cancellationToken);
        if (incomeDup is not null) return incomeDup;
        try
        {
            var result = await _financeService.UpdateIncomeAsync(id, model, cancellationToken);
            return result is null ? NotFound() : Json(result);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut]
    public async Task<IActionResult> UpdateExpense(int id, [FromBody] CreateExpenseViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            await _doubleEntryGuard.ValidateExpenseAsync(model, id, cancellationToken);
        }
        catch (DoubleEntryValidationException ex)
        {
            return DoubleEntryResult(ex);
        }
        var pending = await ApprovalGate.GuardEditAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "Expense", id, model, cancellationToken);
        if (pending is not null) return pending;
        var expenseDup = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
            _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Amount, null,
            MoneyDuplicateTabs.Expense, id, cancellationToken);
        if (expenseDup is not null) return expenseDup;
        try
        {
            var result = await _financeService.UpdateExpenseAsync(id, model, cancellationToken);
            if (result is null) return NotFound();
            if (model.ConfirmOverdraft)
                await _audit.LogAsync(FarmTabs.Finance, AuditAction.Update,
                    $"Below-zero expense edit #{id} ({model.Type}): {model.OverdraftReason}", UserId, UserDisplay,
                    cancellationToken: cancellationToken);
            return Json(result);
        }
        catch (FarmAccountOverdraftException ex) { return OverdraftResult(ex); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut]
    public async Task<IActionResult> UpdateOwnerInvestment(int id, [FromBody] CreateOwnerInvestmentViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var pending = await ApprovalGate.GuardEditAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "OwnerInvestment", id, model, cancellationToken);
        if (pending is not null) return pending;
        var fundingDup = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
            _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Amount, model.Shareholder,
            MoneyDuplicateTabs.OwnerFunding, id, cancellationToken);
        if (fundingDup is not null) return fundingDup;
        try
        {
            var result = await _financeService.UpdateOwnerInvestmentAsync(id, model, cancellationToken);
            return result is null ? NotFound() : Json(result);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteAsset(int id, CancellationToken cancellationToken)
    {
        var pending = await ApprovalGate.GuardDeleteAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "Asset", id, cancellationToken);
        if (pending is not null) return pending;
        var ok = await _financeService.DeleteAssetAsync(id, cancellationToken);
        return ok ? Ok(new { success = true }) : NotFound();
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteIncome(int id, CancellationToken cancellationToken)
    {
        var pending = await ApprovalGate.GuardDeleteAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "Income", id, cancellationToken);
        if (pending is not null) return pending;
        var ok = await _financeService.DeleteIncomeAsync(id, cancellationToken);
        return ok ? Ok(new { success = true }) : NotFound();
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteExpense(int id, CancellationToken cancellationToken)
    {
        var pending = await ApprovalGate.GuardDeleteAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "Expense", id, cancellationToken);
        if (pending is not null) return pending;
        var ok = await _financeService.DeleteExpenseAsync(id, cancellationToken);
        return ok ? Ok(new { success = true }) : NotFound();
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteOwnerInvestment(int id, CancellationToken cancellationToken)
    {
        var pending = await ApprovalGate.GuardDeleteAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "OwnerInvestment", id, cancellationToken);
        if (pending is not null) return pending;
        var ok = await _financeService.DeleteOwnerInvestmentAsync(id, cancellationToken);
        return ok ? Ok(new { success = true }) : NotFound();
    }

    [HttpPost]
    public async Task<IActionResult> AddRecurringCost([FromBody] CreateRecurringCostViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try { _doubleEntryGuard.ValidateRecurringCost(model); }
        catch (DoubleEntryValidationException ex) { return DoubleEntryResult(ex); }
        return Json(await _financeService.AddRecurringCostAsync(model, cancellationToken));
    }

    [HttpPut]
    public async Task<IActionResult> UpdateRecurringCost(int id, [FromBody] CreateRecurringCostViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try { _doubleEntryGuard.ValidateRecurringCost(model); }
        catch (DoubleEntryValidationException ex) { return DoubleEntryResult(ex); }
        var pending = await ApprovalGate.GuardEditAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "RecurringCost", id, model, cancellationToken);
        if (pending is not null) return pending;
        var result = await _financeService.UpdateRecurringCostAsync(id, model, cancellationToken);
        return result is null ? NotFound() : Json(result);
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteRecurringCost(int id, CancellationToken cancellationToken)
    {
        var pending = await ApprovalGate.GuardDeleteAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "RecurringCost", id, cancellationToken);
        if (pending is not null) return pending;
        var ok = await _financeService.DeleteRecurringCostAsync(id, cancellationToken);
        return ok ? Ok(new { success = true }) : NotFound();
    }

    [HttpPost]
    public async Task<IActionResult> AddEmployee([FromBody] CreateEmployeeViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        return Json(await _financeService.AddEmployeeAsync(model, cancellationToken));
    }

    [HttpPut]
    public async Task<IActionResult> UpdateEmployee(int id, [FromBody] CreateEmployeeViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var pending = await ApprovalGate.GuardEditAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "Employee", id, model, cancellationToken);
        if (pending is not null) return pending;
        var result = await _financeService.UpdateEmployeeAsync(id, model, cancellationToken);
        return result is null ? NotFound() : Json(result);
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteEmployee(int id, CancellationToken cancellationToken)
    {
        var pending = await ApprovalGate.GuardDeleteAsync(this, User, _approvalService, _permissionService,
            FarmTabs.Finance, "Employee", id, cancellationToken);
        if (pending is not null) return pending;
        var ok = await _financeService.DeleteEmployeeAsync(id, cancellationToken);
        return ok ? Ok(new { success = true }) : NotFound();
    }

    [HttpPost]
    public async Task<IActionResult> SaveBusinessCustomer([FromBody] SaveBusinessCustomerViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        return Json(await _ledgerService.SaveCustomerAsync(model, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> ReceiveInvoice([FromBody] SettleOpenBalanceViewModel model, CancellationToken cancellationToken)
    {
        try { return Json(await _ledgerService.ReceiveInvoiceAsync(model, cancellationToken)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost]
    public async Task<IActionResult> PayPayable([FromBody] SettleOpenBalanceViewModel model, CancellationToken cancellationToken)
    {
        try { return Json(await _ledgerService.PayPayableAsync(model, cancellationToken)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteInvoice(int id, CancellationToken cancellationToken)
    {
        var ok = await _ledgerService.DeleteInvoiceAsync(id, cancellationToken);
        return ok ? Ok(new { success = true }) : NotFound();
    }

    [HttpDelete]
    public async Task<IActionResult> DeletePayable(int id, CancellationToken cancellationToken)
    {
        var ok = await _ledgerService.DeletePayableAsync(id, cancellationToken);
        return ok ? Ok(new { success = true }) : NotFound();
    }

    [HttpDelete]
    public async Task<IActionResult> DeleteLedgerTransaction(int id, CancellationToken cancellationToken)
    {
        try
        {
            var ok = await _ledgerService.DeleteTransactionAsync(id, cancellationToken);
            return ok ? Ok(new { success = true }) : NotFound();
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost]
    public async Task<IActionResult> AddPartnerWithdrawal([FromBody] CreatePartnerWithdrawalViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var result = await _financeService.AddPartnerWithdrawalAsync(model, cancellationToken);
            if (model.ConfirmOverdraft)
                await _audit.LogAsync(FarmTabs.Finance, AuditAction.Create,
                    $"Below-zero payment: {model.OverdraftReason}", UserId, UserDisplay, cancellationToken: cancellationToken);
            return Json(result);
        }
        catch (FarmAccountOverdraftException ex) { return OverdraftResult(ex); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost]
    public async Task<IActionResult> CloseFinanceMonth([FromBody] CloseFinanceMonthRequest request, CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Month))
            return BadRequest(new { error = "Enter month (yyyy-MM)." });
        try
        {
            await _financeService.CloseFinanceMonthAsync(request, cancellationToken);
            return Ok(new { success = true, closedMonths = await _financeService.GetClosedFinanceMonthsAsync(cancellationToken) });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost]
    public async Task<IActionResult> SaveMonthlyCashCount([FromBody] SaveMonthlyCashCountViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            await _financeService.SaveMonthlyCashCountAsync(model, cancellationToken);
            return Json(await _financeService.BuildMonthlyCashCountAsync(model.Month, cancellationToken));
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost]
    public async Task<IActionResult> ReopenFinanceMonth([FromBody] ReopenFinanceMonthViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        await _financeService.ReopenFinanceMonthAsync(model.Month.Trim(), cancellationToken);
        await _audit.LogAsync(FarmTabs.Finance, AuditAction.Update,
            $"Re-opened month {model.Month}: {model.Reason.Trim()}", UserId, UserDisplay, cancellationToken: cancellationToken);
        return Ok(new { success = true });
    }

    [HttpGet]
    public async Task<IActionResult> PartnerPack(string? month, CancellationToken cancellationToken)
    {
        month ??= MonthHelper.CurrentMonthKey();
        var page = await _financeService.GetFinancePageAsync(month, new FinancePageLoadOptions
        {
            IncludeTabRegisters = true,
            IncludeIntegrityAndBalance = true
        }, cancellationToken);
        return View("PartnerPack", page);
    }
}
