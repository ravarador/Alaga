# Alaga privacy impact assessment (draft)

Status: **draft by Claude, Dec 6, 2026, for Ravni and a privacy lawyer to review** (audit H8, decision
2026-12-04: the assessment comes before Gate 2). This is not legal advice.

The draft describes what the code at this commit stores, where the data goes and who sees it. It
also lists the risks Claude found and what would reduce them. Each statement about the code was
checked against the repository. Statements about the law are marked **(lawyer to confirm)**,
because Claude didn't check them against the statutes. The questions for the lawyer are in
section 8.

## 1. What Alaga is and who is involved

Alaga runs licensed child care centres in Ontario. It holds children's records, families' contact
and pickup details, daily reports, photos, incidents, medications, enrollment and staff records.

| Party | Role (lawyer to confirm) |
| --- | --- |
| The child care operator (an "organisation" in Alaga: owner, regional managers, directors, educators) | Collects the information about its children, families and staff, and decides how it is used. Bound by O. Reg. 137/15 for what it must record. |
| Alaga (Ravni's business) | Stores and processes the information for the operator, under a data processing agreement still to be written (product plan: before the first pilot). |
| Families (guardians with an account) | See and add to their own children's information: messages, signatures, medication authorizations, photo likes and comments, enrollment forms. |
| Subprocessors | See section 5. |

The product plan says PIPEDA governs private-sector privacy today. It also says Bill C-36
(introduced June 15, 2026) would replace PIPEDA and set higher standards for children's
information **(lawyer to confirm both, and whether any centre is subject to MFIPPA or PHIPA)**.
This draft follows PIPEDA's ten fair information principles, as the Office of the Privacy
Commissioner lists them (priv.gc.ca, page modified May 29, 2025): accountability, identifying
purposes, consent, limiting collection, limiting use, disclosure and retention, accuracy,
safeguards, openness, individual access, and challenging compliance.

## 2. The information Alaga stores

Every table that holds an organisation's data carries the organisation's ID. SQL Server
row-level security filters and blocks rows by that ID (`RowLevelSecurity`). Each such table has a
test that another organisation can neither read nor write it (a rule in `CLAUDE.md`).

### Children

| Information | Table | Purpose | Who sees it |
| --- | --- | --- | --- |
| Name, preferred name, date of birth, start date, centre, room, profile photo | `Children` | Care, ratios, attendance | The centre's staff; the child's guardians with an account |
| Moves to another centre of the organisation: from and to which centre, the room, the first day, who planned or cancelled it and when | `ChildMoves` | Moving a child between centres (4.3) with their history | Staff of the centres the child has been at, while they see the child |
| Allergies, medical conditions, dietary needs, severity, instructions | `HealthAlerts` | Safety (s. 39 anaphylaxis policy), menus, the tablet | Staff; guardians |
| Attendance: check-in, check-out, absence, room moves, who picked up | `AttendanceEvents` | Ratios, attendance records | Staff |
| Daily report entries: meals, naps, diapers and toileting, mood, temperature, notes, supply requests, sleep checks | `ReportEntries` | Daily reports to families, sleep supervision (s. 33.1) | Staff; guardians see the sent report, but not sleep checks |
| Incidents: what happened, injury, first aid, who was told, signed PDF | `Incidents`, `IncidentPdfs` | Incident records, family signature | Staff; the child's guardians |
| Medication authorizations and doses given | `MedicationAuthorizations`, `MedicationDoses` | s. 40 written authorization and record | Staff; guardians |
| Immunization record or exemption: what was received, when, next due | `ImmunizationRecords` | s. 35 | Staff; not shown to families yet |
| Photos (pixels only: camera and location data removed when saved), captions, tags, likes, comments | Files under the photo folder; `Photos`, `PhotoTags`, `PhotoLikes`, `PhotoComments` | Sharing the day with families | Staff; a family sees a photo only if it shows their child and every child in it has consent |
| Photo consent history | `PhotoConsents` | Consent before sharing | Staff; guardians |
| Messages between a family and the centre | `MessageThreads`, `Messages` | Communication | Staff; the child's guardians |
| Enrollment forms: the child's details and health, up to four people, consents, signed PDF | `EnrollmentForms` | Enrollment (s. 72, not fully verified) | The centre's managers; the family who filled them in |

### Families and other contacts

| Information | Table | Purpose |
| --- | --- | --- |
| Full name, phone, email, relationship, guardian flag, emergency contact flag, pickup permission and note (including custody notes such as a court order), profile photo | `Contacts`, `ChildContacts` | Pickup safety, contact in an emergency |
| Email choices | `Contacts` | Which emails a family gets |
| Inquiries: child's name, date of birth, wanted start, days, parent's name, email and phone, notes, waitlist priority and reason for removal, the language of the form (English or French, 4.4) | `Inquiries` | The waitlist (s. 75.1); the language of the centre's emails to the family before they have an account |
| Offers of a place and the family's answer | `PlaceOffers` | Enrollment |
| Signatures on the parent handbook and program statement: typed name, time, account | `DocumentAcknowledgements` | The centre's record that the family had it (s. 45) |

### Staff and accounts

| Information | Table | Purpose |
| --- | --- | --- |
| Staff: full name, phone, email, kind, qualification and its reference number (for example an RECE number), start and end dates, PIN hash | `Staff` | Ratios (qualified staff), tablet sign-in |
| Tablet unlocks, including wrong PINs | `TabletUnlocks` | Security |
| Accounts: email, display name, password hash, passkeys, lockout state, roles, chosen language (English or French, 4.4) | ASP.NET Core Identity tables, `RoleAssignments` | Sign-in; the language of the app and of the emails sent to the person |
| Sign-up requests: the organisation's name, the person's name and email, the link's hash, when it was asked and used. Belong to no organisation; deleted a week after they were made | `SignUpRequests` | Public sign-up (4.1), until the emailed link is opened |
| Classroom tablets: name, secret hash, push ID | `ClassroomTablets` | Device registration, push notifications |

### The audit log

`AuditLog` records every change to an organisation's data. Each entry has who made it, when,
and the values before and after. Files are recorded as their SHA-256 hash and size, not their
content. The log is append-only: a database trigger refuses updates and deletes. Every personal
value written anywhere above is therefore also kept in the log, and is never removed. **This is
the main tension with retention and correction (section 6, risk R1).**

## 3. Where it is stored

| What | Where today (staging) | Where planned (production) |
| --- | --- | --- |
| Database | SQL Server Express on Ravni's own Windows server with IIS (decision 2026-12-02) | Not decided (audit M6): Azure SQL in Canada Central as the product plan says, or an own server |
| Photos and profile photos | Files in `C:\ProgramData\Alaga\photos` on the same server, readable only by the site's app pool account, SYSTEM and administrators (`deploy/README.md`) | Same choice as the database |
| Signed PDFs (incident reports, enrollment forms) and published documents | Inside the database | Same |
| Database backups | Nightly, on the same server, seven kept; each is restored once to prove it works (`deploy/Backup-Alaga.ps1`). Photos aren't in the backup | Product plan: backups in Canada East |
| The Android app on a classroom tablet | The day's room data, unsent check-ins and entries, and the centre's PIN hashes, encrypted with a key in the device's secure storage; Android backup is off for the app | Same |

**The staging server's physical location and who can reach it should be written here (Ravni).**
The product plan promises Canadian residency, so production hosting must keep every store and
backup in Canada.

## 4. How information is protected (what the code does)

- **Tenant isolation:** row-level security in SQL Server, on top of the app's own checks, with a test for each tenant table.
- **Roles:** each area of the app checks the person's role and centre (`AppAreas`, `ChildrenAccess`, `SetupAccess`). Educators read children but don't change them. Families see only children they are linked to as a guardian who may pick up.
- **Sign-in:** passwords with lockout after repeated failures (`SignInRules`), passkeys, password reset links that last 3 hours, and invitations that last 7 days. Classroom tablets are registered devices, and staff unlock them with a PIN (stored only as a hash), with lockout. A tablet session lasts at most 12 hours and ends at once when the tablet is revoked.
- **Links sent by email:** waitlist, offer and enrollment links carry a secret, and only its SHA-256 is stored. Photo links last 15 minutes and work only for the account they were made for.
- **Files:** PDFs are served with `Cache-Control: private, no-store`, and only to the centre's staff or the child's family. Anyone else gets "not found".
- **Push notifications:** they say only that a family wrote. No name or text goes through Google's servers.
- **Append-only records:** incidents once signed, medication authorizations and doses, attendance, photo consents, published documents, signatures and immunization records can't be changed or deleted, even in the database.

Not in place yet, from the product plan or the audit:

- per-session support access with a reason the centre can see;
- encryption at rest of the database and backups (SQL Server Express has no transparent data encryption; Azure SQL encrypts by default, **to confirm**);
- the external security test (audit H8, before Milestone 1.8);
- a breach response plan, terms of service, a privacy policy, a data processing agreement and cyber insurance (product plan: before the first pilot).

## 5. Subprocessors and data leaving Alaga

| Service | What it receives | Status |
| --- | --- | --- |
| Email provider (SMTP) | Recipients' addresses and the email text: daily reports, incident notices, messages, announcements, offers, enrollment links, photo updates. Some of these name the child and describe their day | Not chosen yet (waiting on Ravni). Where it stores mail must be listed |
| Firebase Cloud Messaging (Google) | A tablet's push ID and a notice with no name or text | Configured with a temporary service account key; the key should be revoked and replaced (Ravni) |
| Stripe | Families' payment and PAD details | Not built (Milestone 2.3) |
| GitHub | Source code only; no customer data | In use |

**Whether any of these stores data outside Canada, and whether that needs the families'
knowledge or a transfer assessment under the coming law, is for the lawyer (section 8).**

## 6. Risks and what would reduce them

| # | Risk | Likelihood and impact | What would reduce it | Owner |
| --- | --- | --- | --- | --- |
| R1 | The audit log keeps every personal value forever, even after the record it describes has been corrected. A family asking for correction or deletion can't get it fully, and retention limits can't be met. | Certain; medium | Decide a retention period for each record type with the lawyer. Then either cap the log's age with a purge process outside the app that is itself logged, or keep IDs rather than values for personal fields. This needs a decision, because the log is append-only by design | Ravni, lawyer, then Claude |
| R2 | No retention or deletion: children who leave, closed inquiries and staff who leave are kept indefinitely. Nothing in the app deletes a child. | Certain; medium | Retention rules per record type, based on the operator's obligations under O. Reg. 137/15 (the retention period wasn't checked here) and PIPEDA Principle 5. Then a scheduled archive or delete | Ravni, lawyer, then Claude |
| R3 | Health, custody and immunization information is sensitive, and children can't consent for themselves. | Certain; high impact if breached | Keep access by role as now. Add support-access logging. Consider showing families what the centre holds about their child (Principle 9) | Claude |
| R4 | Staging holds demo data only, but if real data reaches it, it sits on one server with backups on the same disk, unencrypted, and photos aren't backed up. | Low while demo-only; high if real | Keep real data off staging. Production hosting with encryption at rest and off-site backups in Canada | Ravni |
| R5 | Email carries children's information to an email provider and to inboxes outside the centre's control. | Certain; medium | Choose a provider that stores data in Canada, or say where in the privacy policy. Keep emails short and link back to the app for details. Families can already turn most emails off | Ravni |
| R6 | A shared classroom tablet: one staff member could see another's session, and the room's data is cached offline. | Medium; medium | Already: PIN per staff member, lock, 12-hour sessions, encrypted cache, revocation. Check on a real device (Waiting on Ravni) | Ravni to check |
| R7 | Photos of several children: one family's consent doesn't cover the others. | Medium; high | Already: a photo is shared only when every pictured child has consent. Face recognition is deliberately not built | — |
| R8 | The temporary Firebase key was shared in chat. | Happened; medium | Revoke it and make a new one kept only on the server (Waiting on Ravni) | Ravni |
| R9 | No breach plan, privacy policy or data processing agreement yet. | Certain; high before a pilot | Write them before Milestone 1.8 (product plan) | Ravni, lawyer |

## 7. Families' and staff's rights

- **Access (Principle 9):** families see their children's reports, photos, incidents, medications, messages, menus, documents and signed enrollment forms in the app. They don't see the audit log, sleep checks or immunization records. A request for everything held about a child has no export yet.
- **Correction (Principle 6):** the centre corrects details on the child's page. Append-only records are corrected by a new entry, and the old one stays (see R1).
- **Withdrawing consent:** photo consent can be changed at any time. A child's photos are checked against the consent that stands when a family opens them, so earlier photos stop showing in the app, but emails already sent stay sent. Email choices are the family's own.
- **Challenging compliance (Principle 10):** needs a named privacy contact for Alaga and for each operator, in the privacy policy.

## 8. Questions for the lawyer

1. Which law applies to Alaga and to its operator customers: PIPEDA, Bill C-36 if passed, MFIPPA for any municipal centre, PHIPA for health information? Is Alaga a processor (service provider) under each?
2. How long must and may each record type be kept? O. Reg. 137/15 sets retention for some records (not checked here). What about inquiries that never become a place?
3. Does an append-only audit log that keeps personal values satisfy correction and deletion duties? If not, what may it keep (R1)?
4. Are cross-border transfers involved (email provider, Firebase, GitHub-hosted CI that uses only test data)? What notice or assessment do they need under PIPEDA and Bill C-36?
5. What consents should the enrollment forms collect beyond photos and skin products (for example, email delivery of reports)? Who may consent for a child with two guardians under a custody order?
6. What must the data processing agreement with operators and the privacy policy for families say about the items above?

## 9. Keeping this up to date

Each new table that holds personal information adds a row to section 2 in the same pull request.
A new subprocessor adds a row to section 5. Risks are closed by changing their row, not by
deleting it.
