# UI architecture

Index: [ARCHITECTURE.md](../ARCHITECTURE.md) · Module pages: [MODULE_CATALOG.md](MODULE_CATALOG.md)

## Pattern: Product UI shell

The application uses a **single authenticated shell** (`Views/Shared/_Layout.cshtml`) branded via `ApplicationSettings` (farm name, Sandeel mark, device code). Each module loads one **Index** view that mounts a large client script.

This matches the legacy **Product UI Template** from the static `goat-records` / `index_new.html` prototype:

- Top hero with farm name / page title  
- Collapsible sidebar navigation (`navItems` in layout)  
- Card-based panels and modals  
- CSS variables and components in `wwwroot/css/farm-pro.css` and `goat-records.css`  
- Module-specific parity sheets: `products.css`, `accounting.css`, `trading-parity.css`, `projects-parity.css`

---

## Layout & navigation

| Asset | Role |
|-------|------|
| `_Layout.cshtml` | Shell, nav, permissions JSON, assistant drawer hook |
| `_ViewStart.cshtml` | Sets layout |
| `_NavIcon.cshtml` | Sidebar icons |
| `_GoatLogoMark.cshtml` | Brand mark |
| `_AssistantPanel.cshtml` | AI drawer (if `Features:AssistantEnabled`) |

**Nav visibility:** Only tabs present in `ViewData["VisibleTabKeys"]` (computed by `FarmPermissionFilter`).

**Mobile:** Responsive sidebar collapse tested in E2E (`ResponsiveNav_*` tests).

**Routes:** Standard MVC — no client-side router.

---

## JavaScript modules

| File | Module |
|------|--------|
| `site.js` | CSRF token, shared fetch helpers |
| `goat-records.js` | Dashboard, herd, feed, health sections |
| `goat-card.js` | Goat card modal |
| `breeding-page.js`, `breeding-doe-status.js` | Breeding |
| `products-module.js` | Products |
| `finance-ledger.js` | Finance & ledger |
| `trading-module.js` | Trading |
| `projects-module.js` | Projects |
| `admin-module.js` | Admin |

**API pattern:**

1. Read antiforgery from page meta / `site.js`.  
2. `fetch('/Controller/Action', { method, headers: { 'X-CSRF-TOKEN': token }, body: JSON })`.  
3. Render JSON into DOM templates (string/HTML builders in JS).

**Validation:** Client-side checks for UX; authoritative validation in services/controllers.

---

## Reusable UI concepts

| Concept | Location |
|---------|----------|
| Goat card modals | `Shared/_GoatCardModals.cshtml`, `goat-card.js` |
| Breeding doe status modal | `_BreedingDoeStatusModal.cshtml` |
| Pagination partials | `Goat/_HerdPagination`, `Milk/_MilkPagination` |
| Search profile drawer | `Search/_SearchProfile.cshtml` |
| Products shell | `Products/_ProductsShell.cshtml` |

---

## Design system (CSS)

- **Primary sheets:** `farm-pro.css` (layout, sidebar, hero), `goat-records.css` (legacy component parity)  
- **Bootstrap 5** for grid/utilities (`wwwroot/lib/bootstrap`)  
- **Typography & color:** CSS variables in farm-pro (inspect file for `--fp-*` tokens)  
- **Forms:** Inline validation classes + jQuery Validate on account login (`_ValidationScriptsPartial`)

---

## Dependencies

| Library | Use |
|---------|-----|
| jQuery 3 | DOM, legacy patterns |
| jquery-validation | Login form |
| Bootstrap 5 JS | Modals, collapse |

No React/Vue SPA framework.

---

## Finance visibility in UI

JS receives permission flags; modules also omit panels when tab not visible. Report figures may be redacted server-side for staff (`FinanceVisibility`).

---

## Assistant UI

When enabled, floating control opens `_AssistantPanel` which POSTs to `/Assistant/Chat`. Voice-related client hooks exist (see `AssistantVoiceTests`); feature gated.

---

## Related

- [API_REFERENCE.md](API_REFERENCE.md)  
- [AUTHORIZATION.md](AUTHORIZATION.md)  