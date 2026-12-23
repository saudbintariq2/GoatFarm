# AI specification coverage matrix

**Target specification:** Sandeel Farms AI Assistant (owner mission list) aligned with prototype behaviour documented in [`architecture_new.md`](../architecture_new.md) (V242: voice UI, `/api/ai`, 32 `ACT` actions, confirm/undo BR-SYS-09, Urdu/Punjabi/English).  
**Current product:** ASP.NET Core MVC + OpenAI tool-calling (`AssistantService`), feature-flagged off.

Legend: **Existing** = shipped in repo · **Partial** = foundation only · **Gap** = not implemented · **Priority** = P0 blocker … P3 nice-to-have

| Requirement | Existing implementation | Reusable service / component | Gap | Proposed implementation | Priority |
|-------------|-------------------------|------------------------------|-----|-------------------------|----------|
| **Voice and transcription** | Browser `SpeechRecognition` + TTS in `goat-records.js` (`createAssistantVoice`); no server STT | Client voice UX patterns; `AssistantChatRequest` could carry transcript | No Soniox/server STT; no Urdu/Punjabi model routing; voice does not work when panel disabled | `ISpeechToTextProvider` (Soniox) + optional Web Speech fallback; upload audio endpoint; language hint `ur-PK`/`en-US` | P1 |
| **Text-based assistant** | `POST /Assistant/Chat`, `_AssistantPanel.cshtml`, `AssistantService` | `IAssistantService`, `ILlmClient`, block UI model | Disabled by default; no production SLO | Enable via config after persistence + audit; rate limits | P0 |
| **Read-only queries** | 7 tools: milk, finance, expenses, reports, dashboard, navigation | `IFinanceService`, `IMilkService`, `IReportsService`, `IStatisticsService` | No herd/breeding/feed/health/trading read tools | Add read tools wrapping existing services | P1 |
| **Financial operations** | Read: `get_finance_summary`, `get_expenses`; UI finance module full CRUD | `IFinanceService`, `ILedgerService`, `ICashMovementService`, month lock | **No AI write**; invoice questions hard-blocked in `AssistantService` | Write tools behind `IAssistantActionGateway` + confirm + month lock + permissions | P0 (after security design) |
| **Feed operations** | Feed module only (UI/API) | `IFeedService` | No assistant queries or writes | Read tool: stock summary; write: purchase via gateway only | P2 |
| **Milk records** | `get_milk_summary`, `get_milk_records` | `IMilkService` | Products/sessions not exposed | Extend tools for sessions/sales if needed | P2 |
| **Livestock operations** | Herd UI/API only | `IGoatService`, `ISearchService` | No assistant | Read: tag lookup, card summary; write: weight/status via gateway | P2 |
| **Health and vaccination** | Health UI/API | `IVaccineService`, `ITreatmentService` | No assistant | Read: due list, treatment history; write: mark done via gateway | P2 |
| **Breeding and kidding** | Breeding UI/API | `IBreedingService`, `IFarmMetricsService` | No assistant | Read: doe profile, pipeline counts; write: cross/birth **high risk** — later phase | P3 |
| **Photo/document processing** | None | `IBackupService` for files only | No vision/OCR pipeline | `IImageUnderstandingProvider` + `AssistantAttachment` store; no auto-posting | P3 |
| **Confirmation workflow** | UI `confirm()` patterns; `ApprovalRequest` for staff deletes (non-AI) | `IApprovalService`, `IApprovalExecutionService` | No AI-specific pending action / preview / expiry | `AssistantPendingAction` + preview endpoint + user confirm (see security doc) | P0 for writes |
| **Persistent conversations** | `AssistantConversationStore` (memory cache, 30 min, 8 turns) | — | Lost on restart/scale-out | DB tables `AssistantConversation`, `AssistantMessage` | P0 |
| **Audit logging** | `IAuditService` for UI mutations; assistant logs tools to **app log only** | `IAuditService` | No AI audit trail in DB | `AssistantAuditEntry` for prompt/tool/result hashes | P0 |
| **Undo** | Breeding UI toast undo (session); prototype `undoLast` (32 ACT) | Domain-specific reverse operations sparse | No assistant undo stack | Compensating commands per action type; 5-min window; same user | P2 |
| **User-specific memory** | None | `AppSettings` pattern | No per-user preferences for AI | `AssistantUserPreference` JSON (tone, language, default month) | P3 |
| **Editable glossary** | Domain terms in code/docs only | — | None | `GlossaryTerm` + staff suggest / admin approve | P3 |
| **Treatment Guide** | Treatment records in DB | `ITreatmentService`, `GoatTreatment` | No guide content model | `TreatmentGuideEntry` (symptom → protocol text); read-only AI tool | P3 |
| **Feeding Guide** | Feed plans/recipes in DB | `IFeedService`, helpers | No narrative guide | `FeedingGuideEntry` + tool linking to `FeedPlan` | P3 |
| **WhatsApp integration** | Static `HelpWhatsApp` link in layout | — | No API | Out of scope unless Business API approved; keep link | P3 |
| **Offline queue** | None (server always online) | — | Prototype `SandeelCloud` outbox not in MVC app | Mobile PWA + sync is separate program; assistant needs online LLM | P3 (or N/A server) |
| **Daily summaries** | Dashboard/reports data exists | `IFarmMetricsService`, `IReportsService` | No scheduled push | Hosted job + optional notification channel; AI narrates existing metrics | P2 |
| **Owner alerts** | `Admin.Notices`, report alerts | `IAuditService`, `IReportsService` | No proactive AI alerts | Rule engine + digest; not LLM-only | P2 |
| **Worker mode** | Staff role + reduced permissions (`DefaultRolePermissions`) | `IPermissionService`, `FinanceVisibility` | No simplified AI UX | Worker persona = same permission matrix; UI shortcuts + stricter write gates | P1 |

### Prototype `ACT` actions (32) vs MVC

| Prototype action (architecture_new.md) | MVC equivalent | AI today |
|----------------------------------------|----------------|----------|
| recordMilk / sellMilk | Milk/Products controllers | Read only |
| sellProduct, recordProduction | Products | Gap |
| buyFeed | Feed | Gap |
| addExpense / addIncome | Finance | Gap |
| paySalary, ownerFunding | Finance payroll/partners | Gap |
| recordWeight, changeStatus | Goat | Gap |
| recordTreatment, markRecovered | Vaccine/Treatment | Gap |
| vaccinateGoat/Group | Vaccine | Gap |
| recordHeat, recordCross, recordScan, recordKidding | Breeding | Gap |
| recordDeath, sellGoat, addGoat | Goat | Gap |
| addTask, completeTask | Tasks | Gap |
| buyVaccine | Vaccine | Gap |
| addInvoice, addSupplierBill, receivePayment, paySupplier, moneyTransfer | Finance ledger | Gap |
| backupNow | Backup | Gap (must stay disallowed for AI) |
| undoLast | — | Gap |

---

## Dependency on other docs

- Security: [AI_SECURITY_REVIEW.md](AI_SECURITY_REVIEW.md)  
- Data model: [AI_DATABASE_PROPOSAL.md](AI_DATABASE_PROPOSAL.md)  
- Providers: [AI_PROVIDER_ARCHITECTURE.md](AI_PROVIDER_ARCHITECTURE.md)  
- Roadmap: [AI_IMPLEMENTATION_BLUEPRINT.md](AI_IMPLEMENTATION_BLUEPRINT.md)  