# Module catalog

Index: [ARCHITECTURE.md](../ARCHITECTURE.md) · APIs: [API_REFERENCE.md](API_REFERENCE.md) · Services: [SERVICE_CATALOG.md](SERVICE_CATALOG.md)

Each module is a **Razor Index page** + **JavaScript module** unless noted. Submodule names reflect UI tabs/sections in JS, not separate routes.

---

## Dashboard

| | |
|--|--|
| **Purpose** | Farm snapshot, KPIs, notices, import/export entry points |
| **Controller** | `DashboardController` |
| **View** | `Views/Dashboard/Index.cshtml` |
| **JS/CSS** | `wwwroot/js/goat-records.js`, `farm-pro.css` |
| **Services** | `IFarmMetricsService`, `IStatisticsService`, `IBackupService`, `IFarmCsvExportService` |
| **Entities** | Aggregates across `Goat`, milk, finance, feed |
| **Permissions** | Tab `dashboard` view; `Dashboard.Stats` view; export/import via `settings` tab |
| **Dependencies** | Herd, breeding metrics, finance visibility rules |
| **Status** | Implemented |

**Routes:** `GET /Dashboard/Index`, `GET /Dashboard/Stats`, `GET /Dashboard/Export`, `POST /Dashboard/Import`.

---

## Herd

| | |
|--|--|
| **Purpose** | Goat registry, groups, weights, BCS, heat, sales, deaths, CSV import, goat card |
| **Controller** | `GoatController`, `LookupController` |
| **View** | `Views/Goat/Index.cshtml`, partials `_HerdPagination`, `Shared/_GoatCardModals` |
| **JS** | `goat-records.js`, `goat-card.js` |
| **Services** | `IGoatService`, `ILookupService`, `ITreatmentService` (recover) |
| **Entities** | `Goat`, `GoatGroup`, `GoatWeightRecord`, `GoatBcsRecord`, `GoatHeatEvent`, `DeathRecord`, `GoatSale`, `CustomFeedingGroup` |
| **Permissions** | Tab `herd`; see [API_REFERENCE.md](API_REFERENCE.md) `GoatController` |
| **Dependencies** | Breeding (status), Finance (sales), Vaccine (health state) |
| **Status** | Implemented |

**Submodules (UI):** filters/paging, bulk move, groups, add/edit goat, weight/BCS/heat modals, sale/death, card drawer, CSV import.

---

## Breeding

| | |
|--|--|
| **Purpose** | Season planning, doe pipeline, crosses, scans, births, kids, mother groups, buck checks, reporting |
| **Controller** | `BreedingController` |
| **View** | `Views/Breeding/Index.cshtml`, `_ReportsSection`, `_BreedingDoeStatusModal` |
| **JS** | `breeding-page.js`, `breeding-doe-status.js` |
| **Services** | `IBreedingService`, `IFarmMetricsService` |
| **Entities** | `Goat`, `BreedingEvent`, `KiddingRecord`, `BuckHealthCheck`, `BreedingEmptyLog` |
| **Permissions** | Tab `breeding` |
| **Dependencies** | Herd, Feed (flushing plans), Finance (optional) |
| **Status** | Implemented |

**Submodules:** Now board, doe profile, groups/buck-in, scan sheet, birth form, kids/weaning, doe status modal, CSV export, pregnancy reconcile.

---

## Products

| | |
|--|--|
| **Purpose** | Milk production/sales/waste, catalog, warehouses, stock, milking sessions, slaughter/meat, pricing, transport, product sales |
| **Controllers** | `ProductsController`, legacy `MilkController` |
| **View** | `Views/Products/Index.cshtml`, `_ProductsShell.cshtml` |
| **JS** | `products-module.js`, `css/products.css` |
| **Services** | `IProductsService`, `IMilkService`, `IFinanceService` (postings) |
| **Entities** | `MilkProduction`, `MilkSale`, `MilkWaste`, `ProductCatalogItem`, `Warehouse`, `StockMovement`, `MilkingSession`, `SlaughterRecord`, `ProductSale`, `TransportShipment`, `ProductCostAllocation`, `ProductPricingProfile`, `DeliveryRoutePricing`, `ClientProductPrice` |
| **Permissions** | Tab `products` (includes former `milk` tab key for migrations) |
| **Dependencies** | Finance ledger, Herd (slaughter tags) |
| **Status** | Implemented; milk UI merged under Products |

---

## Feed

| | |
|--|--|
| **Purpose** | Feed prices, plans, mix recipes, purchases, stock, auto-usage, fodder pool, kid milk diet, feeding groups |
| **Controller** | `FeedController` |
| **View** | `Views/Feed/Index.cshtml` |
| **JS** | `goat-records.js` (feed sections) |
| **Services** | `IFeedService`, `IFinanceService` (purchase accounting) |
| **Entities** | `FeedPrice`, `FeedPlan`, `FeedPlanItem`, `FeedPurchase`, `FeedUsageRecord`, `CustomFeedingGroup` |
| **Permissions** | Tab `feed` |
| **Dependencies** | Finance, Herd statuses for ration mapping |
| **Status** | Implemented |

---

## Trading

| | |
|--|--|
| **Purpose** | Separate commodity trading books (items, stores, parties, accounts, entries) |
| **Controller** | `TradingController` |
| **View** | `Views/Trading/Index.cshtml` |
| **JS** | `trading-module.js`, `trading-parity.css` |
| **Services** | `ITradingService` |
| **Entities** | `TradeItem`, `TradeStore`, `TradeParty`, `TradeAccount`, `TradeExpenseCategory`, `TradeEntry` |
| **Permissions** | Tab `trading` (Manager/Admin default) |
| **Dependencies** | None on farm ledger (isolated); overdraft rules internal |
| **Status** | Implemented |

---

## Health (Vaccines)

| | |
|--|--|
| **Purpose** | Vaccine schedules, history, purchases, treatments, reminders |
| **Controllers** | `VaccineController`, `ReminderController` (same file) |
| **View** | `Views/Vaccine/Index.cshtml` |
| **JS** | `goat-records.js` (health tabs) |
| **Services** | `IVaccineService`, `ITreatmentService`, `IReminderService` |
| **Entities** | `Vaccine`, `VaccinationHistory`, `VaccinePurchase`, `GoatTreatment`, `Reminder` |
| **Permissions** | Tab `vaccines`; reminders share vaccines tab |
| **Dependencies** | Herd, Finance (purchases) |
| **Status** | Implemented |

---

## Finance

| | |
|--|--|
| **Purpose** | P&amp;L month view, assets, income/expense, employees, payroll, partners, ledger, AR/AP, budgets, month close, partner pack |
| **Controller** | `FinanceController` |
| **Views** | `Views/Finance/Index.cshtml`, `PartnerPack.cshtml` |
| **JS** | `finance-ledger.js`, `accounting.css` |
| **Services** | `IFinanceService`, `ILedgerService`, `ICashMovementService`, `FinanceMonthLockService`, `IDoubleEntryGuardService` |
| **Entities** | `Asset`, `Income`, `Expense`, `OwnerInvestment`, `RecurringCost`, `Employee`, `MoneyAccount`, `LedgerTransaction`, `BusinessCustomer`, `CustomerInvoice`, `SupplierPayable`, `BudgetLine`, `ProfitSharePartner` |
| **Permissions** | Tab `finance` |
| **Dependencies** | Feed/vaccine/product purchases post to ledger; month lock affects all dated writes |
| **Status** | Implemented |

**Submodules:** Overview, ledger accounts, transactions, invoices/payables, payroll, partners, integrity/refresh books, monthly closing.

---

## Projects

| | |
|--|--|
| **Purpose** | Capital projects, expenditures, payments, fixed asset register, solar production, capitalization |
| **Controller** | `ProjectsController` |
| **View** | `Views/Projects/Index.cshtml` |
| **JS** | `projects-module.js`, `projects-parity.css` |
| **Services** | `IProjectsService`, `ILedgerService` |
| **Entities** | `FarmProject`, `ProjectExpenditure`, `FixedAssetRegister`, `SolarProductionLog` |
| **Permissions** | Tab `projects` |
| **Dependencies** | Finance accounts |
| **Status** | Implemented |

---

## Reports

| | |
|--|--|
| **Purpose** | Exportable figures, alerts, CSV; respects finance visibility |
| **Controller** | `ReportsController` |
| **View** | `Views/Reports/Index.cshtml` |
| **Services** | `IReportsService`, `IFarmMetricsService`, `IFinanceService` |
| **Permissions** | Tab `reports` |
| **Status** | Implemented |

---

## Tasks

| | |
|--|--|
| **Purpose** | Farm task assignments and status workflow |
| **Controller** | `TasksController` |
| **View** | `Views/Tasks/Index.cshtml` |
| **Services** | `ITaskService` |
| **Entities** | `FarmTask` |
| **Permissions** | Tab `tasks` (Staff: limited edit on tasks) |
| **Status** | Implemented |

---

## Admin

| | |
|--|--|
| **Purpose** | Approvals queue, audit log, notices, notification summary, password change |
| **Controller** | `AdminController` |
| **View** | `Views/Admin/Index.cshtml` |
| **JS** | `admin-module.js` |
| **Services** | `IApprovalService`, `IAuditService`, `IApprovalExecutionService` |
| **Entities** | `ApprovalRequest`, `AuditLogEntry` |
| **Permissions** | Tab `admin`; `Admin.Notices` oddly uses `dashboard` view |
| **Status** | Implemented |

---

## Search

| | |
|--|--|
| **Purpose** | Global tag/RFID lookup and goat profile sidebar |
| **Controller** | `SearchController` |
| **Views** | `Views/Search/Index.cshtml`, `_SearchProfile.cshtml` |
| **Services** | `ISearchService`, `IGoatService` |
| **Permissions** | Tab `search` |
| **Status** | Implemented |

---

## Settings

| | |
|--|--|
| **Purpose** | Users, roles, tab permissions, password policy, per-user overrides |
| **Controller** | `SettingsController` |
| **View** | `Views/Settings/Index.cshtml` |
| **Services** | `IUserSettingsService` |
| **Entities** | Identity users, `AppSettings` (`RolePermissions`, policies) |
| **Permissions** | Tab `settings` (Admin full; Manager/Staff default deny) |
| **Status** | Implemented |

---

## Backup center

| | |
|--|--|
| **Purpose** | Full-farm JSON export/import, CSV exports, stored backups, clear data, run backup now |
| **Controller** | `BackupCenterController` |
| **View** | `Views/BackupCenter/Index.cshtml` |
| **Services** | `IBackupService`, `IFarmCsvExportService` |
| **Permissions** | Tab `backup` |
| **Status** | Implemented |

---

## AI assistant

| | |
|--|--|
| **Purpose** | Natural-language Q&amp;A over farm metrics (read-only tools) |
| **Controller** | `AssistantController` |
| **UI** | `Shared/_AssistantPanel.cshtml` (when `Features:AssistantEnabled`) |
| **Services** | `IAssistantService`, `ILlmClient`, tool implementations |
| **Permissions** | Tab `assistant` view |
| **Status** | Partial — foundation shipped; disabled by default |

---

## Account (authentication)

| | |
|--|--|
| **Purpose** | Login, logout, access denied |
| **Controller** | `AccountController` |
| **Views** | `Views/Account/Login.cshtml`, `AccessDenied.cshtml` |
| **Auth** | Anonymous login; `[AllowAnonymous]` on login actions |
| **Status** | Implemented |