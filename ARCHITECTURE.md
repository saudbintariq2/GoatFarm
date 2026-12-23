# Goat Farm Pro — Architecture (Authoritative Entry Point)

> **Product names:** Repository folder is *Goat Records 2.0*; deployed branding is **Sandeel Farms** / farm management (see `ApplicationSettings:FarmName`). This document refers to the application as **Goat Farm Pro** per solution architecture naming.

## IMPORTANT FOR AI AGENTS

Future AI agents and automated tools **must**:

1. Read this file first, then open only the linked supporting docs needed for the task.
2. Read relevant supporting documentation (`docs/*.md`) before modifying code.
3. Inspect actual source (`src/`, migrations, tests) — do not rely on `README.md`, `docs/implementation/*`, or `docs/tickets/*` as current truth (they may be stale).
4. Reuse existing **Application** interfaces and **Infrastructure** services; follow controller → service → `GoatFarmDbContext` patterns.
5. Respect **tab × action** permissions (`FarmPermissionMap`, `IPermissionService`) and ASP.NET Identity roles.
6. Never bypass financial controls: month closing (`FinanceMonthLockService`), ledger/`ICashMovementService`, approvals (`IApprovalService`), or `IDoubleEntryGuardService`.
7. Never introduce direct database writes from AI integrations; assistant tools are **read-only** today.
8. Update documentation when architecture, database, APIs, or modules change.
9. Do not modify unrelated modules or UI.
10. Do not run destructive migrations or `ClearFarmData` outside explicit human approval.
11. Before any **AI assistant** change, read [docs/AI_IMPLEMENTATION_BLUEPRINT.md](docs/AI_IMPLEMENTATION_BLUEPRINT.md) and [docs/AI_SECURITY_REVIEW.md](docs/AI_SECURITY_REVIEW.md). **Do not implement write tools or enable production AI without Solution Architect approval.**

---

## 1. Project overview and purpose

Goat Farm Pro is a single-tenant farm management web application for commercial goat operations. It supports:

- Herd registry, health, weights, sales, and deaths  
- Breeding pipeline (prep → cross → scan → birth → kids/weaning)  
- Feed inventory, rations, auto-usage, and cost allocation  
- Milk and extended **Products** (warehouse stock, slaughter, pricing, transport)  
- Finance (P&amp;L, payroll, partners, ledger, AR/AP, month close)  
- Vaccines, treatments, reminders  
- Trading books (separate from farm finance)  
- Projects, fixed assets, solar logs  
- Tasks, search, reports, backup/restore  
- Admin (approvals, audit log, notices)  
- Optional **AI assistant** (OpenAI tool-calling, read-only tools)

The UI evolved from a static HTML prototype (`goat-records`); primary UX is **Razor shell pages** + large **JavaScript modules** under `wwwroot/js/`, calling MVC JSON endpoints.

---

## 2. Technology stack (verified)

| Layer | Technology | Version / notes |
|--------|------------|-----------------|
| Runtime | .NET | **9.0** (`net9.0` in all `.csproj`) |
| Web | ASP.NET Core MVC | Controllers + Views, no minimal APIs |
| ORM | Entity Framework Core | **9.0.*** |
| Database | **PostgreSQL** | Via `Npgsql.EntityFrameworkCore.PostgreSQL` 9.0.* |
| Auth | ASP.NET Core Identity | Roles: Admin, Manager, Staff |
| LLM | OpenAI official SDK | `OpenAI` 2.5.0, model default `gpt-4.1-mini` |
| Offsite backup | AWS S3 | `AWSSDK.S3` 4.0.7 (optional) |
| Front-end | Bootstrap 5, jQuery, custom CSS | `wwwroot/lib/*`, `farm-pro.css`, `goat-records.css` |
| Tests | xUnit | `GoatFarm.Tests`, in-memory EF + optional Postgres/E2E |

**Note:** Root `README.md` still mentions SQL Server/LocalDB; the **live stack is PostgreSQL** (`ConnectionStringResolver`, `docker-compose.yml`).

---

## 3. Solution architecture

Clean-ish **layered modular monolith**:

```mermaid
flowchart TB
  subgraph Web["GoatFarm.Web"]
    CTRL[MVC Controllers]
    FILT[FarmPermissionFilter / Audit / Antiforgery]
    RZ[Razor Views + wwwroot JS/CSS]
  end
  subgraph App["GoatFarm.Application"]
    IF[Service interfaces]
    VM[ViewModels / DTOs]
    BR[Business rules helpers]
    AST[Assistant abstractions]
  end
  subgraph Infra["GoatFarm.Infrastructure"]
    SVC[Service implementations]
    DB[(GoatFarmDbContext)]
    ID[Identity / Bootstrap / Seed]
    JOB[ScheduledBackupHostedService]
  end
  subgraph Dom["GoatFarm.Domain"]
    ENT[Entities / Enums / Constants]
  end
  Browser --> CTRL
  CTRL --> FILT
  CTRL --> IF
  IF --> SVC
  SVC --> DB
  ENT --> DB
  SVC --> ENT
  VM --> CTRL
  BR --> SVC
  AST --> SVC
```

**Dependency direction:** Web → Application + Infrastructure; Infrastructure → Application + Domain; Application → Domain only.

Solution file: **`GoatFarm.slnx`** at repository root (`dotnet build GoatFarm.slnx`). Legacy `README.md` still mentions `GoatFarm.sln` — prefer `.slnx`.

---

## 4. Projects and folder structure

```
Goat Records -2.0/
├── ARCHITECTURE.md          ← this file
├── docs/                    ← architecture KB (generated)
├── docker-compose.yml       ← local Postgres 16
├── README.md                ← partially outdated
├── src/
│   ├── GoatFarm.Domain/           Entities, enums, constants
│   ├── GoatFarm.Application/      Interfaces, ViewModels, rules, Assistant contracts
│   ├── GoatFarm.Infrastructure/   EF Core, services, identity, migrations
│   └── GoatFarm.Web/              MVC, filters, wwwroot, appsettings
└── tests/
    └── GoatFarm.Tests/            Unit, integration, Postgres, E2E (Playwright)
```

### Project responsibilities

| Project | Responsibility |
|---------|----------------|
| `GoatFarm.Domain` | Persistence-agnostic model: entities, enums (`GoatStatus`, `BreedingStage`, ledger kinds, etc.), `FarmTabs` / `FarmRoles` / `FarmActions` |
| `GoatFarm.Application` | Use-case contracts (`IGoatService`, `IFinanceService`, …), view models, shared helpers (`BreedingRules`, `FinanceVisibility`, …) |
| `GoatFarm.Infrastructure` | EF `GoatFarmDbContext`, configurations, migrations, all service implementations, backup, OpenAI client, hosted backup job |
| `GoatFarm.Web` | HTTP surface: controllers, Razor layout, permission filter, `PermissionService` (web-specific `IPermissionService` impl) |
| `GoatFarm.Tests` | Regression suite; `PermissionMapTests` enforces every controller action is permission-mapped |

---

## 5. Modules and navigation map

Sidebar order is defined in `Views/Shared/_Layout.cshtml`. Permission tab keys are in `FarmTabs` (`src/GoatFarm.Domain/Constants/FarmRoles.cs`).

| UI label | Tab key | Controller | Primary view | Module doc |
|----------|---------|------------|--------------|------------|
| Dashboard | `dashboard` | `Dashboard` | `Views/Dashboard/Index.cshtml` | [MODULE_CATALOG — Dashboard](docs/MODULE_CATALOG.md#dashboard) |
| Herd | `herd` | `Goat` | `Views/Goat/Index.cshtml` | [Herd](docs/MODULE_CATALOG.md#herd) |
| Breeding | `breeding` | `Breeding` | `Views/Breeding/Index.cshtml` | [Breeding](docs/MODULE_CATALOG.md#breeding) |
| Products | `products` | `Products` (+ legacy `Milk`) | `Views/Products/Index.cshtml` | [Products](docs/MODULE_CATALOG.md#products) |
| Feed | `feed` | `Feed` | `Views/Feed/Index.cshtml` | [Feed](docs/MODULE_CATALOG.md#feed) |
| Trading | `trading` | `Trading` | `Views/Trading/Index.cshtml` | [Trading](docs/MODULE_CATALOG.md#trading) |
| Health | `vaccines` | `Vaccine` | `Views/Vaccine/Index.cshtml` | [Health / Vaccines](docs/MODULE_CATALOG.md#health-vaccines) |
| Finance | `finance` | `Finance` | `Views/Finance/Index.cshtml` | [Finance](docs/MODULE_CATALOG.md#finance) |
| Projects & Assets | `projects` | `Projects` | `Views/Projects/Index.cshtml` | [Projects](docs/MODULE_CATALOG.md#projects) |
| Reports | `reports` | `Reports` | `Views/Reports/Index.cshtml` | [Reports](docs/MODULE_CATALOG.md#reports) |
| Tasks | `tasks` | `Tasks` | `Views/Tasks/Index.cshtml` | [Tasks](docs/MODULE_CATALOG.md#tasks) |
| Admin | `admin` | `Admin` | `Views/Admin/Index.cshtml` | [Admin](docs/MODULE_CATALOG.md#admin) |
| Search | `search` | `Search` | `Views/Search/Index.cshtml` | [Search](docs/MODULE_CATALOG.md#search) |
| Settings | `settings` | `Settings` | `Views/Settings/Index.cshtml` | [Settings](docs/MODULE_CATALOG.md#settings) |
| Backup center | `backup` | `BackupCenter` | `Views/BackupCenter/Index.cshtml` | [Backup](docs/MODULE_CATALOG.md#backup-center) |
| AI Assistant | `assistant` | `Assistant` | `Shared/_AssistantPanel.cshtml` (drawer) | [Assistant](docs/MODULE_CATALOG.md#ai-assistant) |
| — | — | `Account` | Login / Access denied | [Account](docs/MODULE_CATALOG.md#account-authentication) |
| — | — | `Home` | Legacy/privacy | Open controller (auth only) |
| — | — | `Lookup` | JSON only | Used by herd forms |
| — | — | `Reminder` | JSON only | Health reminders API |

**Legacy:** `Milk` controller remains for milk CRUD permissions mapped to `FarmTabs.Products`; UI consolidated under Products.

**Routes:** Default `{controller=Dashboard}/{action=Index}/{id?}` (`Program.cs`). JSON actions use conventional `/Controller/Action` URLs.

---

## 6. Database architecture (summary)

- Single PostgreSQL database, one farm per deployment (no `TenantId` on entities).
- **63** farm `DbSet<>` types + ASP.NET Identity tables.
- Migrations in `src/GoatFarm.Infrastructure/Persistence/Migrations/`; applied on startup via `DatabaseBootstrap.InitializeAsync`.
- Fluent configurations: `EntityConfigurations.cs`, `ExtendedEntityConfigurations.cs`.
- Financial posting uses `LedgerTransaction`, `MoneyAccount`, `ICashMovementService`, and source keys on save (`LedgerSourceKey` stamping in `GoatFarmDbContext`).

Full schema: [docs/DATABASE.md](docs/DATABASE.md).

---

## 7. Service and API architecture

- **No separate API project** — all endpoints are MVC controller actions returning `Json()` or views.
- **Authorization:** Global `RequireAuthenticatedUser`; `FarmPermissionFilter` maps each action to `(FarmTabs.*, FarmActions.*)` except `OpenControllers` (`Home`) and `Account` login/logout.
- **Validation:** View models + service-layer rules; antiforgery on mutating requests (`AutoValidateAntiforgeryToken`).
- **Auditing:** `FarmAuditActionFilter` + `IAuditService` for sensitive mutations.
- **Approvals:** Staff/manager destructive or high-risk operations may create `ApprovalRequest` records (`IApprovalService`, `IApprovalExecutionService`).

Catalogs: [docs/SERVICE_CATALOG.md](docs/SERVICE_CATALOG.md), [docs/API_REFERENCE.md](docs/API_REFERENCE.md).

---

## 8. Authentication and authorization (summary)

- ASP.NET Identity with cookie auth (14-day sliding), strong password policy, lockout after 5 failures.
- **Farm permissions** are not policy-based claims; they are **tab × {view, add, edit, delete}** matrices stored in `AppSettings` (`RolePermissions`) and optional per-user JSON overrides (`ApplicationUser.PermissionsJson`, `UsesRolePermissions`).
- Web layer: `PermissionService` + `FarmPermissionFilter`; JS receives `FarmPermissionsJson` in layout.

Details: [docs/AUTHORIZATION.md](docs/AUTHORIZATION.md).

---

## 9. Business rules (summary)

Implemented primarily in `GoatFarm.Application/Common/*` and enforced in Infrastructure services:

- Breeding eligibility, cross checks, gestation, scan windows (`BreedingRules`, `BreedingHelper`)  
- Finance expense categories, salary blocking, partner equity (`FinanceExpenseRules`, `FinanceVisibility`)  
- Feed stock, mix recipes, fodder pool, auto-usage (`FeedStockHelper`, …)  
- Vaccine due logic (`VaccineDueHelper`)  
- Month close and closed-month edit blocking (`FinanceMonthLockService`)  
- Double-entry / duplicate money detection (`IDoubleEntryGuardService`, `DuplicateMoneyCheck`)

Details: [docs/BUSINESS_RULES.md](docs/BUSINESS_RULES.md).

---

## 10. External integrations

| Integration | Purpose |
|-------------|---------|
| PostgreSQL | Primary datastore |
| OpenAI API | Assistant LLM (`OpenAI__ApiKey`, `OpenAiOptions`) |
| AWS S3 | Optional offsite backup store (`S3OffsiteBackupStore`) |
| WhatsApp link | Help button (`ApplicationSettings:HelpWhatsApp`) |

Details: [docs/INTEGRATIONS.md](docs/INTEGRATIONS.md).

---

## 11. Background jobs

| Job | Type | Schedule |
|-----|------|----------|
| `ScheduledBackupHostedService` | `IHostedService` | Daily at `Backup:DailyAt` in `Backup:TimeZone` (default 02:00 Asia/Karachi) |

Startup side effects (not background): migrations, seed, optional `Seed:RefreshBooksOnStartup` books refresh in production.

---

## 12. Testing architecture

- **458** tests total; **402 passed**, **56 skipped** (Postgres/E2E when env not configured), **0 failed** at last run (2025-12-23).
- Categories: unit (rules/helpers), service tests with `TestDb`, Postgres integration, Playwright E2E.

Details: [docs/TESTING.md](docs/TESTING.md).

---

## 13. Deployment architecture

- Hosted as ASP.NET Core web app (e.g. Railway/Azure per `ConnectionStringResolver` messages).
- Production loads optional `appsettings.Production.Secrets.json`.
- Data protection keys persisted to filesystem (`HOME/ASP.NET/DataProtection-Keys` or local app data).
- HSTS, CSP, forwarded headers for reverse proxies.

Details: [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

---

## 14. Configuration and environment variables (names only)

| Key / variable | Purpose |
|----------------|---------|
| `ConnectionStrings__DefaultConnection` | PostgreSQL connection |
| `DATABASE_URL` | Alternate connection (Railway-style) |
| `OpenAI__ApiKey` | Assistant LLM |
| `OpenAI__Model`, `OpenAI__TimeoutSeconds`, `OpenAI__MaxOutputTokens` | LLM tuning |
| `Features__AssistantEnabled` | UI drawer toggle |
| `ApplicationSettings__*` | Branding, farm name, reminders |
| `Backup__*` | Scheduled backup paths, retention, S3 |
| `Seed__*` | Dev/demo bootstrap flags |
| `Security__AllowSeedAdminLogin` | Production seed admin lockdown |
| `ADMIN_EMAIL`, `ADMIN2_EMAIL`, `ADMIN2_NAME` | Identity seed (production config) |
| `Diagnostics__ServerTiming` | Optional middleware |
| `HOME` | Data protection key path on Linux hosts |

Never commit secrets; see `appsettings.Production.Secrets.example.json`.

---

## 15. Architectural dependencies

```mermaid
flowchart LR
  Web --> Application
  Web --> Infrastructure
  Infrastructure --> Application
  Infrastructure --> Domain
  Application --> Domain
  Tests --> Web
  Tests --> Infrastructure
```

External packages: EF Core, Npgsql, Identity, OpenAI, AWSSDK.S3.

---

## 16. Known technical debt and limitations

| Item | Severity | Notes |
|------|----------|-------|
| `README.md` vs Postgres | Medium | Docs say SQL Server; code uses Npgsql |
| README solution name | Low | README says `GoatFarm.sln`; repo uses `GoatFarm.slnx` |
| `Milk` vs `Products` split | Low | Duplicate surface; permissions alias Milk → Products tab |
| `FarmTabs.Milk` legacy constant | Low | Kept for permission migration; omitted from `FarmTabs.All` |
| In-memory assistant conversations | Medium | `AssistantConversationStore` not durable across restarts |
| Assistant read-only | By design | No write tools; invoice queries explicitly blocked |
| Single-tenant | By design | No multi-farm isolation in one DB |
| Some finance logic in partial classes | Low | `FinanceService.*.cs` splits for maintainability |
| Staff finance redaction | Feature | `FinanceVisibility` hides amounts in UI/reports |

---

## 17. Supporting documentation index

| Document | Description |
|----------|-------------|
| [docs/SYSTEM_OVERVIEW.md](docs/SYSTEM_OVERVIEW.md) | Patterns, request flow, layering |
| [docs/MODULE_CATALOG.md](docs/MODULE_CATALOG.md) | Per-module inventory |
| [docs/DATABASE.md](docs/DATABASE.md) | Tables, relationships, ER diagram |
| [docs/API_REFERENCE.md](docs/API_REFERENCE.md) | HTTP endpoints |
| [docs/SERVICE_CATALOG.md](docs/SERVICE_CATALOG.md) | Services and methods |
| [docs/AUTHORIZATION.md](docs/AUTHORIZATION.md) | Roles, permissions, matrix |
| [docs/UI_ARCHITECTURE.md](docs/UI_ARCHITECTURE.md) | Layout, JS modules, design system |
| [docs/BUSINESS_RULES.md](docs/BUSINESS_RULES.md) | Domain rules with code links |
| [docs/INTEGRATIONS.md](docs/INTEGRATIONS.md) | External systems |
| [docs/TESTING.md](docs/TESTING.md) | Test projects and commands |
| [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) | Hosting and ops |
| [docs/AI_ASSISTANT_ROADMAP.md](docs/AI_ASSISTANT_ROADMAP.md) | Assistant assessment (first pass) |
| [docs/DECISIONS.md](docs/DECISIONS.md) | ADRs, debt, recommendations |

### AI readiness gate (second pass — architect approval required)

| Document | Description |
|----------|-------------|
| [docs/ARCHITECTURE_VALIDATION_REPORT.md](docs/ARCHITECTURE_VALIDATION_REPORT.md) | Doc vs code validation, gap closure, test/commit notes |
| [docs/AI_COVERAGE_MATRIX.md](docs/AI_COVERAGE_MATRIX.md) | Spec vs implementation matrix |
| [docs/AI_IMPLEMENTATION_BLUEPRINT.md](docs/AI_IMPLEMENTATION_BLUEPRINT.md) | Existing audit, diagrams, milestone roadmap |
| [docs/AI_SECURITY_REVIEW.md](docs/AI_SECURITY_REVIEW.md) | Financial integrity + confirm/execute design |
| [docs/AI_DATABASE_PROPOSAL.md](docs/AI_DATABASE_PROPOSAL.md) | Proposed AI tables (no migrations yet) |
| [docs/AI_PROVIDER_ARCHITECTURE.md](docs/AI_PROVIDER_ARCHITECTURE.md) | OpenAI vs Anthropic vs Soniox abstractions |

**Historical / non-authoritative:** `docs/implementation/*`, `docs/tickets/*`, `docs/Product-Breeding-Gap-Analysis.md`, [`architecture_new.md`](architecture_new.md) (prototype V242 — use for spec intent, not MVC behaviour).

---

## 18. AI assistant (current state)

- Feature flag: `Features:AssistantEnabled` (default **false**).
- Endpoint: `POST /Assistant/Chat` → `IAssistantService.ChatAsync`.
- Tools (read-only): milk summary/records, finance summary, expenses, reports, dashboard, navigation resolver.
- Requires `OpenAI__ApiKey` and `assistant` tab **view** permission.
- **Not production-ready** for Sandeel full spec: see [docs/AI_IMPLEMENTATION_BLUEPRINT.md](docs/AI_IMPLEMENTATION_BLUEPRINT.md) Part A.

First-pass notes: [docs/AI_ASSISTANT_ROADMAP.md](docs/AI_ASSISTANT_ROADMAP.md).