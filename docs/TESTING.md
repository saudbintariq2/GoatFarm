# Testing

Index: [ARCHITECTURE.md](../ARCHITECTURE.md)

## Projects

| Project | Path |
|---------|------|
| `GoatFarm.Tests` | `tests/GoatFarm.Tests/` |

References `GoatFarm.Web`, `GoatFarm.Infrastructure`, `GoatFarm.Application`, `GoatFarm.Domain`.

---

## Categories

| Category | Examples | DB |
|----------|----------|-----|
| Unit / rules | `BreedingRulesTests`, `FlushingFeedHelperTests` | None |
| Service tests | `BreedingServiceTests`, `TaskServiceTests`, `FinanceLedgerPostingTests` | In-memory `TestDb` |
| Security | `GeneralSecurityTests`, `PermissionMapTests`, `UserAdminGuardTests` | In-memory / fakes |
| Assistant | `AssistantServiceTests`, `AssistantToolTests`, `AssistantPermissionTests` | Fakes |
| Postgres integration | `Postgres/*PgTests.cs` | Real Postgres when `POSTGRES_TEST_CONNECTION` (see `PostgresTestDatabase`) |
| E2E / UI | `E2E/BrowserFlowTests`, `ModuleFlowTests`, `AssistantFlowTests` | Playwright; skipped without env |
| Regression suites | `Sandeel*Dec2026Tests`, `Phase*` tests | Mixed |

---

## Execution

```powershell
Set-Location "D:\Code\My Products\Goat Records -2.0"
dotnet test
```

### Last documented run

| Metric | Value |
|--------|-------|
| Git HEAD | `b077c8f2219c260a155053cd9db1dc212d78aa4a` (2026-12-23 22:56 +0500) |
| Command | `dotnet test GoatFarm.slnx` |
| Total | 458 |
| Passed | 402 |
| Skipped | 56 |
| Failed | 0 |
| Re-validated | 2025-12-24 (same counts at HEAD) |

Skipped tests are primarily **Postgres** and **Playwright E2E** when connection strings / browsers are not configured.

---

## Notable guard tests

| Test | Ensures |
|------|---------|
| `PermissionMapTests` | Every controller action mapped in `FarmPermissionMap` |
| `DoubleEntryGuardTests` | Finance duplicate detection |
| `BackupValidationTests` | Backup JSON schema |
| `XssAndCsvTests` | Encoding (some need Postgres) |

---

## Coverage gaps

| Area | Gap |
|------|-----|
| Postgres | Requires local/docker Postgres env for full suite |
| E2E | Playwright not run in default CI agent here |
| Assistant | LLM calls mocked; no live OpenAI integration test |
| Trading UI | Limited E2E when skipped |

---

## Related

- [DEPLOYMENT.md](DEPLOYMENT.md)  