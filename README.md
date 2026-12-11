# CaseHub

A configurable, multi-tenant case management system built with **.NET 10 (LTS)**, **Blazor Server**, **EF Core 10** and **MySQL 8**.

It covers the core of CareTogether's feature set: people and households, referrals and cases, arrangements, volunteer approvals and policy-driven requirements. It stores everything in a normal relational schema rather than event-sourced blobs, so you get SQL reporting, an append-only audit trail and multiple app instances out of the box. This is a new implementation and contains no CareTogether code.

---

## Quick start

Requires the **.NET 10 SDK** (pinned in `global.json`) and Docker.

```bash
# 1. MySQL with schema + demo data
docker compose up -d

# 2. Run the app (Development mode signs you in as "Dev Admin")
cd src/CaseHub.Web
dotnet run
```

Open the URL printed by `dotnet run`. The demo seed creates one organisation ("Demo Organisation"), one location ("Sheffield"), three access roles and two example case types:

- **Family Support** (cases about a household): Referral → Assessment → Support → Review, with respite hosting and family coaching arrangements.
- **Safeguarding Investigation** (cases about a person): Triage → Investigation → Decision.

Without Docker, run `database/schema.sql` and then `database/seed.sql` against MySQL 8.0.16 or later, and update `ConnectionStrings:CaseHub`.

Run the domain tests with `dotnet test`.

---

## Features

| Area | What you get |
|---|---|
| **Tenancy** | Organisations → locations. Every record belongs to a location, and users are granted roles per location. |
| **Directory** | People, households (adults/children), primary contact, relationships (custody/consent), phones, e-mails, address history, safeguarding concerns, custom fields. |
| **Configurable case types** | Each case type defines its subject (household or person), ordered stages with SLA targets, intake/stage/close-out requirements and close reasons. All of this is set up in the UI. |
| **Cases** | Auto references (`SHF-000001`), assignment, move forward when stage requirements are met, send back with a reason, close and reopen, and full stage history. |
| **Arrangements** | Services or placements inside a case: functions with min/max people, assignment restricted to approved volunteers, set-up checks, recurring monitoring (e.g. weekly check-ins with overdue tracking) and end-of-arrangement requirements. |
| **Requirements engine** | Reusable requirement definitions with expiry, document/note evidence and exemptions. Status is computed as Missing / Met / Expiring soon / Expired / Exempt. |
| **Volunteers** | Roles for people or households. Status is computed from staged requirements (Prospective → Applied → Approved → Onboarded, or Expired when a check such as a DBS lapses), with a manual Inactive/Denied override. |
| **Notes** | Draft → approved workflow (approved notes are immutable), backdating, and a queue of notes to approve. |
| **Documents** | Upload/download with server-generated storage keys (one upload can't overwrite another), SHA-256, size/type limits and soft delete. Documents used as evidence can't be removed. |
| **Access control** | 18 permissions grouped into roles and granted per location. Every service call is checked, and tenant isolation is enforced on every load. |
| **Audit** | Every insert, update and delete is written to `audit_events` (who, when, before→after) in the same transaction. Database triggers make that table append-only. |
| **Reporting** | Dashboard (overdue stages, expiring checks, draft notes), pipeline by stage, CSV export, and SQL views (`vw_open_cases`, `vw_active_arrangements`, `vw_expiring_requirements`) for Power BI or any SQL tool. |

### CareTogether gaps this design addresses

| CareTogether issue | CaseHub |
|---|---|
| Event logs in append blobs, replayed into memory, effectively single instance | Relational MySQL with no in-memory state, so it scales horizontally |
| No ad-hoc SQL reporting | Plain tables plus reporting views |
| Arrangement could end before it started (TODO) | `CHECK` constraint plus a domain rule |
| Arrangement could be cancelled after starting (TODO) | `CHECK` constraint plus a domain rule |
| Document ids could overwrite other families' files (TODO) | Server-built storage keys with a unique index |
| Missing document disclosure logic (TODO) | Permission checked at the document's own location on every download |
| One organisation per user (TODO) | Users can hold roles in any number of locations |

---

## Solution layout

```
database/
  schema.sql        36 tables, 63 foreign keys, 35 CHECK constraints, 3 views, audit triggers
  seed.sql          demo organisation, roles, admin user, two example case types
src/
  CaseHub.Domain/          entities, enums, permissions, pure business rules (no dependencies)
    Rules/                 RequirementEvaluator, VolunteerApprovalCalculator, MonitoringSchedule, CaseRules
  CaseHub.Infrastructure/  EF Core DbContext (Pomelo MySQL), audit trail, CurrentUser, services
    Services/              Directory, Case, Arrangement, Requirement, Volunteer, Note, Document,
                           Configuration, Admin, Report
  CaseHub.Web/             Blazor Server UI, pluggable authentication, document/CSV endpoints
tests/
  CaseHub.Domain.Tests/    28 xUnit tests for the business rules
```

**Design notes**

- `database/schema.sql` is the source of truth. The EF model maps to it exactly (snake_case through `EFCore.NamingConventions`, and enums are stored as strings that match the `CHECK` constraints). If you want EF migrations instead, scaffold an initial migration from the model and keep `schema.sql` for reference.
- Services open a short-lived `DbContext` per operation through `IDbContextFactory`, which is the recommended pattern for Blazor Server.
- `cases.updated_at` is an optimistic concurrency token, so two people editing the same case get a "refresh and try again" message instead of silently overwriting each other.
- Requirement completions, notes and documents attach to any subject through `(subject_type, subject_id)`. The database can't put a foreign key on these, so `Subjects.EnsureInLocationAsync` validates them in code.
- All times are UTC. A connection interceptor sets `time_zone = '+00:00'` on every MySQL session.
- **MySQL provider:** Pomelo hasn't released an EF Core 10 build. Its latest, 9.0.0, pins EF Core 9, which has been out of support since November 2026. CaseHub therefore uses `Microting.EntityFrameworkCore.MySql`, a fork of Pomelo that tracks EF Core 10 and keeps the same namespaces and `UseMySql()` API. When Pomelo 10 ships, change the package name in `CaseHub.Infrastructure.csproj`; no code changes are needed.
- The web project follows the .NET 10 Blazor conventions: `MapStaticAssets` (fingerprinted, compressed assets), `ResourcePreloader`, a reconnection modal, and a `NotFoundPage` with status-code re-execution.

---

## Authentication (pluggable)

Set `Authentication:Mode`:

- **`Development`**: signs everyone in as the user in `Authentication:Development`. The app refuses to start in this mode outside the Development environment.
- **`Oidc`**: any OpenID Connect provider. CaseHub only needs a stable subject claim, and uses e-mail and name when they're present.

```jsonc
"Authentication": {
  "Mode": "Oidc",
  "Oidc": { "Authority": "...", "ClientId": "...", "ClientSecret": "...", "Scopes": "openid profile email" }
},
"Identity": { "SubjectClaimType": "sub", "EmailClaimType": "email", "NameClaimType": "name" }
```

| Provider | Authority | Subject claim |
|---|---|---|
| Microsoft Entra ID | `https://login.microsoftonline.com/{tenant}/v2.0` | `oid` (recommended) |
| Keycloak | `https://{host}/realms/{realm}` | `sub` |
| Auth0 / Okta | your issuer URL | `sub` |

The redirect URI is `https://{your-host}/signin-oidc`. Keep the client secret in user-secrets or Key Vault, not in `appsettings.json`.

**Adding users:** under Administration → Users, add a name and e-mail and grant a role at a location. If you leave the subject blank, the account is linked automatically by e-mail on that person's first sign-in. People who sign in without an account see an "access not set up" page showing their subject id.

---

## Before you go to production

- Create a least-privilege MySQL user and enable TLS (`SslMode=Required`).
- Replace `LocalFileStore` with Azure Blob or S3 (implement `IFileStore`), and add antivirus scanning for uploads.
- Set a retention policy for soft-deleted documents and closed cases (UK GDPR).
- Add rate limiting and Data Protection key persistence if you run more than one instance.
- Run the full build with internet access. This package was compiled against stand-ins for the EF Core / MySQL provider / OIDC APIs and tested against MySQL 8.0, but it has not yet been run end to end. See "Verification" below.
- Run `dotnet list package --outdated` and take the latest 10.0.x patches, because the versions pinned here are conservative.

## Verification done (.NET SDK 10.0.116, runtime 10.0.16)

- `schema.sql` and `seed.sql` load cleanly on MySQL 8.0.46. Six CHECK-constraint and trigger tests were run by deliberately inserting bad data, and every one was rejected.
- Every mapped entity and view was compared column by column with `information_schema`: 38 out of 38 match.
- All projects, including every Razor page, compile for `net10.0` with zero warnings against API stand-ins for the NuGet packages. NuGet wasn't reachable from the build environment, so `RequiresAspNetWebAssets=false` was set for that check; a normal build downloads the Blazor script package.
- All 28 domain rule tests pass on the .NET 10 runtime.

## Not included yet (natural next steps)

Child-location tracking for hosting arrangements, a calendar view, SMS/e-mail notifications, goals and plans, communities, bulk import, and a public REST API.
