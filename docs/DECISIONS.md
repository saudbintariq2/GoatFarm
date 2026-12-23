# Architectural decisions, debt, and recommendations

Index: [ARCHITECTURE.md](../ARCHITECTURE.md)

Legend: **Existing** = observed in code. **Recommendation** = new proposal for future work.

---

## Existing decisions

| ID | Decision | Rationale / location |
|----|----------|----------------------|
| E1 | Layered monolith (.NET 9) | `Domain` / `Application` / `Infrastructure` / `Web` |
| E2 | PostgreSQL + EF Core migrations | `Npgsql`, `DatabaseBootstrap.MigrateAsync` |
| E3 | MVC + module JS (not SPA framework) | `wwwroot/js/*-module.js` |
| E4 | Tab × action RBAC in JSON | `AppSettings.RolePermissions`, `FarmPermissionFilter` |
| E5 | Identity roles as coarse groups | Admin / Manager / Staff |
| E6 | Finance ledger separate from trading | Different entities/services |
| E7 | Assistant read-only tools first | `IAssistantTool` implementations |
| E8 | Startup seed & optional demo data | `DatabaseBootstrap`, `DemoDataSeedHelper` |
| E9 | Approval queue for risky staff actions | `ApprovalRequest` |
| E10 | Month close in AppSettings JSON | `FinanceMonthLockService` |
| E11 | Permission map compile-time test | `PermissionMapTests` |
| E12 | CSP and security headers in middleware | `Program.cs` |

---

## Confirmed design patterns

- Service interfaces in Application, implementations in Infrastructure (**E1**).  
- Controllers return JSON view models, not domain entities.  
- Business rules in static helpers + service validation (**BreedingRules**, etc.).  
- Partial classes for large services (`FinanceService.*.cs`).

---

## Technical debt

| ID | Item | Severity |
|----|------|----------|
| D1 | README claims SQL Server; app uses Postgres | Medium |
| D2 | No solution `.sln` in repository | Low |
| D3 | `Milk` controller duplicate of Products | Low |
| D4 | `FarmTabs.Milk` legacy constant | Low |
| D5 | In-memory assistant conversations | Medium |
| D6 | `Admin.Notices` permission uses `dashboard` tab | Low — confusing |
| D7 | Direct DbContext in services (no uniform repository) | Low — consistent locally |
| D8 | Production email addresses in `appsettings.Production.json` | Ops — avoid secrets in repo |
| D9 | Obsolete Npgsql `TrustServerCertificate` usage | Low (warning only) |

---

## Architectural inconsistencies

| Issue | Notes |
|-------|-------|
| Dashboard import/export permissions under `settings` tab | Historical security tightening |
| Milk permissions mapped to `products` tab | Migration compatibility |
| Some Postgres tests skipped in default `dotnet test` | CI must set `POSTGRES_TEST_CONNECTION` for full coverage |

---

## Risks

| Risk | Mitigation |
|------|------------|
| Full JSON import wipes farm | Backup tab + admin only; tests for rollback |
| Last admin lockout | `UserAdminGuardTests`, `HasOtherActiveAdminAsync` |
| Financial duplicate postings | `IDoubleEntryGuardService` |
| Staff seeing finance | `FinanceVisibility` + tab deny defaults |

---

## Recommendations (not yet decisions)

| ID | Recommendation | Priority |
|----|----------------|----------|
| R1 | Update README for Postgres and `docker-compose` | High |
| R2 | Add `GoatFarm.sln` or document `dotnet build` on projects | Medium |
| R3 | Consolidate Milk → Products controller surface | Low |
| R4 | Persist assistant conversations + audit | Medium (before write tools) |
| R5 | CI job with Postgres + Playwright for skipped tests | High |
| R6 | Align `Admin.Notices` permission tab with `admin` | Low |
| R7 | Dockerfile for web app (optional) | Medium |

---

## Related historical docs (non-authoritative)

- `docs/implementation/V240-ARCHITECTURE.md`  
- `docs/tickets/*`  

Use only for background; verify against source.