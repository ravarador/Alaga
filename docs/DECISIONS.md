# Decisions

One dated line per decision Ravni has made, newest first. A later session must not reverse one
without asking. "Audit" refers to the plan audit of Dec 2, 2026 in the project's shared folder.

| Date | Decision | Why, or source |
| --- | --- | --- |
| 2026-12-22 | Build the five gaps in the plan that a comparison with seven other childcare apps and both provinces' rules turned up, one at a time: parents check in and out themselves; word from parents that a child is away, late or going home with someone else; notifications on families' phones; outing consents, plans for severe allergies and staff training records; and a calendar with closed days. They are listed in `STATUS.md` under "Gaps in the plan". School-age care, the sixth, is part of Alberta (tasks 18 and 19). Video, text messages and staff chat wait until a centre asks. | Ravni, decision card in the project thread: "Build all five". Centres will compare Alaga with apps that have most of these. No director has ranked them yet |
| 2026-12-22 | Build both live screens that the website's home page shows. The director's: every room's ratio as it is now, from the office. The families': each nap, meal and other entry of their child's day on their page the moment it is logged, which brings back "Watch today's timeline update while an educator logs entries" from the build plan (1.5), left out by the audit's re-cut (M7). The day's report still goes out at the centre's send time. | Ravni, decision card in the project thread: "Both live screens". Families see a nap or a meal at once; a parent may then read a mistake before staff correct it |
| 2026-12-22 | Build monthly invoices for Alberta centres now: tasks 12 to 17 in `STATUS.md` under "Alberta", before a pilot centre's price list and before an Alberta director has checked them, so parts may be corrected later. Card payments aren't part of it: they need Ravni's Stripe account (2.3). Ontario's fees still wait for a pilot centre's fee schedule (2.1; audit H4). This adds to the decision below, which left fees and invoices out. | Ravni, decision card in the project thread: "Build Alberta invoices". The province caps most of these fees, so one centre's price list matters less |
| 2026-12-22 | Take Alaga beyond Ontario now, Alberta first, instead of after the Ontario launch (Phase 5). Build tasks 1 to 11 of the expansion plan, listed in `STATUS.md` under "Alberta", before an Alberta director has checked the rules. Fees and invoices for Alberta, and the next province, aren't part of this. | Ravni, decision card in the project thread: "Start Alberta now". Every open Ontario task waits for Ravni or for .NET 12, and Calgary prospects are waiting |
| 2026-12-05 | Go on to Phase 2 and later phases now; the setup items (domain, staging keys, store accounts) and Gate 1 come back later. | Ravni, project thread: "continue to phase 2 onwards? then we go back to setting up later" |
| 2026-12-05 | The Android app's server endpoints live in the website (`Alaga.Web`, under `/api/app`), which already holds the tablet and classroom services, tenancy and tablet sign-in; the API project keeps only its status endpoint. This replaces the spike's "The API gets the Identity API endpoints in 1.7" (`phase-1-spike.md`, section 4). | Ravni, decision card in the project thread: "In the website (recommended)" |
| 2026-12-05 | Start Milestone 1.7's server side (app sign-in, device credentials and the other API work) on .NET 10 while this environment can't download the .NET 11 SDK; upgrade to .NET 11 (task 1) as soon as the download hosts are allowed. This relaxes ".NET 11 before Milestone 1.7" (H1) for the server side only; the MAUI app is still built on .NET 11. | Ravni, decision card in the project thread: "Allow downloads, start server now" |
| 2026-12-04 | Accept the audit's recommendations: yearly .NET upgrade slot and .NET 11 before Milestone 1.7 (H1); a design spike before 1.2 that settles offline scope, render mode per audience, app sign-in and device registration, using the audit's recommended answers (H5, H6, M1); a written ratio specification before 1.2 (H3); Phase 1 re-cut as the audit lists it (M7, M5, H3, H7); a scoped external security test before 1.8 and the privacy assessment before Gate 2 (H8); hold the CWELCC fee design until a pilot centre shares its fee schedule (H4); the 2027 regulation changes (M3); the low issues L1 to L6. | Ravni, project thread: "accept the audit's recommendations, skip blocked tasks, keep building past checklists" |
| 2026-12-04 | Skip a task that waits on Ravni and take the next one; keep building while milestone checklists and gates wait. This overrides the audit's hard Gate 0 (C1) for building: work continues without signed centres. Real children's records still need the pilot agreements of Milestone 1.8. | Same message. Claude's reading: "keep building past checklists" was said after Claude raised the cost of building without pilot feedback, so it wins over C1's "stop building" |
| 2026-12-02 | Staging runs on Ravni's own Windows server with IIS, not Azure (settles audit M6 for staging). | Ravni, decision card in the project thread |
| 2026-12-02 | Claude may merge its own pull requests, but only when CI is green. Hand checks are listed in the pull request and don't block the merge. | Ravni, project thread |
| 2026-12-02 | Track work in `docs/STATUS.md`, this file and `CLAUDE.md`. | Ravni, project thread |
| 2026-12-02 | Finish Phase 0 with the audit's Phase 0 corrections: fix the qualified-staff rule (audit H2); timed lockout instead of director unlock, plus invitations, password reset and passkey recovery (M1); an organisation switcher for people in several organisations (M9). | Ravni approved continuing Phase 0 with the audit's corrections |
| 2026-11-04 | Product name: Alaga (Tagalog for "care"). | Product plan |
| 2026-11-04 | No centre of our own: two or three outside pilot centres act as design partners. | Product plan, Nov 4 revision |
| 2026-11-01 | Stack: .NET 10, Blazor, .NET MAUI Blazor Hybrid, SQL Server (Azure SQL in production), Azure Canada Central. | Product plan |

## Audit items that need Ravni's own numbers or actions

Accepted on 2026-12-04, but only Ravni can supply them. Listed in `STATUS.md` under "Waiting on
Ravni".

- Real weekly hours, to re-baseline the dates with a 20% buffer (C2).
- Director conversations, a shadow day, an advisor and pilot centres (C1).
- A one-page financial model: price, monthly cost, runway, continue-or-stop rule per gate (H9).
- Incorporation, lawyer, agreements, insurance, then store and Stripe accounts (M8, H7).
- The domain and a verified sending domain (M1, L5).
- Production hosting: Azure as planned, or an own server like staging (M6).
