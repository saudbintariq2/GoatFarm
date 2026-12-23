# AI provider architecture

Compare **existing** OpenAI integration with **proposed** Anthropic (LLM) and Soniox (STT) requirements from the Sandeel specification. **No provider code or purchases in this assignment.**

---

## 1. Existing (shipped)

| Concern | Implementation | Location |
|---------|----------------|----------|
| LLM | OpenAI official SDK `ChatClient` | `OpenAiLlmClient` : `ILlmClient` |
| Config | `OpenAiOptions` — `OpenAI__ApiKey`, model `gpt-4.1-mini`, timeout, max tokens | `OpenAiOptions.cs`, `appsettings.json` |
| Tool schema | OpenAI function tools | `OpenAiLlmClient.CompleteTurnAsync` |
| Speech (client) | Web Speech API | `goat-records.js` |
| TTS (client) | `speechSynthesis` | same |
| Vision / OCR | None | — |
| Cost tracking | None | — |

**Prototype expectation (`architecture_new.md`):** Anthropic Messages API shape (`tool_use` / `tool_result`) at `/api/ai`. **Production MVC diverged to OpenAI** — abstraction already exists via `ILlmClient`.

---

## 2. Proposed abstractions

Keep provider SDKs in **Infrastructure** only. Application defines contracts.

```mermaid
flowchart LR
  subgraph Application
    ILlm[ILlmClient]
    ISTT[ISpeechToTextProvider]
    IVis[IImageUnderstandingProvider]
    ITTS[ITextToSpeechProvider optional]
  end
  subgraph Infrastructure
    OAI[OpenAiLlmClient]
    ANT[AnthropicLlmClient proposed]
    SON[SonioxSpeechToText proposed]
    OAIVis[OpenAiVision or other proposed]
  end
  AS[AssistantService] --> ILlm
  AS --> ISTT
  AS --> IVis
  ILlm --> OAI
  ILlm --> ANT
  ISTT --> SON
  IVis --> OAIVis
```

### 2.1 `ILlmClient` (existing — extend)

| Method | Notes |
|--------|-------|
| `IsConfigured` | |
| `CompleteTurnAsync(messages, tools, executeTool, maxTools, ct)` | Keep tool loop inside client or move to service (today: inside OpenAI client) |

**Anthropic adapter:** Map `LlmToolSpec` → Claude tools; map tool results → `tool_result` blocks. Same `AssistantService` orchestration.

**Selection:** `AI:Provider` = `OpenAI` | `Anthropic`; single active implementation in DI.

### 2.2 `ISpeechToTextProvider` (new)

```csharp
// Proposed shape — not implemented
Task<SpeechToTextResult> TranscribeAsync(
    Stream audio,
    SpeechToTextOptions options, // Language, punctuation, farm vocabulary
    CancellationToken ct);
```

**Soniox:** Primary for Urdu/Punjabi/English farm vocabulary (per spec).  
**Fallback:** Browser Web Speech → send transcript as text (no server audio).

### 2.3 `IImageUnderstandingProvider` (new)

```csharp
Task<ImageUnderstandingResult> AnalyzeAsync(
    Stream image,
    ImagePrompt prompt, // e.g. "receipt totals", "tag on ear"
    CancellationToken ct);
```

Implementations: OpenAI vision, Anthropic vision, or dedicated OCR. Output is **text + structured fields** for confirm flow — never auto-post.

### 2.4 `ITextToSpeechProvider` (optional)

Client TTS may suffice. Server TTS only if consistent voice across devices or WhatsApp channel.

---

## 3. Comparison matrix

| Capability | OpenAI (now) | Anthropic (spec) | Soniox (spec) |
|------------|--------------|------------------|---------------|
| Chat + tools | Yes (`OpenAiLlmClient`) | Not wired | N/A |
| Urdu/Punjabi quality | Model-dependent | Model-dependent | STT speciality |
| Audio ingest | No | No | Yes |
| Image/receipt | No | Optional via Claude vision | N/A |
| Token usage API | Available, **not logged** | Available if wired | Billing per audio minute |
| Deployment secret | `OpenAI__ApiKey` | Would need `Anthropic__ApiKey` | Would need `Soniox__ApiKey` |

---

## 4. Configuration (names only)

| Key | Purpose |
|-----|---------|
| `AI:Provider` | `OpenAI` / `Anthropic` |
| `OpenAI__*` | Existing |
| `Anthropic__ApiKey`, `Anthropic__Model` | Proposed |
| `Soniox__ApiKey`, `Soniox__Model` | Proposed |
| `AI:MaxDailyCostUsd` | Proposed cap |
| `Features:AssistantEnabled` | UI gate |

---

## 5. Separation rules

1. **AssistantService** — orchestration, permissions, grounding rules.  
2. **IAssistantTool** — business capabilities (read/write proposals).  
3. **ILlmClient / ISTT / IVis** — vendor API only.  
4. **No provider types** in `GoatFarm.Web` or `GoatFarm.Domain`.

---

## 6. Recommendation

- **Short term:** Keep OpenAI; add audit token logging on `ILlmClient` result DTO.  
- **Medium term:** Implement `AnthropicLlmClient` behind same interface if owner requires Claude.  
- **STT:** Add Soniox when voice is a launch requirement; until then document browser STT as **Partial** only.  
- **Do not** call multiple LLM providers in one turn without architect approval (cost + consistency).