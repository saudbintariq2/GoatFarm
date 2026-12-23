# Business rules (as implemented)

Index: [ARCHITECTURE.md](../ARCHITECTURE.md) · Code lives mainly in `GoatFarm.Application/Common/` and Infrastructure services.

Rules below are **descriptive** of current code, not future specification.

---

## Livestock lifecycle

| Rule | Implementation |
|------|----------------|
| Tag uniqueness | Enforced in `GoatService` / DB unique index |
| Born vs bought dates | `BreedingRules.BirthDate` — born use `EventDate`; bought optional `DateOfBirth` |
| Archive vs delete | Goats archived with reason; delete restricted / approval |
| Status transitions | `GoatStatus`, breeding pipeline updates via `IBreedingService` |
| Young class / kid fields | `YoungGoatClass`, weaning fields on `Goat` |
| Death / sale | `RecordDeathAsync`, `RecordSaleAsync` — finance linkage on sale |
| Weight / BCS / heat | Append-only records |

See `HerdRules.cs`, `GoatService`.

---

## Breeding and kidding

| Rule | Implementation |
|------|----------------|
| Doe eligibility | `BreedingRules.EligibilityError` — gender, status, age, archived |
| Age unknown warnings | `AgeVerificationWarning`, aggregate warnings for batch |
| Cross check | `CheckCrossAsync` → errors, warnings, notes (`CrossCheckResult`) |
| Min ultrasound timing | `MinDaysBeforeUltrasoundScan` warning |
| Gestation / kid window | `BreedingHelper.GestationDays`, `KidsDueOutsideBirthWindowWarning` |
| Birth idempotency | `KiddingRecord.ClientRequestId` prevents duplicate kid creation |
| Mother groups | `MotherGroupHelper`, litter-based assignment APIs |
| Doe status catalog | `BreedingDoeStatusCatalog`, `ChangeDoeStatusAsync` |
| Pregnancy reconcile | `ReconcilePregnancyAsync` |

See `BreedingRules.cs`, `BreedingHelper.cs`, `BreedingService`.

---

## Feed purchases and consumption

| Rule | Implementation |
|------|----------------|
| Stock from purchases − usage | `FeedStockHelper`, usage records |
| Auto-usage job | `IFeedService.RunAutoUsageAsync` |
| Mix recipes per status | `MixRecipeHelper` |
| Fodder pool | `FodderPoolHelper` |
| Purchase → finance | Feed purchases post expenses/ledger via finance/cash movement |
| Kid milk diet | `KidMilkDietHelper` |
| Closed month | Purchases dated in closed month blocked by `FinanceMonthLockService` |

See `FeedService`, `FinanceExpenseRules`.

---

## Milk production

| Rule | Implementation |
|------|----------------|
| Production/sales/waste CRUD | `MilkService` / `ProductsService` |
| Metrics aggregation | `IFarmMetricsService.MilkLitresAsync`, `MilkByDayAsync` |
| Staff visibility | Finance amounts hidden per `FinanceVisibility` |

---

## Treatments and vaccinations

| Rule | Implementation |
|------|----------------|
| Due calculation | `VaccineDueHelper`, scope rules `VaccineScopeHelper` |
| Min age / before kidding | Entity fields + service checks (migration `VaccineMinAgeAndBeforeKidding`) |
| Treatment recover | Moves goat health state back — `ITreatmentService.RecoverAsync` |
| Purchases | `VaccinePurchase` with accounting linkage |

---

## Expenses and income

| Rule | Implementation |
|------|----------------|
| Blocked salary categories | `FinanceExpenseRules` — salary/advance must use payroll flows |
| Category normalization | `FinanceBudgetCategories` |
| Partner withdrawals | Dedicated API `AddPartnerWithdrawalAsync` |
| Owner investments | `OwnerInvestment` vs profit share partners |

---

## Purchases and sales (products & goats)

| Rule | Implementation |
|------|----------------|
| Product sales | `IProductsService.SaveProductSaleAsync` |
| Goat sales | `GoatService.RecordSaleAsync` |
| Slaughter / meat stock | `SlaughterRecord`, meat split/cut APIs |
| Transport shipments | `TransportShipment` |

---

## Partners and funding

| Rule | Implementation |
|------|----------------|
| Profit share % | `ProfitSharePartner`; must sum to valid configuration (`FinancePartnerSetup`) |
| Partner pack report | `FinanceController.PartnerPack` |
| Fund livestock as owner | `FundLivestockAsOwnerContributionAsync` |

---

## Accounting and ledger

| Rule | Implementation |
|------|----------------|
| Double-entry guard | `IDoubleEntryGuardService` |
| Cash movement sync | `ICashMovementService` references (`LedgerSourceKey`) |
| Account overdraft | `FarmAccountOverdraftException` — confirm flag |
| Opening balance lock | `MoneyAccount.OpeningBalanceLocked` |
| Integrity refresh | `RefreshBooksAsync`, `GetIntegrityCheckAsync` |
| AR/AP settlement | `ReceiveInvoiceAsync`, `PayPayableAsync` |

---

## Stock management (products)

Warehouse, `StockMovement`, catalog items — validated in `ProductsService` (quantities, product types).

---

## Month closing and restrictions

| Rule | Implementation |
|------|----------------|
| Close month | `CloseFinanceMonthAsync` — requires cash count (`EnsureCashCountBeforeCloseAsync`) |
| Closed month edits | `FinanceMonthLockService.EnsureEditableAsync` throws |
| Reopen | Admin/finance edit permission + `ReopenFinanceMonthAsync` |
| Storage | `AppSettings` `Finance.ClosedMonths`, `Finance.MonthCashCounts` |

---

## Approvals and audit

| Rule | Implementation |
|------|----------------|
| Approval required | `IApprovalService.NeedsApprovalAsync` based on role + action |
| Pending payload | `ApprovalRequest.PayloadJson` executed on approve |
| Audit trail | `IAuditService.LogAsync` on sensitive actions via filter |

---

## Duplicate logic / bypass risks (documented)

| Finding | Location |
|---------|----------|
| Milk vs Products overlap | Two controllers; prefer Products for new work |
| Direct `DbContext` in services | Acceptable pattern here; no repository mandate for all aggregates |
| Trading vs Finance isolation | By design — do not merge without architect approval |

---

## Related

- [DATABASE.md](DATABASE.md)  
- [AUTHORIZATION.md](AUTHORIZATION.md)  