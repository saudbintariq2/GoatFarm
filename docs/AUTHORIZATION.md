# Authorization

Index: [ARCHITECTURE.md](../ARCHITECTURE.md) · Map: `src/GoatFarm.Web/Authorization/FarmPermissionMap.cs`

## Mechanisms (layers)

| Layer | Mechanism |
|-------|-----------|
| Transport | Cookie authentication (ASP.NET Identity) |
| Coarse roles | `Admin`, `Manager`, `Staff` (`FarmRoles`) |
| Fine permissions | Per-tab `view`, `add`, `edit`, `delete` (`FarmActions`) |
| Enforcement | `FarmPermissionFilter` on every MVC action |
| UI gating | `VisibleTabKeys`, `FarmPermissionsJson` in `_Layout.cshtml` |
| Approvals | `IApprovalService.NeedsApprovalAsync` for selected mutations |
| Assistant | Tool-level checks via `IPermissionService` |

**Fallback policy:** all endpoints require authenticated user (`Program.cs`); only `Account/Login` and similar use `[AllowAnonymous]`.

---

## Roles

| Role | Purpose |
|------|---------|
| `Admin` | Full tab access; always has `settings` full access even if JSON tampered |
| `Manager` | All tabs except `settings`, `admin`, `backup` by default |
| `Staff` | Operational tabs only; **no delete** on any tab; no finance/trading/projects/settings/backup/admin |

Defined in `src/GoatFarm.Domain/Constants/FarmRoles.cs`.

---

## Permission tabs (`FarmTabs`)

Keys used in JSON storage and checks:

`dashboard`, `tasks`, `herd`, `breeding`, `products`, `feed`, `trading`, `vaccines`, `finance`, `projects`, `reports`, `admin`, `search`, `settings`, `backup`, `assistant`

Legacy: `milk` constant exists but is **not** in `FarmTabs.All` (new seeds skip it). Milk actions map to **`products`** tab in `FarmPermissionMap`.

---

## Default role × tab matrix

Source: `UserSettingsService.DefaultRolePermissions()` (`src/GoatFarm.Infrastructure/Services/UserSettingsService.cs`).

Legend: **F** = full (V+A+E+D), **VAE** = view+add+edit (no delete), **V** = view only, **—** = no access

| Tab | Admin | Manager | Staff |
|-----|-------|---------|-------|
| dashboard | F | F | VAE |
| tasks | F | F | V+A only (no edit/delete) |
| herd | F | F | VAE |
| breeding | F | F | VAE |
| products | F | F | VAE |
| feed | F | F | VAE |
| trading | F | F | — |
| vaccines | F | F | VAE |
| finance | F | F | — |
| projects | F | F | — |
| reports | F | F | VAE* |
| admin | F | — | — |
| search | F | F | VAE |
| settings | F | — | — |
| backup | F | — | — |
| assistant | F | F | V |

\* Staff reports: view/add/edit without delete (same VAE pattern).

**Overrides:**

- Stored in `AppSettings` key `RolePermissions` (JSON).  
- Per-user: `ApplicationUser.PermissionsJson` when `UsesRolePermissions == false`.  
- Admin users always elevated to full tab access in `PermissionService` (`EnsureAdminUserSettings`).

---

## Action mapping

Every controller action (except `Index` on mapped controllers and open controllers) must appear in `FarmPermissionMap.ActionPermissions` as `Controller.Action` → `(tab, action)`.

**Tests:** `PermissionMapTests` fails the build if any action is unmapped.

**Index pages:** `IndexTabs` maps controller name → tab for `view` permission on `GET Index`.

**Special cases:**

| Key | Tab used | Note |
|-----|----------|------|
| `Dashboard.Export` | `settings` | view |
| `Dashboard.Import` | `settings` | edit |
| `Admin.Notices` | `dashboard` | view |
| `Milk.*` | `products` | Legacy controller name |
| `Reminder.*` | `vaccines` | Reminder API |
| `Lookup.*` | `herd` | Shared lookups |

---

## Identity password & lockout

Configured in `Program.cs`:

- Min length 10, digit, upper, lower, non-alphanumeric  
- Lockout 5 failures / 15 minutes  
- Unique email required  

`IUserSettingsService.ValidatePassword` aligns with configurable policy in settings UI.

---

## Finance visibility (Staff)

Even if a user could see finance (custom override), `FinanceVisibility` redacts monetary figures in reports/dashboard for users without finance tab **view**. Assistant tools honor the same checks.

---

## Related

- [API_REFERENCE.md](API_REFERENCE.md) — per-endpoint tab/action column  
- [BUSINESS_RULES.md](BUSINESS_RULES.md) — approvals, month lock  