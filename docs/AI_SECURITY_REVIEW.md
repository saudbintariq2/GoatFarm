# AI security and financial integrity review

Index: [ARCHITECTURE_VALIDATION_REPORT.md](ARCHITECTURE_VALIDATION_REPORT.md) · [AI_COVERAGE_MATRIX.md](AI_COVERAGE_MATRIX.md)

**Status:** Pre-implementation gate. No AI write operations should ship until this design is approved.

---

## 1. Current financial integrity (existing app)

| Control | Implementation | AI relevance |
|---------|----------------|--------------|
| Service boundary | Controllers → Application services → `GoatFarmDbContext` | AI must use same services, never DbContext |
| Transactions | `ExecuteInTransactionAsync` (retry-safe) for feed purchases, sales, ledger payables, goat sale, etc. | Write tools must run inside same helpers |
| Ledger mirror | `ICashMovementService.SyncAsync` / `RemoveAsync` with `Reference` keys | Any payment must use cash movement |
| Source idempotency | Unique `(SourceType, SourceId)` on `LedgerTransactions` | Reuse for assistant action ids |
| Month close | `FinanceMonthLockService.EnsureEditableAsync` | All dated writes must call |
| Double posting | `IDoubleEntryGuardService`, `DuplicateMoneyCheck` | Run on finance writes |
| Overdraft | `FarmAccountOverdraftException` + client confirm | AI writes need explicit confirm flag |
| Staff finance hide | `FinanceVisibility` on dashboard/reports | **Required** on all finance tools (partially done) |
| Partner data | Partner pack, profit share tables | Restrict tools to roles with `finance` view |
| Approvals | `IApprovalService` — Staff need approval on edit/delete (not Admin/Manager) | AI writes for Staff should create approval, not direct execute |
| Audit | `IAuditService` + `FarmAuditActionFilter` | Extend for AI |
| Backup import | Full wipe — `backup` edit permission | **Never** expose to AI tools |

---

## 2. Current assistant security (read-only)

| Topic | Behaviour | Risk |
|-------|-----------|------|
| Auth | Cookie + `[Authorize]` on `AssistantController` | Low |
| Permission map | `Assistant.Chat` requires `assistant` **view** | Low |
| Tool permissions | Per-tool `CanAsync(tab, view)` | Low |
| Finance | `GetDashboardTool` / `GetReportsTool` strip finance via `FinanceVisibility` | Low if all finance tools follow |
| Finance tools | `get_finance_summary` / `get_expenses` require `finance` view | Staff denied — OK |
| Prompt injection | System prompt + tool-only grounding; `HasUngroundedFigures` strips hallucinated numbers | Medium — not full jailbreak testing |
| Tool limit | Max 4 tool calls per turn | Low DoS |
| Message size | 2000 chars | Low |
| Conversation | In-memory — no cross-user leak via DB | Medium on shared instance cache keys include userId |
| Logging | Tool name logged; **no** prompt retention in DB | Compliance gap |
| Provider key | Server env only | Low |
| CSRF | Antiforgery on POST | Low |

**Missing:** rate limiting per user, PII redaction policy, prompt/response retention policy, cost caps.

---

## 3. Proposed confirmation and execution architecture

### 3.1 Principles

1. **Two-phase commit for all AI mutations:** `Propose` → user `Confirm` → `Execute`.  
2. **Revalidate** permissions and month lock at confirm time (not only propose).  
3. **Idempotency key** on execute (`ClientActionId` UUID) — same key returns same result, no double post.  
4. **Expiration** — pending actions expire (recommend **30 minutes**, aligned with prototype).  
5. **Concurrency** — optimistic check on entity `UpdatedDate` or version field where applicable.  
6. **Compensating undo** — only where domain supports reverse (e.g. delete created row); not for all types.

### 3.2 Components (proposed)

```mermaid
flowchart TB
  subgraph Existing
    AC[AssistantController]
    AS[AssistantService]
    PS[IPermissionService]
    APP[IApprovalService]
    AUD[IAuditService]
    SVC[Domain services]
  end
  subgraph New
    GW[IAssistantActionGateway]
    PA[AssistantPendingAction store]
    EX[AssistantActionExecutor]
  end
  AC --> AS
  AS -->|read tools| SVC
  AS -->|write intent| GW
  GW --> PA
  GW -->|preview DTO| AS
  UserConfirm[POST /Assistant/Confirm] --> EX
  EX --> PS
  EX --> APP
  EX --> SVC
  EX --> AUD
  EX --> PA
```

| Type | Responsibility |
|------|----------------|
| `IAssistantActionGateway` | Validate tool args, build human-readable preview, persist `Pending`, return preview blocks |
| `AssistantActionExecutor` | On confirm: re-check permissions, month lock, idempotency; call existing service method; audit |
| `IAssistantWriteTool` | Optional split from read tools; registers risk class (`low`/`financial`/`irreversible`) |

### 3.3 Action expiration

- Store `ExpiresAtUtc` on pending row.  
- Executor rejects expired confirms with clear error.  
- Background job marks expired rows `Expired` (no execution).

### 3.4 Idempotency

- Client sends `idempotencyKey` on confirm (or reuse `PendingActionId` + nonce).  
- `AssistantExecutionHistory` unique on `(UserId, IdempotencyKey)`.  
- Finance: align with `LedgerTransaction` source keys and service-level duplicate checks.

### 3.5 Authorization revalidation

At confirm:

- `IPermissionService.CanAsync(tab, action)` for mapped operation.  
- If Staff + destructive: route to `IApprovalService` instead of immediate execute (manager approves in Admin).  
- `FinanceMonthLockService` on transaction date.

### 3.6 Concurrency

- For updates: pass expected `UpdatedDate` or row version in pending payload; service rejects stale.  
- For herd/finance hot paths: consider DB transaction isolation already used in `ExecuteInTransactionAsync`.

### 3.7 Compensating transactions

| Action type | Undo strategy |
|-------------|----------------|
| Create record | Delete if no downstream links (same rules as UI delete) |
| Finance posting | Reverse via `ICashMovementService.RemoveAsync` + service delete where allowed |
| Breeding birth | **No simple undo** — disallow AI undo; admin manual only |
| Backup | **Never** via AI |

Limit undo stack depth (prototype: **5**) and time window.

---

## 4. Risks if AI writes ship without above

| Risk | Severity |
|------|----------|
| Duplicate salary/expense posting | Critical |
| Closed-month violation | Critical |
| Staff escalating privilege via prompt | High |
| Cross-user action if pending IDs guessed | High (mitigate: user-scoped pending + random IDs) |
| LLM hallucinated amounts | High (mitigate: confirm shows server-computed preview only) |
| Cost blowout (OpenAI) | Operational High |
| Data exfiltration via creative prompts | Medium (read tools already leak authorized data) |

---

## 5. Backup and restore

- AI must not call `BackupCenter.Import`, `ClearFarmData`, or `Dashboard.Import`.  
- Hard deny list in tool registry even for Admin role.

---

## 6. Recommendation

**Do not enable `Features:AssistantEnabled` in production for write-capable releases until:** persistent audit, pending/confirm flow, and idempotency are implemented and covered by integration tests (finance month lock + Staff approval paths).

Read-only expansion is lower risk but still needs **conversation persistence policy** and **rate limits** before owner-facing rollout.