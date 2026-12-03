# Decisions

One dated line per decision Ravni has made, newest first. A later session must not reverse one
without asking. "Audit" refers to the plan audit of Dec 2, 2026 in the project's shared folder.

| Date | Decision | Why, or source |
| --- | --- | --- |
| 2026-12-02 | Staging runs on Ravni's own Windows server with IIS, not Azure (settles audit M6 for staging). | Ravni, decision card in the project thread |
| 2026-12-02 | Claude may merge its own pull requests, but only when CI is green. Hand checks are listed in the pull request and don't block the merge. | Ravni, project thread |
| 2026-12-02 | Track work in `docs/STATUS.md`, this file and `CLAUDE.md`. | Ravni, project thread |
| 2026-12-02 | Finish Phase 0 with the audit's Phase 0 corrections: fix the qualified-staff rule (audit H2); timed lockout instead of director unlock, plus invitations, password reset and passkey recovery (M1); an organisation switcher for people in several organisations (M9). | Ravni approved continuing Phase 0 with the audit's corrections |
| 2026-11-04 | Product name: Alaga (Tagalog for "care"). | Product plan |
| 2026-11-04 | No centre of our own: two or three outside pilot centres act as design partners. | Product plan, Nov 4 revision |
| 2026-11-01 | Stack: .NET 10, Blazor, .NET MAUI Blazor Hybrid, SQL Server (Azure SQL in production), Azure Canada Central. | Product plan |

## Proposed in the audit, not yet decided

These change the plan beyond Phase 0. Don't act on them until Ravni decides.

- Make Gate 0 a hard gate (audit C1).
- Re-baseline all dates from real weekly hours (C2).
- Yearly .NET upgrade slot; move to .NET 11 before Milestone 1.7 (H1).
- Offline scope, render mode and app sign-in decided in a design spike before Milestone 1.2 (H5, H6).
- Re-cut Phase 1 (M7, M5, H3, H7) and move the security test before Milestone 1.8 (H8).
- Hold the CWELCC fee design until a pilot centre shares its templates (H4).
- Hosting for production: Azure as planned, or an own server like staging (M6; staging decided 2026-12-02).
