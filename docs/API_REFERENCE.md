# API reference

Master index: [ARCHITECTURE.md](../ARCHITECTURE.md). Permission source of truth: `src/GoatFarm.Web/Authorization/FarmPermissionMap.cs`.

## Conventions

- **Base URL:** application root (no `/api` prefix).
- **Routing:** `{controller}/{action}/{id?}` (see `Program.cs`).
- **Auth:** Cookie session required unless noted. Global fallback policy: authenticated user.
- **CSRF:** Mutating requests require antiforgery token (`X-CSRF-TOKEN` header); see `site.js` / module JS.
- **Permissions:** Each mapped action requires the listed **tab** + **action** (`view|add|edit|delete`). Enforced by `FarmPermissionFilter`.
- **HTTP verbs:** Most JSON endpoints use `[HttpPost]`/`[HttpGet]`/`[HttpPut]`/`[HttpDelete]` on the action method. Inspect the controller for the exact verb; the table below marks `POST/GET*` when not inlined.
- **DTOs:** Request bodies use `GoatFarm.Application.ViewModels.*` types named `Create*`, `Save*`, `Record*` matching the action. Responses are typically anonymous JSON from services or `Json(viewModel)`.
- **Errors:** Validation failures and business rule violations return JSON error payloads or 400 via middleware; 403 when permission denied.

## Unmapped / open endpoints

| Method | Route | Controller | Auth | Notes |
|--------|-------|------------|------|-------|
| GET | `/Account/Login` | Account | Anonymous | Login form |
| POST | `/Account/Login` | Account | Anonymous | `LoginViewModel` |
| POST | `/Account/Logout` | Account | Authenticated | |
| GET | `/Account/AccessDenied` | Account | Authenticated | |
| GET | `/Home/*` | Home | Authenticated | `OpenControllers` — only Home |
| GET | `/{Controller}/Index` | All modules | Tab `view` on Index | Razor shell pages |

`Index` actions are authorized via `FarmPermissionMap.IndexTabs` (controller name → tab).

## Service mapping

Controllers are thin: they delegate to the service listed in [SERVICE_CATALOG.md](SERVICE_CATALOG.md) for that module.

---
### AdminController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `Approvals` | POST/GET* | `/Admin/Approvals` | `Admin` | `View` |
| `AuditLog` | POST/GET* | `/Admin/AuditLog` | `Admin` | `View` |
| `ChangePassword` | POST/GET* | `/Admin/ChangePassword` | `Admin` | `Edit` |
| `ExportAuditCsv` | POST/GET* | `/Admin/ExportAuditCsv` | `Admin` | `View` |
| `Notices` | POST/GET* | `/Admin/Notices` | `Dashboard` | `View` |
| `NotificationSummary` | POST/GET* | `/Admin/NotificationSummary` | `Admin` | `View` |
| `PendingApprovalCount` | POST/GET* | `/Admin/PendingApprovalCount` | `Admin` | `View` |
| `ReviewApproval` | POST/GET* | `/Admin/ReviewApproval` | `Admin` | `Edit` |

### AssistantController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `Chat` | POST/GET* | `/Assistant/Chat` | `Assistant` | `View` |

### BackupCenterController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `ClearFarmData` | POST/GET* | `/BackupCenter/ClearFarmData` | `Backup` | `Edit` |
| `DownloadStored` | POST/GET* | `/BackupCenter/DownloadStored` | `Backup` | `View` |
| `Export` | POST/GET* | `/BackupCenter/Export` | `Backup` | `View` |
| `ExportCsv` | POST/GET* | `/BackupCenter/ExportCsv` | `Backup` | `View` |
| `Import` | POST/GET* | `/BackupCenter/Import` | `Backup` | `Edit` |
| `RunNow` | POST/GET* | `/BackupCenter/RunNow` | `Backup` | `Edit` |

### BreedingController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `AddDoe` | POST/GET* | `/Breeding/AddDoe` | `Breeding` | `Add` |
| `ApplyFlushingPlan` | POST/GET* | `/Breeding/ApplyFlushingPlan` | `Breeding` | `Edit` |
| `AutoAssignMotherGroups` | POST/GET* | `/Breeding/AutoAssignMotherGroups` | `Breeding` | `Edit` |
| `BulkWeanKids` | POST/GET* | `/Breeding/BulkWeanKids` | `Breeding` | `Edit` |
| `ChangeDoeStatus` | POST/GET* | `/Breeding/ChangeDoeStatus` | `Breeding` | `Edit` |
| `ChangeDoeStatusBulk` | POST/GET* | `/Breeding/ChangeDoeStatusBulk` | `Breeding` | `Edit` |
| `CheckCross` | POST/GET* | `/Breeding/CheckCross` | `Breeding` | `View` |
| `ClearMistake` | POST/GET* | `/Breeding/ClearMistake` | `Breeding` | `Delete` |
| `CloseGroup` | POST/GET* | `/Breeding/CloseGroup` | `Breeding` | `Edit` |
| `CreateGroup` | POST/GET* | `/Breeding/CreateGroup` | `Breeding` | `Add` |
| `CreateMotherGroup` | POST/GET* | `/Breeding/CreateMotherGroup` | `Breeding` | `Add` |
| `CrossFromPrep` | POST/GET* | `/Breeding/CrossFromPrep` | `Breeding` | `Add` |
| `DeleteGroup` | POST/GET* | `/Breeding/DeleteGroup` | `Breeding` | `Delete` |
| `DoeProfile` | POST/GET* | `/Breeding/DoeProfile` | `Breeding` | `View` |
| `DoeStatusContext` | POST/GET* | `/Breeding/DoeStatusContext` | `Breeding` | `View` |
| `ExportCsv` | POST/GET* | `/Breeding/ExportCsv` | `Breeding` | `View` |
| `GetData` | POST/GET* | `/Breeding/GetData` | `Breeding` | `View` |
| `GroupCards` | POST/GET* | `/Breeding/GroupCards` | `Breeding` | `View` |
| `GroupPicker` | POST/GET* | `/Breeding/GroupPicker` | `Breeding` | `View` |
| `Groups` | POST/GET* | `/Breeding/Groups` | `Breeding` | `View` |
| `LookupTag` | POST/GET* | `/Breeding/LookupTag` | `Breeding` | `View` |
| `MarkKidded` | POST/GET* | `/Breeding/MarkKidded` | `Breeding` | `Edit` |
| `MoveMothersToGroup` | POST/GET* | `/Breeding/MoveMothersToGroup` | `Breeding` | `Edit` |
| `PutBuckIn` | POST/GET* | `/Breeding/PutBuckIn` | `Breeding` | `Edit` |
| `ReconcilePregnancy` | POST/GET* | `/Breeding/ReconcilePregnancy` | `Breeding` | `Edit` |
| `RecordAbortion` | POST/GET* | `/Breeding/RecordAbortion` | `Breeding` | `Edit` |
| `RecordBirth` | POST/GET* | `/Breeding/RecordBirth` | `Breeding` | `Add` |
| `RecordBuckCheck` | POST/GET* | `/Breeding/RecordBuckCheck` | `Breeding` | `Edit` |
| `RecordCross` | POST/GET* | `/Breeding/RecordCross` | `Breeding` | `Add` |
| `RecordKidWeanWeight` | POST/GET* | `/Breeding/RecordKidWeanWeight` | `Breeding` | `Edit` |
| `RecordPrep` | POST/GET* | `/Breeding/RecordPrep` | `Breeding` | `Add` |
| `RecordReturnedToHeat` | POST/GET* | `/Breeding/RecordReturnedToHeat` | `Breeding` | `Edit` |
| `RecordUltrasound` | POST/GET* | `/Breeding/RecordUltrasound` | `Breeding` | `Edit` |
| `RemoveCross` | POST/GET* | `/Breeding/RemoveCross` | `Breeding` | `Delete` |
| `RemoveGroupMember` | POST/GET* | `/Breeding/RemoveGroupMember` | `Breeding` | `Edit` |
| `RemovePrep` | POST/GET* | `/Breeding/RemovePrep` | `Breeding` | `Delete` |
| `ReopenGroup` | POST/GET* | `/Breeding/ReopenGroup` | `Breeding` | `Edit` |
| `SaveScanBatch` | POST/GET* | `/Breeding/SaveScanBatch` | `Breeding` | `Edit` |
| `ScanSheet` | POST/GET* | `/Breeding/ScanSheet` | `Breeding` | `View` |
| `StageAction` | POST/GET* | `/Breeding/StageAction` | `Breeding` | `Edit` |
| `TakeBuckOut` | POST/GET* | `/Breeding/TakeBuckOut` | `Breeding` | `Edit` |
| `UndoGroupCrosses` | POST/GET* | `/Breeding/UndoGroupCrosses` | `Breeding` | `Delete` |
| `UpdateKiddingDam` | POST/GET* | `/Breeding/UpdateKiddingDam` | `Breeding` | `Edit` |
| `UpdateKidField` | POST/GET* | `/Breeding/UpdateKidField` | `Breeding` | `Edit` |
| `UpdateKidWeanRule` | POST/GET* | `/Breeding/UpdateKidWeanRule` | `Breeding` | `Edit` |
| `UpdateSeason` | POST/GET* | `/Breeding/UpdateSeason` | `Breeding` | `Edit` |

### DashboardController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `Export` | POST/GET* | `/Dashboard/Export` | `Settings` | `View` |
| `Import` | POST/GET* | `/Dashboard/Import` | `Settings` | `Edit` |
| `Stats` | POST/GET* | `/Dashboard/Stats` | `Dashboard` | `View` |

### FeedController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `AddFeedingGroup` | POST/GET* | `/Feed/AddFeedingGroup` | `Feed` | `Add` |
| `AddFeedType` | POST/GET* | `/Feed/AddFeedType` | `Feed` | `Add` |
| `AddFodderPoolItem` | POST/GET* | `/Feed/AddFodderPoolItem` | `Feed` | `Add` |
| `AddPurchase` | POST/GET* | `/Feed/AddPurchase` | `Feed` | `Add` |
| `DeleteFeedingGroup` | POST/GET* | `/Feed/DeleteFeedingGroup` | `Feed` | `Delete` |
| `DeleteFeedType` | POST/GET* | `/Feed/DeleteFeedType` | `Feed` | `Delete` |
| `DeletePurchase` | POST/GET* | `/Feed/DeletePurchase` | `Feed` | `Delete` |
| `GetData` | POST/GET* | `/Feed/GetData` | `Feed` | `View` |
| `GetFeedSettings` | POST/GET* | `/Feed/GetFeedSettings` | `Feed` | `View` |
| `GetFodderPool` | POST/GET* | `/Feed/GetFodderPool` | `Feed` | `View` |
| `GetKidMilkDiet` | POST/GET* | `/Feed/GetKidMilkDiet` | `Feed` | `View` |
| `GetMixRecipe` | POST/GET* | `/Feed/GetMixRecipe` | `Feed` | `View` |
| `RebuildStock` | POST/GET* | `/Feed/RebuildStock` | `Feed` | `Edit` |
| `RemoveFodderPoolItem` | POST/GET* | `/Feed/RemoveFodderPoolItem` | `Feed` | `Delete` |
| `RunAutoUsage` | POST/GET* | `/Feed/RunAutoUsage` | `Feed` | `Edit` |
| `SaveKidMilkDiet` | POST/GET* | `/Feed/SaveKidMilkDiet` | `Feed` | `Edit` |
| `SaveStockCheck` | POST/GET* | `/Feed/SaveStockCheck` | `Feed` | `Edit` |
| `UpdateDirectPlan` | POST/GET* | `/Feed/UpdateDirectPlan` | `Feed` | `Edit` |
| `UpdateFeedSeason` | POST/GET* | `/Feed/UpdateFeedSeason` | `Feed` | `Edit` |
| `UpdateFeedSettings` | POST/GET* | `/Feed/UpdateFeedSettings` | `Feed` | `Edit` |
| `UpdateFodderPool` | POST/GET* | `/Feed/UpdateFodderPool` | `Feed` | `Edit` |
| `UpdateMixRecipe` | POST/GET* | `/Feed/UpdateMixRecipe` | `Feed` | `Edit` |
| `UpdateMixRecipeForStatus` | POST/GET* | `/Feed/UpdateMixRecipeForStatus` | `Feed` | `Edit` |
| `UpdatePlan` | POST/GET* | `/Feed/UpdatePlan` | `Feed` | `Edit` |
| `UpdatePrice` | POST/GET* | `/Feed/UpdatePrice` | `Feed` | `Edit` |
| `UpdatePurchase` | POST/GET* | `/Feed/UpdatePurchase` | `Feed` | `Edit` |
| `UpdateStock` | POST/GET* | `/Feed/UpdateStock` | `Feed` | `Edit` |

### FinanceController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `AddAsset` | POST/GET* | `/Finance/AddAsset` | `Finance` | `Add` |
| `AddEmployee` | POST/GET* | `/Finance/AddEmployee` | `Finance` | `Add` |
| `AddExpense` | POST/GET* | `/Finance/AddExpense` | `Finance` | `Add` |
| `AddIncome` | POST/GET* | `/Finance/AddIncome` | `Finance` | `Add` |
| `AddOwnerInvestment` | POST/GET* | `/Finance/AddOwnerInvestment` | `Finance` | `Add` |
| `AddPartnerWithdrawal` | POST/GET* | `/Finance/AddPartnerWithdrawal` | `Finance` | `Add` |
| `AddRecurringCost` | POST/GET* | `/Finance/AddRecurringCost` | `Finance` | `Add` |
| `CloseFinanceMonth` | POST/GET* | `/Finance/CloseFinanceMonth` | `Finance` | `Edit` |
| `DeleteAsset` | POST/GET* | `/Finance/DeleteAsset` | `Finance` | `Delete` |
| `DeleteEmployee` | POST/GET* | `/Finance/DeleteEmployee` | `Finance` | `Delete` |
| `DeleteExpense` | POST/GET* | `/Finance/DeleteExpense` | `Finance` | `Delete` |
| `DeleteIncome` | POST/GET* | `/Finance/DeleteIncome` | `Finance` | `Delete` |
| `DeleteInvoice` | POST/GET* | `/Finance/DeleteInvoice` | `Finance` | `Delete` |
| `DeleteLedgerTransaction` | POST/GET* | `/Finance/DeleteLedgerTransaction` | `Finance` | `Delete` |
| `DeleteOwnerInvestment` | POST/GET* | `/Finance/DeleteOwnerInvestment` | `Finance` | `Delete` |
| `DeletePayable` | POST/GET* | `/Finance/DeletePayable` | `Finance` | `Delete` |
| `DeleteRecurringCost` | POST/GET* | `/Finance/DeleteRecurringCost` | `Finance` | `Delete` |
| `FundLivestockAsOwner` | POST/GET* | `/Finance/FundLivestockAsOwner` | `Finance` | `Edit` |
| `GetData` | POST/GET* | `/Finance/GetData` | `Finance` | `View` |
| `IntegrityCheck` | POST/GET* | `/Finance/IntegrityCheck` | `Finance` | `View` |
| `LedgerData` | POST/GET* | `/Finance/LedgerData` | `Finance` | `View` |
| `PartnerPack` | POST/GET* | `/Finance/PartnerPack` | `Finance` | `View` |
| `PayPayable` | POST/GET* | `/Finance/PayPayable` | `Finance` | `Add` |
| `ReceiveInvoice` | POST/GET* | `/Finance/ReceiveInvoice` | `Finance` | `Add` |
| `RecordPayrollPayment` | POST/GET* | `/Finance/RecordPayrollPayment` | `Finance` | `Add` |
| `RefreshBooks` | POST/GET* | `/Finance/RefreshBooks` | `Finance` | `Edit` |
| `RelinkUnpostedMoney` | POST/GET* | `/Finance/RelinkUnpostedMoney` | `Finance` | `Edit` |
| `ReopenFinanceMonth` | POST/GET* | `/Finance/ReopenFinanceMonth` | `Finance` | `Edit` |
| `SalaryReconciliation` | POST/GET* | `/Finance/SalaryReconciliation` | `Finance` | `View` |
| `SaveBudgetLine` | POST/GET* | `/Finance/SaveBudgetLine` | `Finance` | `Edit` |
| `SaveBusinessCustomer` | POST/GET* | `/Finance/SaveBusinessCustomer` | `Finance` | `Add` |
| `SaveCustomerInvoice` | POST/GET* | `/Finance/SaveCustomerInvoice` | `Finance` | `Add` |
| `SaveLedgerTransaction` | POST/GET* | `/Finance/SaveLedgerTransaction` | `Finance` | `Add` |
| `SaveMoneyAccount` | POST/GET* | `/Finance/SaveMoneyAccount` | `Finance` | `Edit` |
| `SaveMonthlyCashCount` | POST/GET* | `/Finance/SaveMonthlyCashCount` | `Finance` | `Edit` |
| `SaveProfitPartner` | POST/GET* | `/Finance/SaveProfitPartner` | `Finance` | `Edit` |
| `SaveSupplierPayable` | POST/GET* | `/Finance/SaveSupplierPayable` | `Finance` | `Add` |
| `SetOpeningBalance` | POST/GET* | `/Finance/SetOpeningBalance` | `Finance` | `Edit` |
| `Statement` | POST/GET* | `/Finance/Statement` | `Finance` | `View` |
| `UpdateAsset` | POST/GET* | `/Finance/UpdateAsset` | `Finance` | `Edit` |
| `UpdateEmployee` | POST/GET* | `/Finance/UpdateEmployee` | `Finance` | `Edit` |
| `UpdateExpense` | POST/GET* | `/Finance/UpdateExpense` | `Finance` | `Edit` |
| `UpdateIncome` | POST/GET* | `/Finance/UpdateIncome` | `Finance` | `Edit` |
| `UpdateOwnerInvestment` | POST/GET* | `/Finance/UpdateOwnerInvestment` | `Finance` | `Edit` |
| `UpdateRecurringCost` | POST/GET* | `/Finance/UpdateRecurringCost` | `Finance` | `Edit` |

### GoatController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `BulkMove` | POST/GET* | `/Goat/BulkMove` | `Herd` | `Edit` |
| `Card` | POST/GET* | `/Goat/Card` | `Herd` | `View` |
| `Create` | POST/GET* | `/Goat/Create` | `Herd` | `Add` |
| `CreateGroup` | POST/GET* | `/Goat/CreateGroup` | `Herd` | `Add` |
| `Delete` | POST/GET* | `/Goat/Delete` | `Herd` | `Delete` |
| `GetAll` | POST/GET* | `/Goat/GetAll` | `Herd` | `View` |
| `GetByTag` | POST/GET* | `/Goat/GetByTag` | `Herd` | `View` |
| `ImportCsv` | POST/GET* | `/Goat/ImportCsv` | `Herd` | `Add` |
| `ParentOptions` | POST/GET* | `/Goat/ParentOptions` | `Herd` | `View` |
| `RecordBcs` | POST/GET* | `/Goat/RecordBcs` | `Herd` | `Edit` |
| `RecordDeath` | POST/GET* | `/Goat/RecordDeath` | `Herd` | `Edit` |
| `RecordHeat` | POST/GET* | `/Goat/RecordHeat` | `Herd` | `Edit` |
| `RecordSale` | POST/GET* | `/Goat/RecordSale` | `Herd` | `Edit` |
| `RecordWeight` | POST/GET* | `/Goat/RecordWeight` | `Herd` | `Edit` |
| `RecoverTreatment` | POST/GET* | `/Goat/RecoverTreatment` | `Herd` | `Edit` |
| `SaleFormData` | POST/GET* | `/Goat/SaleFormData` | `Herd` | `View` |
| `SetKiddingsBeforePurchase` | POST/GET* | `/Goat/SetKiddingsBeforePurchase` | `Herd` | `Edit` |
| `Update` | POST/GET* | `/Goat/Update` | `Herd` | `Edit` |

### LookupController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `AddOption` | POST/GET* | `/Lookup/AddOption` | `Herd` | `Add` |
| `Get` | POST/GET* | `/Lookup/Get` | `Herd` | `View` |

### MilkController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `AddProduction` | POST/GET* | `/Milk/AddProduction` | `Products` | `Add` |
| `AddSale` | POST/GET* | `/Milk/AddSale` | `Products` | `Add` |
| `AddWaste` | POST/GET* | `/Milk/AddWaste` | `Products` | `Add` |
| `DeleteProduction` | POST/GET* | `/Milk/DeleteProduction` | `Products` | `Delete` |
| `DeleteSale` | POST/GET* | `/Milk/DeleteSale` | `Products` | `Delete` |
| `DeleteWaste` | POST/GET* | `/Milk/DeleteWaste` | `Products` | `Delete` |
| `GetData` | POST/GET* | `/Milk/GetData` | `Products` | `View` |
| `UpdateProduction` | POST/GET* | `/Milk/UpdateProduction` | `Products` | `Edit` |
| `UpdateSale` | POST/GET* | `/Milk/UpdateSale` | `Products` | `Edit` |
| `UpdateWaste` | POST/GET* | `/Milk/UpdateWaste` | `Products` | `Edit` |

### ProductsController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `DeleteCatalog` | POST/GET* | `/Products/DeleteCatalog` | `Products` | `Delete` |
| `DeleteClientProductPrice` | POST/GET* | `/Products/DeleteClientProductPrice` | `Products` | `Delete` |
| `DeleteDeliveryRoute` | POST/GET* | `/Products/DeleteDeliveryRoute` | `Products` | `Delete` |
| `DeleteProductCostAllocation` | POST/GET* | `/Products/DeleteProductCostAllocation` | `Products` | `Delete` |
| `DeleteProductPricing` | POST/GET* | `/Products/DeleteProductPricing` | `Products` | `Delete` |
| `DeleteTransportShipment` | POST/GET* | `/Products/DeleteTransportShipment` | `Products` | `Delete` |
| `GetData` | POST/GET* | `/Products/GetData` | `Products` | `View` |
| `SaveCatalog` | POST/GET* | `/Products/SaveCatalog` | `Products` | `Edit` |
| `SaveClientProductPrice` | POST/GET* | `/Products/SaveClientProductPrice` | `Products` | `Edit` |
| `SaveDeliveryRoute` | POST/GET* | `/Products/SaveDeliveryRoute` | `Products` | `Add` |
| `SaveMeatCut` | POST/GET* | `/Products/SaveMeatCut` | `Products` | `Add` |
| `SaveMeatSplit` | POST/GET* | `/Products/SaveMeatSplit` | `Products` | `Add` |
| `SaveMilkingSession` | POST/GET* | `/Products/SaveMilkingSession` | `Products` | `Add` |
| `SaveMilkingSessionNames` | POST/GET* | `/Products/SaveMilkingSessionNames` | `Products` | `Edit` |
| `SavePasteurization` | POST/GET* | `/Products/SavePasteurization` | `Products` | `Add` |
| `SaveProductCostAllocation` | POST/GET* | `/Products/SaveProductCostAllocation` | `Products` | `Add` |
| `SaveProductDropdownOptions` | POST/GET* | `/Products/SaveProductDropdownOptions` | `Products` | `Edit` |
| `SaveProductPricing` | POST/GET* | `/Products/SaveProductPricing` | `Products` | `Edit` |
| `SaveSale` | POST/GET* | `/Products/SaveSale` | `Products` | `Add` |
| `SaveSlaughter` | POST/GET* | `/Products/SaveSlaughter` | `Products` | `Add` |
| `SaveStockMovement` | POST/GET* | `/Products/SaveStockMovement` | `Products` | `Add` |
| `SaveTransportShipment` | POST/GET* | `/Products/SaveTransportShipment` | `Products` | `Add` |
| `SaveWarehouse` | POST/GET* | `/Products/SaveWarehouse` | `Products` | `Edit` |

### ProjectsController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `CapitalizeProject` | POST/GET* | `/Projects/CapitalizeProject` | `Projects` | `Edit` |
| `DeleteExpenditure` | POST/GET* | `/Projects/DeleteExpenditure` | `Projects` | `Delete` |
| `DeleteFixedAsset` | POST/GET* | `/Projects/DeleteFixedAsset` | `Projects` | `Delete` |
| `DeleteProject` | POST/GET* | `/Projects/DeleteProject` | `Projects` | `Delete` |
| `GetData` | POST/GET* | `/Projects/GetData` | `Projects` | `View` |
| `PayExpenditure` | POST/GET* | `/Projects/PayExpenditure` | `Projects` | `Edit` |
| `SaveExpenditure` | POST/GET* | `/Projects/SaveExpenditure` | `Projects` | `Add` |
| `SaveFixedAsset` | POST/GET* | `/Projects/SaveFixedAsset` | `Projects` | `Add` |
| `SaveProject` | POST/GET* | `/Projects/SaveProject` | `Projects` | `Add` |
| `SaveSolarLog` | POST/GET* | `/Projects/SaveSolarLog` | `Projects` | `Add` |

### ReminderController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `Create` | POST/GET* | `/Reminder/Create` | `Vaccines` | `Add` |
| `Delete` | POST/GET* | `/Reminder/Delete` | `Vaccines` | `Delete` |
| `GetAll` | POST/GET* | `/Reminder/GetAll` | `Vaccines` | `View` |
| `Update` | POST/GET* | `/Reminder/Update` | `Vaccines` | `Edit` |

### ReportsController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `GetData` | POST/GET* | `/Reports/GetData` | `Reports` | `View` |

### SearchController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `Lookup` | POST/GET* | `/Search/Lookup` | `Search` | `View` |

### SettingsController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `CreateUser` | POST/GET* | `/Settings/CreateUser` | `Settings` | `Add` |
| `DeleteUser` | POST/GET* | `/Settings/DeleteUser` | `Settings` | `Delete` |
| `GetUserPermissions` | POST/GET* | `/Settings/GetUserPermissions` | `Settings` | `View` |
| `ResetPassword` | POST/GET* | `/Settings/ResetPassword` | `Settings` | `Edit` |
| `SavePasswordPolicy` | POST/GET* | `/Settings/SavePasswordPolicy` | `Settings` | `Edit` |
| `SaveRolePermissions` | POST/GET* | `/Settings/SaveRolePermissions` | `Settings` | `Edit` |
| `SaveUserPermissions` | POST/GET* | `/Settings/SaveUserPermissions` | `Settings` | `Edit` |
| `UpdateUser` | POST/GET* | `/Settings/UpdateUser` | `Settings` | `Edit` |

### TasksController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `Create` | POST/GET* | `/Tasks/Create` | `Tasks` | `Add` |
| `Delete` | POST/GET* | `/Tasks/Delete` | `Tasks` | `Delete` |
| `GetData` | POST/GET* | `/Tasks/GetData` | `Tasks` | `View` |
| `MyOpenCount` | POST/GET* | `/Tasks/MyOpenCount` | `Tasks` | `View` |
| `SetStatus` | POST/GET* | `/Tasks/SetStatus` | `Tasks` | `View` |
| `Update` | POST/GET* | `/Tasks/Update` | `Tasks` | `Edit` |

### TradingController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `CancelEntry` | POST/GET* | `/Trading/CancelEntry` | `Trading` | `Delete` |
| `DeleteEntry` | POST/GET* | `/Trading/DeleteEntry` | `Trading` | `Delete` |
| `GetData` | POST/GET* | `/Trading/GetData` | `Trading` | `View` |
| `SaveEntry` | POST/GET* | `/Trading/SaveEntry` | `Trading` | `Add` |
| `SaveMaster` | POST/GET* | `/Trading/SaveMaster` | `Trading` | `Edit` |

### VaccineController

| Action | HTTP | Route | Tab | Action perm |
|--------|------|-------|-----|-------------|
| `Add` | POST/GET* | `/Vaccine/Add` | `Vaccines` | `Add` |
| `AddPurchase` | POST/GET* | `/Vaccine/AddPurchase` | `Vaccines` | `Add` |
| `Delete` | POST/GET* | `/Vaccine/Delete` | `Vaccines` | `Delete` |
| `DeleteHistoryBatch` | POST/GET* | `/Vaccine/DeleteHistoryBatch` | `Vaccines` | `Delete` |
| `DeletePurchase` | POST/GET* | `/Vaccine/DeletePurchase` | `Vaccines` | `Delete` |
| `DeleteTreatment` | POST/GET* | `/Vaccine/DeleteTreatment` | `Vaccines` | `Delete` |
| `GetData` | POST/GET* | `/Vaccine/GetData` | `Vaccines` | `View` |
| `GiveToGroup` | POST/GET* | `/Vaccine/GiveToGroup` | `Vaccines` | `Edit` |
| `MarkDone` | POST/GET* | `/Vaccine/MarkDone` | `Vaccines` | `Edit` |
| `RecoverTreatment` | POST/GET* | `/Vaccine/RecoverTreatment` | `Vaccines` | `Edit` |
| `SaveTreatment` | POST/GET* | `/Vaccine/SaveTreatment` | `Vaccines` | `Add` |
| `SetReminderWindow` | POST/GET* | `/Vaccine/SetReminderWindow` | `Vaccines` | `Edit` |
| `Treatments` | POST/GET* | `/Vaccine/Treatments` | `Vaccines` | `View` |
| `Update` | POST/GET* | `/Vaccine/Update` | `Vaccines` | `Edit` |
| `UpdateHistoryBatch` | POST/GET* | `/Vaccine/UpdateHistoryBatch` | `Vaccines` | `Edit` |
| `UpdatePurchase` | POST/GET* | `/Vaccine/UpdatePurchase` | `Vaccines` | `Edit` |



