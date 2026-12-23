# System overview

See master index: [ARCHITECTURE.md](../ARCHITECTURE.md).

## Architectural patterns

| Pattern | Where | Notes |
|---------|--------|-------|
| Layered monolith | `Domain` → `Application` → `Infrastructure` ← `Web` | No microservices |
| MVC + SPA-style modules | `GoatFarm.Web` + `wwwroot/js/*-module.js` | One `Index.cshtml` per major module; data via JSON |
| Repository (generic) | `IGenericRepository<T>` | Used selectively; most services inject `GoatFarmDbContext` directly |
| Service layer | `GoatFarm.Application.Interfaces` | All business mutations go through services |
| Identity + custom RBAC | Identity roles + tab permissions | Roles coarse; fine control via `RolePermissions` JSON |
| EF Core configurations | `Persistence/Configurations/*` | Table names, indexes, relationships |
| Partial service classes | e.g. `FinanceService.Phase1.cs` | Large domains split by feature area |
| Tool-based AI | `IAssistantTool` + `OpenAiLlmClient` | LLM chooses read-only tools; permissions enforced per tool |

## Request execution flow

```mermaid
sequenceDiagram
  participant B as Browser
  participant M as Middleware
  participant F as FarmPermissionFilter
  participant C as Controller
  participant S as Service
  participant D as GoatFarmDbContext
  B->>M: HTTP request (cookie auth)
  M->>M: Exception, CSP, static files
  M->>F: MVC action
  F->>F: Resolve Controller.Action permission
  alt Denied
    F-->>B: 403 / AccessDenied
  end
  F->>C: Action executes
  C->>S: Interface method
  S->>D: EF queries / SaveChanges
  S-->>C: ViewModel / result
  C-->>B: JSON or View
```

### Startup flow

1. `WebApplication` builds DI (`AddInfrastructure`, Identity, filters).  
2. `DatabaseBootstrap.InitializeAsync`: migrate → optional clear → seed → roles → admin user → defaults → optional books refresh / demo data.  
3. `ScheduledBackupHostedService` registers for daily backup.  
4. Kestrel listens; default route `Dashboard/Index`.

## Project dependencies

| Project | References |
|---------|------------|
| `GoatFarm.Domain` | (none) |
| `GoatFarm.Application` | `GoatFarm.Domain` |
| `GoatFarm.Infrastructure` | `Application`, `Domain` |
| `GoatFarm.Web` | `Application`, `Infrastructure` |
| `GoatFarm.Tests` | All of the above (internals visible to tests on Infrastructure) |

## Namespaces (high level)

| Namespace | Contents |
|-----------|----------|
| `GoatFarm.Domain.Entities` | `Entities.cs`, `ExtendedModuleEntities.cs` |
| `GoatFarm.Domain.Enums` | Goat, breeding, finance, trading enums |
| `GoatFarm.Domain.Constants` | `FarmRoles`, `FarmTabs`, `FarmActions` |
| `GoatFarm.Application.Interfaces` | Service contracts |
| `GoatFarm.Application.ViewModels.*` | Per-module DTOs for UI/API |
| `GoatFarm.Application.Common` | Pure rules/helpers |
| `GoatFarm.Application.Assistant` | Tool contracts, navigation catalog |
| `GoatFarm.Infrastructure.Services` | Core implementations |
| `GoatFarm.Infrastructure.Services.Extended` | Ledger, trading, products, audit, approval |
| `GoatFarm.Infrastructure.Services.Assistant` | LLM + tools |
| `GoatFarm.Infrastructure.Persistence` | DbContext, migrations, bootstrap |
| `GoatFarm.Infrastructure.Identity` | `ApplicationUser`, seed helpers |
| `GoatFarm.Web.Controllers` | HTTP API surface |
| `GoatFarm.Web.Authorization` | `FarmPermissionMap` |
| `GoatFarm.Web.Filters` | Permission + audit filters |
| `GoatFarm.Web.Services` | `PermissionService` |

## Cross-cutting concerns

| Concern | Implementation |
|---------|----------------|
| Authentication | Cookie + Identity (`Program.cs`) |
| Authorization | `FarmPermissionFilter` + `IPermissionService` |
| CSRF | Antiforgery token (`X-CSRF-TOKEN` header in JS) |
| Audit | `FarmAuditActionFilter`, `IAuditService` |
| Approvals | `IApprovalService` before selected deletes/edits |
| Finance locks | `FinanceMonthLockService` on dated mutations |
| Error handling | `GlobalExceptionMiddleware` |
| Caching | `IMemoryCache` in Infrastructure registration |
| Query diagnostics | `QueryMetricsInterceptor` |

## Module coupling (logical)

```mermaid
flowchart TB
  Herd[Goat / Herd]
  Breed[Breeding]
  Feed[Feed]
  Prod[Products / Milk]
  Fin[Finance / Ledger]
  Vac[Vaccine / Treatment]
  Herd --> Breed
  Herd --> Vac
  Breed --> Herd
  Feed --> Fin
  Prod --> Fin
  Vac --> Fin
  Fin --> Ledger[Ledger / CashMovement]
  Trade[Trading]
  Proj[Projects]
  Proj --> Fin
  Admin[Admin / Audit / Approval]
  Admin -.-> Fin
  Admin -.-> Herd
```

Trading is intentionally **isolated** from farm ledger (separate tables/services). Products module consumes milk production and posts stock/finance linkages via `IProductsService` / `IFinanceService` coordination.

## Related documentation

- [MODULE_CATALOG.md](MODULE_CATALOG.md) — feature inventory  
- [SERVICE_CATALOG.md](SERVICE_CATALOG.md) — use cases  
- [API_REFERENCE.md](API_REFERENCE.md) — routes  
- [AUTHORIZATION.md](AUTHORIZATION.md) — access control  
- [UI_ARCHITECTURE.md](UI_ARCHITECTURE.md) — front-end structure  