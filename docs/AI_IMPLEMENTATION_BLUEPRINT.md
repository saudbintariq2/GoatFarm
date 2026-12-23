# AI implementation blueprint

**Gate:** Solution Architect approval required before coding.  
**References:** [AI_COVERAGE_MATRIX.md](AI_COVERAGE_MATRIX.md), [AI_SECURITY_REVIEW.md](AI_SECURITY_REVIEW.md), [AI_DATABASE_PROPOSAL.md](AI_DATABASE_PROPOSAL.md), [AI_PROVIDER_ARCHITECTURE.md](AI_PROVIDER_ARCHITECTURE.md), [ARCHITECTURE_VALIDATION_REPORT.md](ARCHITECTURE_VALIDATION_REPORT.md)

---

## Part A — Existing assistant audit

### A.1 Surface area

| Item | Detail |
|------|--------|
| Endpoint | `POST /Assistant/Chat` — `AssistantController.Chat` |
| Request | `AssistantChatRequest` — `Message`, `ConversationId?`, `TimeZone?` |
| Response | `AssistantTurnResponse` — `ConversationId`, `Blocks[]` |
| Feature flag | `Features:AssistantEnabled` → `_Layout.cshtml` + `sideAiAssistantBtn` |
| UI | `Views/Shared/_AssistantPanel.cshtml`, logic in `goat-records.js` |
| Registration | `DependencyInjection.cs` — OpenAI singleton, tools scoped, `AssistantConversationStore` singleton |

### A.2 OpenAI client

- Class: `OpenAiLlmClient`  
- Loop: up to `maxToolExecutions` rounds; function tools; tool results as JSON strings  
- **No** token/cost persistence (provider may return usage — not captured today)

### A.3 Tool interface

`IAssistantTool` — `Name`, `Description`, `ParametersJsonSchema`, `ExecuteAsync(arguments, AssistantToolContext, ct)`

`AssistantToolContext`: `UserId`, `IPermissionService Permissions`, `Today` (timezone-aware).

### A.4 Seven read tools — trace to services and data

| Tool name | Permission | Service method | Primary entities / tables |
|-----------|------------|----------------|---------------------------|
| `get_milk_summary` | `products` view | `IMilkService.QueryRangeAsync` | `MilkProductions`, `MilkSales`, `MilkWastes` |
| `get_milk_records` | `products` view | `IMilkService.QueryRangeAsync` | `MilkProductions` |
| `get_finance_summary` | `finance` view | `IFinanceService.GetFinancePageAsync` | Aggregates over `Expenses`, `Incomes`, feed/vaccine purchases, employees, etc. |
| `get_expenses` | `finance` view | `IFinanceService.GetFinancePageAsync` | `Expenses` |
| `get_reports` | `reports` view; finance stripped if no finance view | `IReportsService.GetReportsPageAsync` | Multi-table aggregates |
| `get_dashboard` | `dashboard` view; `FinanceVisibility.WithoutFinance` | `IStatisticsService.GetDashboardAsync` | Herd, milk, vaccines, optional finance |
| `resolve_navigation` | Per-destination tab view | `AssistantNavigationCatalog` only | None (URL builder) |

### A.5 FinanceVisibility

- Static helpers in `FinanceVisibility.cs`  
- Used by `GetDashboardTool`, `GetReportsTool` when `finance` view denied  
- Finance tools return **Denied** block for Staff (no finance tab)

### A.6 Permission enforcement layers

1. MVC: `FarmPermissionMap` `Assistant.Chat` → `assistant` + `view`  
2. Tool: `context.Permissions.CanAsync(tab, view)`  
3. Navigation tool: destination → tab map in `AssistantNavigationCatalog`

### A.7 Conversation lifecycle

1. Client sends `conversationId` or server generates GUID  
2. `AssistantConversationStore.Get` loads prior turns from `IMemoryCache` (key `assistant:conv:{userId}:{id}`)  
3. After reply, `Append` stores truncated user + assistant text (max 8 turns, 30 min sliding)  
4. **Lost** on app pool recycle, scale-out, or cache eviction

### A.8 Error handling

| Code | When |
|------|------|
| `not_configured` | No API key |
| `permission_denied` | Tool denied |
| `validation` | Bad args / message length |
| `tool_limit` | >4 tools per turn |
| `provider_error` / `timeout` | OpenAI failures |
| `unsupported` | Invoice question heuristic |
| `malformed_model` | Unknown tool from model |

Controller catches unexpected exceptions → HTTP 500 generic message.

### A.9 Tests (assistant)

| File | Focus | Count (approx) |
|------|-------|----------------|
| `AssistantServiceTests` | Chat flow, grounding, invoice block | 14 |
| `AssistantToolTests` | Each tool | 18 |
| `AssistantPermissionTests` | Tab mapping | 2 |
| `AssistantNavigationTests` | Paths | 2 |
| `AssistantDateRangeTests` | Parsing | 5 |
| `AssistantControllerTests` | HTTP | 3 |
| `AssistantVoiceTests` | JS source patterns | 17 |
| `AssistantUiTests` | Razor strings | 3 |
| `MilkRangeQueryTests` | Milk query | 2 |
| `E2E/AssistantFlowTests` | Playwright (skipped without env) | 2 |

### A.10 Production readiness verdict

| Area | Verdict |
|------|---------|
| Read-only Q&A | **Beta** — feature off by default |
| Voice | **Client demo** — not server-grade |
| Writes | **Not present** |
| Security/compliance | **Insufficient** for owner financial data at scale |
| Spec parity | **~15%** of prototype AI surface (7 read tools vs 32 actions + confirm/undo) |

---

## Part B — Architecture diagrams

Legend: `[Existing]` solid · `[Proposed]` dashed in descriptions.

### B.1 Assistant component architecture

```mermaid
flowchart TB
  subgraph Web_Existing[Web - Existing]
    UI["_AssistantPanel + goat-records.js"]
    AC[AssistantController]
  end
  subgraph App_Existing[Application - Existing]
    IAS[IAssistantService]
    ITool[IAssistantTool x7]
    ILlm[ILlmClient]
    FV[FinanceVisibility]
    NAV[AssistantNavigationCatalog]
  end
  subgraph Infra_Existing[Infrastructure - Existing]
    AS[AssistantService]
    OAI[OpenAiLlmClient]
    STORE[AssistantConversationStore]
    TOOLS[Tool implementations]
    DOM[Domain Services]
  end
  subgraph Proposed[Proposed]
    GW[IAssistantActionGateway]
    CONF[AssistantController Confirm]
    AUD[(AssistantAuditEntry)]
    CONV[(AssistantConversation)]
    PA[(AssistantPendingAction)]
  end
  UI --> AC
  AC --> IAS
  IAS --> AS
  AS --> ILlm
  ILlm --> OAI
  AS --> TOOLS
  TOOLS --> DOM
  TOOLS --> FV
  AS --> STORE
  AS -.-> GW
  CONF -.-> GW
  GW -.-> PA
  AS -.-> AUD
  STORE -.-> CONV
```

### B.2 Read-only query flow (existing)

```mermaid
sequenceDiagram
  participant U as User browser
  participant C as AssistantController
  participant S as AssistantService
  participant L as OpenAiLlmClient
  participant T as IAssistantTool
  participant D as Domain service
  participant DB as PostgreSQL
  U->>C: POST Chat + CSRF
  C->>S: ChatAsync(userId, request)
  S->>S: Load memory cache history
  S->>L: CompleteTurnAsync + tools
  L->>T: executeTool(name, args)
  T->>T: CanAsync(tab, view)
  T->>D: Query async
  D->>DB: EF read
  DB-->>D: rows
  D-->>T: ViewModel
  T-->>L: JSON tool result
  L-->>S: final text
  S->>S: Grounding check
  S->>S: Append cache
  S-->>C: AssistantTurnResponse
  C-->>U: JSON blocks
```

### B.3 Voice request flow (proposed + partial existing)

```mermaid
sequenceDiagram
  participant U as User
  participant B as Browser Web Speech
  participant UI as goat-records.js
  participant C as AssistantController
  participant STT as ISpeechToTextProvider Soniox proposed
  participant S as AssistantService
  U->>B: Mic audio optional
  alt Browser STT existing
    B-->>UI: transcript
  else Server STT proposed
    UI->>C: POST audio
    C->>STT: TranscribeAsync
    STT-->>C: text
    C-->>UI: transcript
  end
  UI->>C: POST Chat message=transcript
  C->>S: ChatAsync
  Note over S: Same as read-only flow
  S-->>UI: blocks
  UI->>U: speechSynthesis optional
```

### B.4 Photo / document flow (proposed)

```mermaid
sequenceDiagram
  participant U as User
  participant C as AssistantController
  participant V as IImageUnderstandingProvider
  participant S as AssistantService
  participant G as IAssistantActionGateway
  U->>C: POST attachment upload
  C->>C: Store AssistantAttachment blob
  C->>V: AnalyzeAsync receipt or tag
  V-->>C: extracted fields draft
  C->>G: ProposeStructuredAction
  G-->>U: Preview blocks confirm card
  Note over U: User confirms via Part B.5
```

### B.5 Confirmed write operation flow (proposed)

```mermaid
sequenceDiagram
  participant U as User
  participant C as AssistantController
  participant G as IAssistantActionGateway
  participant P as AssistantPendingAction DB
  participant E as AssistantActionExecutor
  participant R as IPermissionService
  participant M as FinanceMonthLockService
  participant S as Domain service
  participant A as IAuditService
  U->>C: Chat proposes write
  C->>G: Build preview
  G->>P: Insert pending ExpiresAt
  G-->>U: Preview + pendingId
  U->>C: POST Confirm pendingId idempotencyKey
  C->>E: ExecuteAsync
  E->>R: Revalidate permissions
  E->>M: EnsureEditableAsync date
  E->>P: Load pending not expired
  E->>S: Existing service method
  S-->>E: result entity id
  E->>A: Audit farm + AI audit
  E->>P: Mark confirmed
  E-->>U: Success blocks
```

### B.6 Audit and undo flow (proposed)

```mermaid
sequenceDiagram
  participant U as User
  participant C as AssistantController
  participant H as AssistantExecutionHistory
  participant S as Domain service
  participant CM as ICashMovementService
  U->>C: POST Undo last
  C->>H: Last undoable for user
  H->>S: Compensating delete or reverse
  S->>CM: RemoveAsync reference
  S-->>H: Mark UndoneAtUtc
  H-->>U: Outcome
  Note over H: Max 5 stack prototype rule
```

---

## Part C — Implementation roadmap

Owner specification often groups **Phase 1 read**, **Phase 2 confirm writes**, **Phase 3 voice/guides**. Recommended **technical** sequence (dependency-driven):

### Milestone M0 — Gate prerequisites (no user-facing AI change)

| | |
|--|--|
| **Scope** | Docs + CI: Postgres tests in pipeline, README/solution fix |
| **Reuse** | `GoatFarm.slnx`, `docker-compose` |
| **New** | GitHub Action or Railway check running `dotnet test` |
| **DB** | None |
| **API** | None |
| **Security** | — |
| **Tests** | 402 unit tests green; optional `GOATFARM_TEST_PG` job |
| **Acceptance** | CI green on main; architect signs validation report |
| **Depends** | — |

### Milestone M1 — Read-only hardening (Phase 1 subset)

| | |
|--|--|
| **Scope** | Enable assistant in staging; audit logging; rate limits; expand read tools (herd, breeding summary, vaccine due) |
| **Reuse** | `AssistantService`, all 7 tools, `IFarmMetricsService`, `IGoatService`, `IVaccineService` |
| **New** | `AssistantAuditEntry` persistence; `IAssistantRateLimiter`; 3–5 new read tools |
| **DB** | `AssistantAuditEntry`, optional `AssistantUsageDaily` |
| **API** | Same `Chat`; optional `GET /Assistant/Status` |
| **Security** | Per-user rate limit; no new write surface |
| **Tests** | Tool tests per new tool; permission tests; audit row created |
| **Acceptance** | Staff/Manager/Admin permission matrix unchanged; finance hidden for Staff |
| **Depends** | M0 |

### Milestone M2 — Persistent conversations (Phase 1)

| | |
|--|--|
| **Scope** | Replace memory cache with DB; multi-instance safe |
| **Reuse** | `AssistantConversationStore` interface extraction |
| **New** | `AssistantConversation`, `AssistantMessage` repos |
| **DB** | Tables per [AI_DATABASE_PROPOSAL.md](AI_DATABASE_PROPOSAL.md) |
| **API** | `Chat` loads/saves DB history |
| **Security** | UserId scoping; retention job |
| **Tests** | Integration: two turns survive app restart |
| **Acceptance** | No cross-user conversation access |
| **Depends** | M1 |

### Milestone M3 — Confirmation + write gateway (Phase 2 core)

| | |
|--|--|
| **Scope** | `Propose`/`Confirm`; idempotency; month lock; Staff → approval |
| **Reuse** | All finance/goat/feed **services**; `IApprovalService`; `FinanceMonthLockService` |
| **New** | `IAssistantActionGateway`, `AssistantActionExecutor`, `POST /Assistant/Confirm` |
| **DB** | `AssistantPendingAction`, `AssistantExecutionHistory` |
| **API** | Confirm endpoint; pending status |
| **Security** | Full [AI_SECURITY_REVIEW.md](AI_SECURITY_REVIEW.md) |
| **Tests** | Closed month blocked; duplicate confirm once; Staff expense → approval queue |
| **Acceptance** | Zero direct LLM→DbContext writes; finance parity with UI |
| **Depends** | M2, architect sign-off |

### Milestone M4 — First write tools (Phase 2 narrow)

| | |
|--|--|
| **Scope** | Low-risk writes: `add_task`, `record_weight`, `add_expense` (manual only) |
| **Reuse** | `ITaskService`, `IGoatService`, `IFinanceService.AddExpenseAsync` |
| **New** | Write tool adapters calling gateway only |
| **DB** | Execution history links |
| **API** | — |
| **Security** | Risk class `financial` for expense |
| **Tests** | E2E propose→confirm→row exists |
| **Acceptance** | Matches UI validation errors |
| **Depends** | M3 |

### Milestone M5 — Voice server STT (Phase 3 partial)

| | |
|--|--|
| **Scope** | Soniox or chosen provider behind `ISpeechToTextProvider` |
| **Reuse** | Client UI mic button |
| **New** | Audio upload endpoint; provider adapter |
| **DB** | Optional attachment metadata |
| **Security** | Audio size limits; auth |
| **Tests** | Mock provider integration |
| **Acceptance** | Urdu/English transcript feeds Chat |
| **Depends** | M1 |

### Milestone M6 — Guides, glossary, summaries (Phase 3)

| | |
|--|--|
| **Scope** | Treatment/Feeding guides; glossary; daily digest job |
| **Reuse** | `IReportsService`, notifications patterns |
| **New** | Content tables; admin CRUD UI (future); read tools |
| **DB** | Guide + glossary tables |
| **Depends** | M2 |

### Milestone M7 — Undo + advanced writes (Phase 3 / deferred)

| | |
|--|--|
| **Scope** | Undo stack; breeding/finance advanced actions |
| **Risk** | High — breeding birth not undoable lightly |
| **Depends** | M4 + domain compensating design per entity |

---

## Part D — Appendix: API DTO patterns

### Assistant

```text
POST /Assistant/Chat
Body: { message: string, conversationId?: string, timeZone?: string }
Response: { conversationId: string, blocks: AssistantBlock[] }
```

`AssistantBlock` kinds: `text`, `summary`, `table`, `chart`, `navigate`, `error`, `clarify`.

### Farm modules (pattern)

- **GET** `/{Controller}/Index` — Razor shell  
- **GET/POST** `/{Controller}/{Action}` — JSON; body = ViewModel from `GoatFarm.Application.ViewModels.{Module}`  
- Inspect controller method signature for exact type names (240 mapped actions in [API_REFERENCE.md](API_REFERENCE.md)).

### Proposed confirm (not implemented)

```text
POST /Assistant/Confirm
Body: { pendingActionId: guid, idempotencyKey: guid, confirm: true }
```

---

## Part E — Do not implement without approval

- Write tools bypassing gateway  
- Backup/import/clear tools  
- Auto-execution without confirm for financial mutations  
- Production `AssistantEnabled` without audit + rate limits  