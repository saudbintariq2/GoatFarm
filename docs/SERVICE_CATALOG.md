# Service catalog

Index: [ARCHITECTURE.md](../ARCHITECTURE.md) · Registration: `src/GoatFarm.Infrastructure/DependencyInjection.cs`

Convention: **Interface** in `GoatFarm.Application.Interfaces` · **Implementation** in `GoatFarm.Infrastructure.Services` unless noted.

---

## Core herd & operations

### `IGoatService` → `GoatService`

| Method | Responsibility |
|--------|----------------|
| `GetHerdPageAsync`, `GetGoatsPageAsync` | Paged herd queries, filters |
| `GetGoatCardAsync`, `GetByTagAsync` | Detail views |
| `CreateAsync`, `UpdateAsync`, `DeleteAsync` | CRUD |
| `BulkMoveAsync`, `CreateGroupAsync` | Groups |
| `RecordWeightAsync`, `RecordBcsAsync`, `RecordHeatAsync` | Metrics |
| `RecordDeathAsync`, `RecordSaleAsync` | Exit events |
| `ImportCsvAsync` | Herd CSV |
| `SetKiddingsBeforePurchaseAsync` | Parity adjustment |

**Dependencies:** `GoatFarmDbContext`, breeding helpers, finance for sales, audit.

### `IBreedingService` → `BreedingService` (+ `BreedingService.DoeStatus.cs`)

Full breeding lifecycle API — see interface file (50+ methods): page assembly, crosses, scans, births, groups, kids, doe status, buck checks, flushing.

**Dependencies:** `Goat`, `BreedingEvent`, `KiddingRecord`, `BreedingRules`.

### `ISearchService` → `SearchService`

Profile search by tag; composes herd + feed cost snippets.

### `ILookupService` → `LookupService`

Dropdown options (breeds, etc.); `EnsureDefaultsAsync` at startup.

### `ITaskService` → `TaskService`

`FarmTask` CRUD and status transitions.

---

## Feed & milk

### `IFeedService` → `FeedService`

Feed page, prices, plans, mix recipes, fodder pool, purchases, stock check, auto-usage, kid milk diet, feeding groups.

**Dependencies:** `FeedPurchase` ledger posting via finance/cash movement.

### `IMilkService` → `MilkService`

Milk production, sales, waste (legacy surface; products module also uses `IProductsService`).

### `IProductsService` → `ProductsService` (`Extended/`)

Catalog, warehouses, stock movements, milking sessions, slaughter/meat, sales, pricing, transport, allocations.

---

## Finance & ledger

### `IFinanceService` → `FinanceService` (partial: `Phase1`, `Pnl`, `Payroll`, `PartnerAndLock`)

Month P&amp;L page, assets/income/expense/recurring/employees, payroll, partner withdrawals, month close/reopen, cash counts, integrity/refresh books, salary reconciliation, statements.

### `ILedgerService` → `LedgerService` (`Extended/`)

Accounts, transactions, invoices, payables, budgets, profit partners, statements.

### `ICashMovementService` → `CashMovementService`

`SyncAsync` / `RemoveAsync` / `ValidateOutflowAsync` — ledger mirror for operational payments.

### `FinanceMonthLockService`

Not interface-based; injected where needed. Closed month JSON, cash count before close.

### `IDoubleEntryGuardService` → `DoubleEntryGuardService`

Detects duplicate money movements.

### `DuplicateMoneyCheck`

Scoped helper used during finance operations.

---

## Health

### `IVaccineService` → `VaccineService`

Schedules, due lists, purchases, batch history, reminder window.

### `ITreatmentService` → `TreatmentService` (`Extended/`)

Sick goat treatments, recover, delete.

### `IReminderService` → `ReminderService`

Custom reminders CRUD.

---

## Trading & projects

### `ITradingService` → `TradingService` (`Extended/`)

Trading page, master data, entries, cancel/delete.

### `IProjectsService` → `ProjectsService` (`Extended/`)

Projects, expenditures, pay, fixed assets, capitalize, solar logs.

---

## Reporting & metrics

### `IReportsService` → `ReportsService`

Aggregated report DTOs, CSV-oriented data.

### `IStatisticsService` → `StatisticsService`

Dashboard/report statistics (legacy paths).

### `IFarmMetricsService` → `FarmMetricsService`

Doe stages, milk totals, feed cost per litre, pregnancy rate, buck sire counts — **primary dashboard metrics**.

---

## Admin & platform

### `IAuditService` → `AuditService` (`Extended/`)

Append-only audit log, notices, admin page.

### `IApprovalService` → `ApprovalService` (`Extended/`)

Submit/review approval requests; `NeedsApprovalAsync` gate.

### `IApprovalExecutionService` → `ApprovalExecutionService` (`Extended/`)

Executes approved payloads.

### `IUserSettingsService` → `UserSettingsService`

Users, role permissions, password policy, per-user overrides.

### `IPermissionService` → `PermissionService` (**Web** project)

Resolves effective tab permissions for current user (used by filter + assistant tools).

### `IBackupService` → `BackupService` (+ `BackupService.Storage.cs`)

Export/import JSON, stored backups, S3 offsite, scheduled run.

### `IFarmCsvExportService` → `FarmCsvExportService`

Module CSV exports from backup center.

---

## Assistant (AI)

### `IAssistantService` → `AssistantService`

`ChatAsync` — orchestrates OpenAI tool loop with permission checks.

### `ILlmClient` → `OpenAiLlmClient`

OpenAI API wrapper; `IsConfigured` checks API key.

### `IAssistantTool` implementations (`Services/Assistant/Tools/`)

| Tool | Data source |
|------|-------------|
| `GetMilkSummaryTool`, `GetMilkRecordsTool` | Milk / metrics |
| `GetFinanceSummaryTool`, `GetExpensesTool` | Finance (respects visibility) |
| `GetReportsTool` | Reports service |
| `GetDashboardTool` | Dashboard metrics |
| `ResolveNavigationTool` | `AssistantNavigationCatalog` |

### `AssistantConversationStore`

In-memory per-user conversation history (singleton).

---

## Infrastructure helpers

| Type | Role |
|------|------|
| `IGenericRepository<T>` → `GenericRepository<T>` | Generic EF accessor |
| `ScheduledBackupHostedService` | Daily backup timer |
| `QueryMetricsInterceptor` | EF query timing |
| `DatabaseBootstrap` | Migrate + seed orchestration |

---

## Services reusable for future AI write tools (read-only today)

High value for **read** tools already wired; for **future write** tools, prefer calling existing service methods (never raw `DbContext` from assistant):

- `IFarmMetricsService`, `IReportsService`, `ISearchService`, `IGoatService` (read methods)  
- `IFinanceService.GetIntegrityCheckAsync`, `GetStatementAsync`  
- `IBreedingService.GetDoeProfileAsync`, `GetBreedingPageAsync`  
- `IFeedService.GetFeedPageAsync`  

See [AI_ASSISTANT_ROADMAP.md](AI_ASSISTANT_ROADMAP.md).