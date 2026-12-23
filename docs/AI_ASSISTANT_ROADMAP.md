# AI assistant — technical assessment (Sandeel Farms)

Index: [ARCHITECTURE.md](../ARCHITECTURE.md) · **Documentation only — no implementation in this assignment.**

## Current implementation

| Component | Status |
|-----------|--------|
| Feature flag | `Features:AssistantEnabled` (default false) |
| UI | `_AssistantPanel.cshtml` drawer |
| API | `POST /Assistant/Chat` |
| Service | `AssistantService` + `OpenAiLlmClient` |
| Tools | 7 read-only tools (milk, finance, expenses, reports, dashboard, navigation) |
| Permissions | `assistant` tab `view`; tools check finance visibility |
| Conversation | In-memory `AssistantConversationStore` (not durable) |
| Explicit limitations | Invoice queries blocked in service layer |

---

## Reusable functionality (today)

| Asset | Use for AI |
|-------|------------|
| `IFarmMetricsService` | KPI answers |
| `IReportsService` | Structured report blocks |
| `ISearchService` / `IGoatService` | Animal lookup narratives |
| `IFinanceService` read APIs | P&amp;L, integrity (with visibility) |
| `AssistantNavigationCatalog` | Deep links / module routing suggestions |
| `IPermissionService` | Enforce same tab rules as UI |
| `IAuditService` | **Recommended** for logging AI-initiated actions (future writes) |

---

## Suitable service methods for new **read** tools

Low risk expansions (call existing methods only):

- `IBreedingService.GetDoeProfileAsync`, `GetNowJobsAsync`  
- `IFeedService.GetFeedPageAsync` (summary slices)  
- `IVaccineService` due lists  
- `ITaskService` open tasks  
- `IApprovalService.CountPendingAsync` (managers)  

---

## Missing capabilities (for full Sandeel Farms AI spec)

| Gap | Impact |
|-----|--------|
| Write tools | No create/update/delete via assistant |
| Durable chat history | Restarts lose context |
| User-visible citations | Partial — blocks are structured but not entity-linked |
| Herd/breeding tools | Not exposed to LLM yet |
| Task creation / approvals | No tools |
| Multi-modal (voice) | Client hooks exist; server STT not integrated |
| Rate limiting / quotas | Not visible in code |
| Prompt injection hardening | Basic tool allowlist only |

---

## Required new components (recommendations)

1. **`IAssistantAuditService` or extend `IAuditService`** — log prompts, tool calls, outcomes (no PII in logs policy TBD).  
2. **Persistent conversation store** — table or external cache keyed by user + conversation id.  
3. **Tool registry** — attribute-driven registration already via DI; extend with metadata (risk class: read/write).  
4. **Write tool gateway** — single façade that validates permissions, approvals, month lock, then calls existing services.  
5. **Configuration** — per-environment model selection, token budgets (partially present).

---

## Database changes (if persisting conversations / audit)

| Table (proposed) | Purpose |
|------------------|---------|
| `AssistantConversations` | Metadata |
| `AssistantMessages` | Turn history |
| `AssistantToolInvocations` | Audit |

**Existing schema has no assistant tables.**

---

## Integrations

| Integration | Need |
|-------------|------|
| OpenAI | Already present |
| Optional: Azure OpenAI | Would need alternate `ILlmClient` impl |

---

## Security and financial risks

| Risk | Mitigation direction |
|------|----------------------|
| Privilege escalation via prompts | Keep write path off; reuse `IPermissionService` per tool |
| Finance data leakage to Staff | Reuse `FinanceVisibility` in every finance tool |
| Destructive bulk writes | Never expose `ClearFarmData`, import, or delete tools without dual approval |
| Month-close bypass | All write tools must call `FinanceMonthLockService` |
| Overdraft / duplicate money | Route payments through `ICashMovementService` + `IDoubleEntryGuardService` |
| Credential exfiltration | Tools must not return connection strings, user hashes, or API keys |

---

## Implementation sequence (recommended)

1. Enable read-only tools in staging; turn on `AssistantEnabled`.  
2. Add herd/breeding/feed read tools.  
3. Persistent conversations + audit log.  
4. Prototype **one** write tool behind approval (e.g. create task).  
5. Expand writes only with architect sign-off per module.

---

## Dependencies

- OpenAI availability and `OpenAI__ApiKey`  
- Permission matrix updates if new tools need new tabs  
- E2E: `AssistantFlowTests` when Playwright available  

---

## Architect approval needed for

- Any write-capable tool  
- Storing conversation content in PostgreSQL  
- Changing finance or breeding data via non-UI channels  
- Third-party LLM providers processing farm financial data  