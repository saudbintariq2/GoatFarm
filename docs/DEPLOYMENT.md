# Deployment

Index: [ARCHITECTURE.md](../ARCHITECTURE.md)

## Application host

- **Target:** ASP.NET Core 9 web app (`GoatFarm.Web`)
- **Solution:** `GoatFarm.slnx` at repo root
- **Entry:** `Program.cs` — `dotnet run --project src/GoatFarm.Web`
- **Init-only:** `dotnet run --project src/GoatFarm.Web -- --initialize-only` migrates/seeds then exits

---

## Environments

| Environment | Config |
|-------------|--------|
| Development | `appsettings.Development.json` (not published); optional `Seed:DemoData` |
| Production | `appsettings.Production.json` + optional `appsettings.Production.Secrets.json` |

Production enables:

- HSTS, HTTPS redirection  
- Strict cookies  
- Optional `Seed:RefreshBooksOnStartup`  
- Seed admin lock (`Security:AllowSeedAdminLogin: false`)  

---

## Database

1. Provision **PostgreSQL** (managed or `docker-compose.yml` for dev).  
2. Set connection string (see [INTEGRATIONS.md](INTEGRATIONS.md)).  
3. Migrations apply automatically on startup via `DatabaseBootstrap`.

Manual EF CLI (from repo):

```powershell
dotnet ef database update --project src/GoatFarm.Infrastructure --startup-project src/GoatFarm.Web
```

---

## Environment variables (names only)

See [ARCHITECTURE.md](../ARCHITECTURE.md) §14. Critical:

- `ConnectionStrings__DefaultConnection` or `DATABASE_URL`  
- `OpenAI__ApiKey` (assistant)  
- AWS credentials for S3 backup (if used)  
- `ADMIN_EMAIL`, `ADMIN2_EMAIL` for identity seed  

---

## Data protection

Keys persisted under:

- `$HOME/ASP.NET/DataProtection-Keys` (Linux/cloud), or  
- `%LocalAppData%\GoatFarm\DataProtection-Keys` (Windows)

Required for stable cookie decryption across restarts.

---

## Reverse proxy

`UseForwardedHeaders` enabled for `X-Forwarded-For`, `X-Forwarded-Proto`, `X-Forwarded-Host`.

---

## Backup & restore

| Operation | Surface |
|-----------|---------|
| Scheduled | `ScheduledBackupHostedService` — `Backup:DailyAt`, `Backup:TimeZone` |
| Manual | Backup Center UI or `IBackupService` |
| Restore | Import JSON — **destructive**; requires `backup` tab edit permission |

See `BackupService` and Postgres tests for round-trip expectations.

---

## Static assets

Published with app under `wwwroot/`. `web.config` included for IIS-compatible hosting.

---

## Production CI/CD (verified in repo)

| Artifact | Purpose |
|----------|---------|
| [`Dockerfile`](../Dockerfile) | Multi-stage build → `GoatFarm.Web.dll` on port **8080** |
| [`railway.toml`](../railway.toml) | Railway builder = Dockerfile |
| [`scripts/deploy-railway.ps1`](../scripts/deploy-railway.ps1) | `dotnet build GoatFarm.slnx -c Release`; git push to `main` or `railway up` |

Remote noted in script: `github.com/saudbintariq2/GoatFarm.git`.  
**GitHub Actions workflows:** not present in this repository — confirm org-level automation separately.

Local database only: [`docker-compose.yml`](../docker-compose.yml) (Postgres 16 on port 55432).

---

## Related

- [INTEGRATIONS.md](INTEGRATIONS.md)  
- [TESTING.md](TESTING.md)  