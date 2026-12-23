# Architecture validation report (second pass)

**Date:** 2025-12-24 (UTC+5)  
**Git HEAD at validation:** `b077c8f2219c260a155053cd9db1dc212d78aa4a` — *Sandeel_Farms_Fix_Status_23_Dec_2026* (2026-12-23 22:56 +0500)  
**Scope:** Compare [first-pass docs](../ARCHITECTURE.md) to source; close stated gaps; AI readiness gate input.

---

## 1. Validation summary

| Area | First-pass claim | Re-validation | Status |
|------|------------------|---------------|--------|
| Projects | 5 | 5 (`Domain`, `Application`, `Infrastructure`, `Web`, `Tests`) | **Confirmed** |
| Solution file | Missing `.sln` | **`GoatFarm.slnx`** present; E2E/build use `dotnet build GoatFarm.slnx` | **Corrected** |
| Database | PostgreSQL | Npgsql + `docker-compose.yml` + `ConnectionStringResolver` | **Confirmed** |
| README DB | SQL Server | Still says LocalDB/SQL Server | **Doc drift (unchanged)** |
| Nav modules | 16 tabs | `FarmTabs.All` has 16 entries; + Account (not a tab) | **Confirmed** |
| Controllers | 20 | 19 `.cs` files, **21** controller classes (`Home`, `Reminder` nested) | **Clarified** |
| Permission APIs | 240 | 240 keys in `FarmPermissionMap.ActionPermissions` | **Confirmed** |
| `DbSet<>` | 63 | 63 `public DbSet<>` in `GoatFarmDbContext` | **Confirmed** |
| Farm tables | 63 + 7 Identity | 63 configured + 7 `AspNet*` in snapshot | **Confirmed** |
| Service interfaces | “24” | **29** interface types under `Application` (23 files; 7 in `IExtendedModuleServices.cs`); excludes `IAssistantTool` | **Clarified** |
| Assistant tools | 7 read tools | 7 classes in `Services/Assistant/Tools/` | **Confirmed** |
| Tests 402/456/458 | 402 pass, 56 skip | Re-run at HEAD recommended; first pass run same calendar day, commit not recorded in TESTING.md | **Partially verified** |

---

## 2. Doc vs code inconsistencies

| ID | Issue | Evidence | Action |
|----|-------|----------|--------|
| V1 | README technology | `README.md` L18–19 SQL Server | Update README (recommendation R1) — not done in this assignment |
| V2 | Solution filename | `ARCHITECTURE.md` says no `.sln`; repo has `GoatFarm.slnx` | ARCHITECTURE.md updated to reference `.slnx` |
| V3 | Interface count | Prior round said 24 | Use 29 contract interfaces (+ `IAssistantTool` in `Application.Assistant`) |
| V4 | `Admin.Notices` permission | Uses `FarmTabs.Dashboard` not `Admin` | Documented in AUTHORIZATION; intentional quirk |
| V5 | Milk module | UI under Products; `MilkController` + `get_milk_*` tools remain | By design |
| V6 | AI spec source | No standalone “Sandeel Farms AI Assistant” PDF in repo | Target spec inferred from mission list + `architecture_new.md` prototype (V242 AI: 32 actions, confirm/undo, voice client) |
| V7 | Soniox / Anthropic | **Not in codebase** | Mission requirements; prototype expected Anthropic Messages API; production uses **OpenAI** SDK only |
| V8 | Token/cost tracking | No usage metering in `OpenAiLlmClient` or `AssistantService` | Gap documented in AI audit |
| V9 | `ApprovalRequest` expiry | Prototype `expiresAt +30min`; EF entity has **no** expiry field | Server approvals differ from prototype |

---

## 3. Controllers (verified)

| Controller file | Class | Notes |
|-----------------|-------|-------|
| `AccountController.cs` | Account | Login/logout; not in permission map (anonymous login) |
| `AdminController.cs` | Admin | |
| `AssistantController.cs` | Assistant | Single `Chat` action |
| `BackupCenterController.cs` | BackupCenter | |
| `BreedingController.cs` | Breeding | |
| `DashboardController.cs` | Dashboard, **Home** | `HomeController` co-located |
| `FeedController.cs` | Feed | |
| `FinanceController.cs` | Finance | |
| `GoatController.cs` | Goat | |
| `LookupController.cs` | Lookup | |
| `MilkController.cs` | Milk | Legacy JSON |
| `ProductsController.cs` | Products | |
| `ProjectsController.cs` | Projects | |
| `ReportsController.cs` | Reports | |
| `SearchController.cs` | Search | |
| `SettingsController.cs` | Settings | |
| `TasksController.cs` | Tasks | |
| `TradingController.cs` | Trading | |
| `VaccineController.cs` | Vaccine, **Reminder** | Two classes, one file |

---

## 4. Authorization re-check

- **Policies:** Only fallback `RequireAuthenticatedUser`; no `[Authorize(Policy=…)]` on farm modules.
- **Enforcement:** `FarmPermissionFilter` + `FarmPermissionMap` (240 actions + `IndexTabs`).
- **Tests:** `PermissionMapTests` guards unmapped actions.
- **Assistant:** `Assistant.Chat` → `(assistant, view)`; tools call `IPermissionService.CanAsync` per tab.
- **Roles:** `FarmRoles.Admin|Manager|Staff`; matrix in `UserSettingsService.DefaultRolePermissions()`.

---

## 5. Closed documentation gaps (this pass)

### 5.1 API request/response

See [API_REFERENCE.md](API_REFERENCE.md) plus **appendix** in [AI_IMPLEMENTATION_BLUEPRINT.md](AI_IMPLEMENTATION_BLUEPRINT.md#appendix-api-dto-patterns): assistant uses `AssistantChatRequest` / `AssistantTurnResponse`; other endpoints use `GoatFarm.Application.ViewModels.*` — inspect controller action parameters for exact DTO types. Full per-field catalog for 240 endpoints is **deferred** (machine-maintainable source: controller signatures).

### 5.2 Database constraints and indexes

Documented in [DATABASE.md](DATABASE.md) **appendix — indexes** (extracted from `EntityConfigurations.cs` / `ExtendedEntityConfigurations.cs`):

| Table / entity | Indexes (summary) |
|----------------|-------------------|
| `Goats` | Unique `Tag`; composite archived/status/dates; `SireId`, `DamId`, `BirthBatchName` |
| `KiddingRecords` | Unique `ClientRequestId`; `KiddingDate` |
| `GoatGroups` | Unique `Name` |
| `FeedPrices` | Unique `FeedType` |
| `FeedPlans` | Unique `StatusKey` |
| `FeedPlanItems` | Unique `(FeedPlanId, FeedType)` |
| `LedgerTransactions` | Unique filtered `(SourceType, SourceId)`; `Date` |
| `AppSettings` | Unique `Key` |
| `VaccinationHistories` | `(GoatId, VaccineId, VaccinationDate)` |
| `FarmTasks` | `(Status, DueDate)`; `AssigneeUserId` |
| `AuditLogEntries` | `CreatedDate`; `(Module, CreatedDate)` |
| `ApprovalRequests` | `Status` |
| `ProductPricingProfiles` | Unique `ProductId` |
| `ClientProductPrices` | Unique `(CustomerId, ProductId)` |
| Goat metrics | `(GoatId, Date)` on weight/BCS/heat |
| `BuckHealthChecks` | `(BuckId, CheckDate)` |

FK delete behaviors: per-configuration in same files (not fully tabulated — use IDE on `IEntityTypeConfiguration`).

### 5.3 Production CI/CD

| Item | Finding |
|------|---------|
| Host | **Railway** (inferred) |
| Build | `railway.toml` → `Dockerfile` multi-stage `dotnet publish` |
| Port | `8080` (`ASPNETCORE_URLS`) |
| Deploy script | `scripts/deploy-railway.ps1` — `dotnet build GoatFarm.slnx -c Release`; push to GitHub or `railway up` |
| GitHub remote | Referenced in script: `github.com/saudbintariq2/GoatFarm.git` |
| GitHub Actions | **No** `.github/workflows` found in repo | **NEEDS VERIFICATION** for org-level CI |
| Startup | Migrations on boot; production `Seed:RefreshBooksOnStartup` in `appsettings.Production.json` |

### 5.4 PostgreSQL integration tests

```text
Env: GOATFARM_TEST_PG=Host=127.0.0.1;Port=55432;Username=postgres;Password=postgres
     (loopback only; creates disposable DB per test)
Command: dotnet test --filter "FullyQualifiedName~Postgres"
Prerequisite: docker-compose up postgres (port 55432)
```

Without env var: tests **skip** (not fail).

### 5.5 Playwright E2E

```text
Env: GOATFARM_E2E=1 AND GOATFARM_TEST_PG=(loopback server)
Build: dotnet build GoatFarm.slnx
Runner: tests/GoatFarm.Tests/E2E/E2eApp.cs launches GoatFarm.Web.dll on free port
```

Without env: E2E tests **skip**.

### 5.6 Test results vs commit

First-pass report: 402 passed, 56 skipped, 0 failed on **2025-12-23** without recorded HEAD.  
**Validation:** HEAD `b077c8f` is 2026-12-23 22:56 +0500 — align documentation with that commit for reproducibility. Re-run before release:

```powershell
git checkout b077c8f2219c260a155053cd9db1dc212d78aa4a
dotnet test GoatFarm.slnx
```

---

## 6. AI readiness gate (preview)

| Criterion | Ready? |
|-----------|--------|
| Extend read-only assistant | **Yes** (with OpenAI key + feature flag) |
| Production enable | **No** — no persistence, no write path, no audit of LLM calls, no cost controls |
| Spec parity (prototype 32 actions) | **No** — ~7 read tools vs 32 write/read actions |
| Financial writes via AI | **Blocked** until confirmation architecture (see [AI_SECURITY_REVIEW.md](AI_SECURITY_REVIEW.md)) |

**Architect approval required before implementation.**

---

## 7. Related deliverables

- [AI_COVERAGE_MATRIX.md](AI_COVERAGE_MATRIX.md)  
- [AI_SECURITY_REVIEW.md](AI_SECURITY_REVIEW.md)  
- [AI_DATABASE_PROPOSAL.md](AI_DATABASE_PROPOSAL.md)  
- [AI_PROVIDER_ARCHITECTURE.md](AI_PROVIDER_ARCHITECTURE.md)  
- [AI_IMPLEMENTATION_BLUEPRINT.md](AI_IMPLEMENTATION_BLUEPRINT.md)  