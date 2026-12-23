# Database architecture

Index: [ARCHITECTURE.md](../ARCHITECTURE.md) · Entities: `src/GoatFarm.Domain/Entities/`

## Source of truth

| Layer | Location |
|-------|----------|
| EF model | `GoatFarmDbContext`, entity classes, `EntityConfigurations.cs`, `ExtendedEntityConfigurations.cs` |
| Migrations | `src/GoatFarm.Infrastructure/Persistence/Migrations/` |
| Latest snapshot | `GoatFarmDbContextModelSnapshot.cs` (migration `20261214112657_AddGoatPurchaseReceiptRef` chain) |

**PostgreSQL** is the production store. Schema is applied via `Database.MigrateAsync()` at startup.

### Model vs database

At documentation time, **migrations and snapshot are aligned** (single codebase path). No known drift between EF model and applied migrations. If manual SQL was applied in an environment, treat that environment as **NEEDS VERIFICATION**.

All farm entities inherit audit columns from `BaseEntity`:

| Column | Type | Notes |
|--------|------|-------|
| `Id` | `int` | PK, identity |
| `CreatedDate` | `timestamp` | UTC default at insert |
| `UpdatedDate` | `timestamp` | UTC, updated on changes |

---

## Identity tables (ASP.NET Core Identity)

| Table | Entity |
|-------|--------|
| `AspNetUsers` | `ApplicationUser` (+ `FullName`, `PermissionsJson`, `UsesRolePermissions`) |
| `AspNetRoles` | `IdentityRole` |
| `AspNetUserRoles` | join |
| `AspNetUserClaims`, `AspNetRoleClaims`, `AspNetUserLogins`, `AspNetUserTokens` | standard Identity |

---

## Farm tables (alphabetical)

Each row links the **EF entity** to the **physical table**. Column detail is taken from entity properties; see configuration files for indexes, FK delete behaviors, and precision.

| Table | Entity | Primary relationships |
|-------|--------|------------------------|
| `AppSettings` | `AppSetting` | Key/value JSON (`RolePermissions`, finance month locks, feed settings, …) |
| `ApprovalRequests` | `ApprovalRequest` | Workflow payload |
| `Assets` | `Asset` | Finance capital |
| `AuditLogEntries` | `AuditLogEntry` | Admin audit |
| `BreedingEmptyLogs` | `BreedingEmptyLog` | Doe → empty cycle |
| `BreedingEvents` | `BreedingEvent` | Doe, optional Buck |
| `BuckHealthChecks` | `BuckHealthCheck` | Buck goat |
| `BudgetLines` | `BudgetLine` | Monthly budget |
| `BusinessCustomers` | `BusinessCustomer` | AR |
| `ClientProductPrices` | `ClientProductPrice` | Customer × product price |
| `CustomFeedingGroups` | `CustomFeedingGroup` | Custom ration groups |
| `CustomerInvoices` | `CustomerInvoice` | Customer FK |
| `DeathRecords` | `DeathRecord` | Goat |
| `DeliveryRoutePricings` | `DeliveryRoutePricing` | Logistics pricing |
| `Employees` | `Employee` | Payroll |
| `Expenses` | `Expense` | Finance |
| `FarmProjects` | `FarmProject` | Projects |
| `FarmTasks` | `FarmTask` | Tasks |
| `FeedPlanItems` | `FeedPlanItem` | FeedPlan |
| `FeedPlans` | `FeedPlan` | Status-based rations |
| `FeedPrices` | `FeedPrice` | Feed type catalog |
| `FeedPurchases` | `FeedPurchase` | Stock in |
| `FeedUsageRecords` | `FeedUsageRecord` | Consumption |
| `FixedAssetRegisters` | `FixedAssetRegister` | Optional Project |
| `GoatBcsRecords` | `GoatBcsRecord` | Goat |
| `GoatGroups` | `GoatGroup` | 1:N Goats |
| `GoatHeatEvents` | `GoatHeatEvent` | Goat |
| `Goats` | `Goat` | Group, Sire, Dam, KiddingRecord, CustomFeedingGroup |
| `GoatSales` | `GoatSale` | Goat |
| `GoatTreatments` | `GoatTreatment` | Goat health |
| `GoatWeightRecords` | `GoatWeightRecord` | Goat |
| `Incomes` | `Income` | Finance |
| `KiddingRecords` | `KiddingRecord` | Doe, BreedingEvent, Kids |
| `LedgerTransactions` | `LedgerTransaction` | MoneyAccount(s), `SourceType`/`SourceId` |
| `MilkingSessions` | `MilkingSession` | Products ops |
| `MilkProductions` | `MilkProduction` | Products |
| `MilkSales` | `MilkSale` | Products |
| `MilkWastes` | `MilkWaste` | Products |
| `MoneyAccounts` | `MoneyAccount` | Ledger |
| `OwnerInvestments` | `OwnerInvestment` | Partner funding |
| `ProductCatalogItems` | `ProductCatalogItem` | SKU catalog |
| `ProductCostAllocations` | `ProductCostAllocation` | Costing |
| `ProductPricingProfiles` | `ProductPricingProfile` | Pricing |
| `ProductSales` | `ProductSale` | Revenue |
| `ProfitSharePartners` | `ProfitSharePartner` | Equity % |
| `ProjectExpenditures` | `ProjectExpenditure` | Project, MoneyAccount |
| `RecurringCosts` | `RecurringCost` | Finance |
| `Reminders` | `Reminder` | Health calendar |
| `SlaughterRecords` | `SlaughterRecord` | Meat processing |
| `SolarProductionLogs` | `SolarProductionLog` | Optional Project |
| `StockMovements` | `StockMovement` | Warehouse inventory |
| `SupplierPayables` | `SupplierPayable` | AP |
| `TradeAccounts` | `TradeAccount` | Trading |
| `TradeEntries` | `TradeEntry` | Trading lines |
| `TradeExpenseCategories` | `TradeExpenseCategory` | Trading |
| `TradeItems` | `TradeItem` | Trading |
| `TradeParties` | `TradeParty` | Trading |
| `TradeStores` | `TradeStore` | Trading |
| `TransportShipments` | `TransportShipment` | Logistics |
| `VaccinationHistories` | `VaccinationHistory` | Goat, Vaccine |
| `VaccinePurchases` | `VaccinePurchase` | Stock |
| `Vaccines` | `Vaccine` | Schedule definitions |
| `Warehouses` | `Warehouse` | Stock locations |

**Total farm tables:** 63 (+ 7 Identity).

---

## Key entity columns (`Goats`)

See `src/GoatFarm.Domain/Entities/Entities.cs` class `Goat`.

| Column / property | Type (CLR) | Required | Notes |
|-------------------|------------|----------|-------|
| `Tag` | string | yes | Unique business key |
| `Name`, `Comment`, `Breed` | string | breed required | |
| `Gender`, `Status`, `Source` | enums | yes | `GoatGender`, `GoatStatus`, `GoatSource` |
| `PurchasePrice` | decimal | | |
| `PurchaseReceiptRef` | string? | | Shared receipt for batch purchases |
| `EventDate` | DateOnly | yes | Birth/purchase anchor |
| `DateOfBirth` | DateOnly? | | Bought goats |
| `DateOfBirthIsEstimated` | bool | | |
| `GroupId` | int? | FK → `GoatGroups` | |
| `PrepCrossDate`, `MatedDate`, `BuckTag` | | | Breeding pipeline |
| `UltrasoundDate`, `KidsCount` | | | |
| `IsArchived`, `ArchivedReason`, `ArchivedDate` | | | Soft removal |
| `BreedingStage`, `HealthState` | enums | | |
| `SireId`, `DamId` | int? | self-FK | Pedigree |
| `SireTagText`, `DamTagText` | string? | | External parents |
| `KiddingRecordId` | int? | FK | Birth link |
| `WeanDate`, `WeanMethod` | | | |
| `KidMilkType`, `KidHealthTag`, `YoungClass` | enums | | Kid fields |
| `MotherGroupId`, `KiddingsBeforePurchase` | | | Parity / litter groups |
| `CustomFeedingGroupId` | int? | FK | Feed |

Indexes and delete behaviors: `GoatConfiguration` in `EntityConfigurations.cs`.

---

## Financial and accounting relationships

```mermaid
erDiagram
  MoneyAccounts ||--o{ LedgerTransactions : account
  MoneyAccounts ||--o{ LedgerTransactions : counterAccount
  LedgerTransactions }o--|| Expenses : sourceKey
  LedgerTransactions }o--|| Incomes : sourceKey
  LedgerTransactions }o--|| FeedPurchases : sourceKey
  LedgerTransactions }o--|| VaccinePurchases : sourceKey
  BusinessCustomers ||--o{ CustomerInvoices : customer
  SupplierPayables }o--|| FeedPurchases : optional link
  ProfitSharePartners ||--o{ OwnerInvestments : partner names
  ProjectExpenditures }o--|| MoneyAccounts : payment
  ProductSales }o--|| ProductCatalogItems : product
```

- **Posting pattern:** Operational tables store amounts; `ICashMovementService.SyncAsync` mirrors cash into `LedgerTransactions` with `Reference` keys parsed to `SourceType`/`SourceId` on save (`GoatFarmDbContext.StampLedgerSourceKeys`).
- **Month close:** Not a table — closed months stored as JSON in `AppSettings` key `Finance.ClosedMonths` (`FinanceMonthLockService`).
- **Trading:** `TradeEntry` does not FK to `LedgerTransaction` (separate books).

---

## Herd / breeding core ER (simplified)

```mermaid
erDiagram
  GoatGroups ||--o{ Goats : group
  Goats ||--o{ GoatWeightRecords : weights
  Goats ||--o{ BreedingEvents : doe
  Goats ||--o{ KiddingRecords : doe
  KiddingRecords ||--o{ Goats : kids
  BreedingEvents ||--o| KiddingRecords : event
  Goats ||--o{ VaccinationHistories : histories
  Vaccines ||--o{ VaccinationHistories : vaccine
```

---

## Enum storage

Enums map to PostgreSQL `integer` columns unless configured otherwise. Key enums:

| Enum | Used for |
|------|----------|
| `GoatStatus`, `GoatGender`, `GoatSource` | Herd |
| `BreedingStage`, `BreedingOutcome`, `KiddingEase` | Breeding |
| `LedgerTransactionKind`, `MoneyAccountKind` | Ledger |
| `TradeEntryType`, `TradeAccountType` | Trading |
| `InvoiceStatus`, `PayableStatus` | AR/AP |
| `ApprovalStatus`, `AuditAction` | Admin |

Full list: `src/GoatFarm.Domain/Enums/`.

---

## Migrations inventory (recent)

| Migration | Theme |
|-----------|--------|
| `AddGoatPurchaseReceiptRef` | Shared purchase receipt on goats |
| `LedgerSourceKeysFeedShortfall` | Ledger source typing |
| `EmployeeServiceDates` | HR fields |
| `VaccineMinAgeAndBeforeKidding` | Vaccine rules |
| `FeedPurchaseAccountingAndKidDiet` | Feed ↔ finance |
| `AddProductSaleInvoice` | Product sales |
| `ExtendTradingParity` | Trading module |
| `AddHerdPrototypeParity` | Herd/breeding parity |

Full history: 30+ migrations under `Persistence/Migrations/`.

---

## Delete behaviors

Configured per relationship in `EntityConfigurations` / `ExtendedEntityConfigurations` (e.g. restrict on goat lineage, cascade on owned children where safe). Inspect the specific `IEntityTypeConfiguration` before adding FKs.

---

## Indexes and constraints (summary)

Fluent API indexes are defined in `EntityConfigurations.cs` and `ExtendedEntityConfigurations.cs`. Full extract: [ARCHITECTURE_VALIDATION_REPORT.md](ARCHITECTURE_VALIDATION_REPORT.md) §5.2. Notable rules:

- Unique `Goats.Tag`, unique `KiddingRecords.ClientRequestId`, unique filtered `LedgerTransactions (SourceType, SourceId)`  
- Unique `AppSettings.Key`, unique `FeedPrices.FeedType`, unique `GoatGroups.Name`  
- Composite indexes on archived herd filters, vaccination history, farm tasks  

---

## Related

- [BUSINESS_RULES.md](BUSINESS_RULES.md) — month lock, posting rules  
- [SERVICE_CATALOG.md](SERVICE_CATALOG.md) — data access owners  