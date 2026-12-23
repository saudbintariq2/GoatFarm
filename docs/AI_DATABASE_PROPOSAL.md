# AI database extension proposal

**No migrations in this assignment.** Entities below are **proposed** only.

Reuse existing tables where noted — avoid duplicating farm operational data.

---

## 1. Design principles

- Farm facts stay in existing entities (`Goat`, `Expense`, etc.).  
- AI tables store **conversation**, **intent**, **audit**, and **content** (guides, glossary).  
- Attachments store **metadata + blob pointer** (filesystem/S3), not duplicate business rows.  
- Retention: conversations 90–365 days (policy TBD); audit 7+ years for financial actions.

---

## 2. Proposed entities

### 2.1 `AssistantConversation`

| Field | Type | Notes |
|-------|------|-------|
| Id | int PK | |
| PublicId | string unique | Client `conversationId` |
| UserId | FK → AspNetUsers | Owner |
| Title | string? | Optional summary |
| Channel | enum | `web`, `voice`, `whatsapp` |
| Language | string? | `ur-PK`, `en-US` |
| CreatedDate, UpdatedDate | UTC | Last message time |

**Relationships:** 1:N `AssistantMessage`.  
**Reuse:** Identity user table.

---

### 2.2 `AssistantMessage`

| Field | Type | Notes |
|-------|------|-------|
| Id | int PK | |
| ConversationId | FK | |
| Role | enum | `user`, `assistant`, `system` |
| Content | text | Truncated/stored per policy |
| BlocksJson | jsonb | Structured `AssistantBlock` snapshot |
| CreatedDate | UTC | |

**Retention:** Purge with conversation or anonymize.

---

### 2.3 `AssistantPendingAction`

| Field | Type | Notes |
|-------|------|-------|
| Id | int PK | |
| PublicId | GUID | Confirm URL token |
| UserId | FK | |
| ConversationId | FK? | |
| ToolName | string | e.g. `propose_add_expense` |
| ActionKey | string | Maps to service operation |
| PayloadJson | jsonb | Validated DTO |
| PreviewJson | jsonb | Human-readable confirm card |
| RiskClass | enum | `read`, `low`, `financial`, `irreversible` |
| Status | enum | `pending`, `confirmed`, `expired`, `cancelled` |
| ExpiresAtUtc | datetime | ~30 min |
| IdempotencyKey | string? | Set on confirm |
| CreatedDate, UpdatedDate | | |

**Indexes:** `(UserId, Status)`, unique `PublicId`.

---

### 2.4 `AssistantExecutionHistory`

| Field | Type | Notes |
|-------|------|-------|
| Id | int PK | |
| PendingActionId | FK? | |
| UserId | FK | |
| ToolName | string | |
| Success | bool | |
| ResultSummary | text | |
| AffectedEntityType | string? | |
| AffectedEntityId | int? | Link to domain row |
| IdempotencyKey | string unique per user | |
| ExecutedAtUtc | datetime | |
| UndoneAtUtc | datetime? | |
| UndoExecutionId | int? | Self-FK |

**Purpose:** Idempotency + undo stack.  
**Reuse:** Link `AffectedEntity*` to existing tables for navigation.

---

### 2.5 `AssistantAuditEntry`

| Field | Type | Notes |
|-------|------|-------|
| Id | int PK | |
| UserId | FK | |
| ConversationId | FK? | |
| EventType | enum | `chat`, `tool_call`, `confirm`, `execute`, `provider_error` |
| ToolName | string? | |
| PromptHash | string? | SHA-256, not raw prompt if policy requires |
| DetailJson | jsonb | Redacted args/results |
| Provider | string | `openai`, `anthropic`, … |
| Model | string | |
| InputTokens, OutputTokens | int? | If provider returns |
| EstimatedCostUsd | decimal? | Computed |
| CreatedDate | UTC | |

**Reuse pattern:** Complement `AuditLogEntry` — farm `AuditLogEntry` stays for business modules; AI-specific volume separated.

---

### 2.6 `AssistantAttachment`

| Field | Type | Notes |
|-------|------|-------|
| Id | int PK | |
| UserId | FK | |
| ConversationId | FK? | |
| FileName | string | |
| ContentType | string | |
| SizeBytes | long | |
| StorageKey | string | S3/local path |
| Sha256 | string | Dedup |
| ParsedText | text? | OCR output |
| CreatedDate | | |

**Relationships:** optional link to pending action for receipt photos.

---

### 2.7 `AssistantUserPreference`

| Field | Type | Notes |
|-------|------|-------|
| UserId | PK FK | |
| PreferencesJson | jsonb | language, voice on/off, default period |
| UpdatedDate | | |

**Reuse:** Similar to `ApplicationUser.PermissionsJson` pattern.

---

### 2.8 `GlossaryTerm` / `GlossarySuggestion`

| Entity | Purpose |
|--------|---------|
| `GlossaryTerm` | Approved term, definition, aliases (Urdu/English), `ApprovedBy`, active flag |
| `GlossarySuggestion` | Worker-submitted term; status `pending/approved/rejected` |

**Reuse:** Inject into system prompt chunks — do not duplicate in `AppSettings`.

---

### 2.9 `TreatmentGuideEntry` / `FeedingGuideEntry`

| Field | Purpose |
|-------|---------|
| Slug, Title, BodyMarkdown | Owner-editable knowledge |
| Tags | symptom, severity, age class |
| LinkedVaccineId / LinkedFeedPlanId | Optional FKs to **existing** entities |
| Version, PublishedAt | |

**Reuse:** `Vaccine`, `FeedPlan`, `GoatTreatment` for operational data; guides are **documentation**, not replacements.

---

### 2.10 `AssistantUsageDaily` (spending)

| Field | Notes |
|-------|-------|
| Date, UserId? | Aggregate per user or farm |
| Provider, Model | |
| InputTokens, OutputTokens | |
| EstimatedCostUsd | |
| RequestCount | |

**Purpose:** Cost caps and owner reporting. No PII in aggregates.

---

## 3. Entities explicitly not duplicated

| Do not duplicate | Use instead |
|------------------|-------------|
| Goats, expenses, milk | Existing tables + services |
| Approval queue | Extend flow: AI may **create** `ApprovalRequest` with `PayloadJson` |
| Full audit log | Keep `AuditLogEntry` for executed business events; AI audit for LLM layer |
| Role permissions | `AppSettings.RolePermissions` |

---

## 4. ER sketch (proposed only)

```mermaid
erDiagram
  AspNetUsers ||--o{ AssistantConversation : owns
  AssistantConversation ||--o{ AssistantMessage : has
  AspNetUsers ||--o{ AssistantPendingAction : proposes
  AssistantPendingAction ||--o| AssistantExecutionHistory : executes
  AspNetUsers ||--o{ AssistantAuditEntry : generates
  AssistantConversation ||--o{ AssistantAttachment : may_have
  AspNetUsers ||--|| AssistantUserPreference : preferences
  GlossarySuggestion }o--|| GlossaryTerm : becomes
```

---

## 5. Migration sequencing (recommendation)

1. `AssistantAuditEntry` + usage (read-only rollout observability)  
2. `AssistantConversation` + `AssistantMessage`  
3. `AssistantPendingAction` + `AssistantExecutionHistory`  
4. Guides + glossary  
5. Attachments  

Architect approval required before step 3.