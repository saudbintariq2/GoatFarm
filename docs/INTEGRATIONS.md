# Integrations

Index: [ARCHITECTURE.md](../ARCHITECTURE.md)

## PostgreSQL

| Item | Detail |
|------|--------|
| Driver | Npgsql EF Core provider 9.x |
| Connection | `ConnectionStringResolver.Resolve` — `ConnectionStrings:DefaultConnection`, `DATABASE_URL`, Azure/Railway env patterns |
| Local dev | `docker-compose.yml` — Postgres 16 on port **55432**, DB `GoatFarmDb` |
| Retry | `EnableRetryOnFailure` (5 retries) |

---

## OpenAI (AI assistant)

| Item | Detail |
|------|--------|
| Package | `OpenAI` 2.5.0 |
| Config | `OpenAI` section in `appsettings.json`; API key via **`OpenAI__ApiKey`** environment variable |
| Client | `OpenAiLlmClient` implements `ILlmClient` |
| Default model | `gpt-4.1-mini` |
| Behavior | Tool-calling loop in `AssistantService`; refuses invoice questions by design |

**Security:** API key is server-side only; never sent to browser.

---

## AWS S3 (backup)

| Item | Detail |
|------|--------|
| Package | `AWSSDK.S3` |
| Class | `S3OffsiteBackupStore.FromConfiguration` |
| Config | `Backup` section + AWS standard env vars (see `BackupOptions`, `BackupService.Storage.cs`) |

Optional — local filesystem storage when S3 not configured.

---

## ASP.NET Core Identity

Built-in; no external IdP. Users stored in `AspNetUsers`.

---

## Email / SMS

**None integrated** for transactional notifications at documentation time. WhatsApp is a **static help link** (`ApplicationSettings:HelpWhatsApp`), not an API.

---

## External libraries (not network integrations)

| Library | Use |
|---------|-----|
| Bootstrap / jQuery | UI |
| EF Core | ORM |

---

## Related

- [DEPLOYMENT.md](DEPLOYMENT.md)  
- [AI_ASSISTANT_ROADMAP.md](AI_ASSISTANT_ROADMAP.md)  