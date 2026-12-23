# Alaga privacy impact assessment (draft)

Status: **draft by Claude, Dec 6, 2026, for Ravni and a privacy lawyer to review** (audit H8, decision
2026-12-04: the assessment comes before Gate 2). This is not legal advice. Brought up to date on
Dec 22, 2026, with what Alaga stores for Alberta centres and what milestones 3.1 to 4.5 added.

The draft describes what the code at this commit stores, where the data goes and who sees it. It
also lists the risks Claude found and what would reduce them. Each statement about the code was
checked against the repository. Statements about the law are marked **(lawyer to confirm)**,
because Claude didn't check them against the statutes. The questions for the lawyer are in
section 8.

## 1. What Alaga is and who is involved

Alaga runs licensed child care centres in Ontario and, since December 22, 2026, in Alberta. It holds
children's records, families' contact and pickup details, daily reports, photos, incidents,
medications, enrollment and staff records, and for Alberta centres the monthly claim with each
educator's wage.

| Party | Role (lawyer to confirm) |
| --- | --- |
| The child care operator (an "organisation" in Alaga: owner, regional managers, directors, educators) | Collects the information about its children, families and staff, and decides how it is used. Bound by O. Reg. 137/15 in Ontario, and by Alta. Reg. 143/2008 in Alberta, for what it must record. |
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

Alberta has its own private-sector law, the Personal Information Protection Act (PIPA). The Office of
the Privacy Commissioner says such a law applies instead of PIPEDA to what an organisation does
within the province, and that PIPEDA may apply when information crosses a provincial border
([its page](https://www.priv.gc.ca/en/privacy-topics/privacy-laws-in-canada/the-personal-information-protection-and-electronic-documents-act-pipeda/r_o_p/prov-pipeda/),
reviewed May 2020). As planned today, an Alberta centre's records would be kept in Ontario **(lawyer
to confirm which law applies to them)**. Alberta's
[guidance for organisations](https://www.alberta.ca/organization-responsibilities-for-protecting-personal-information.aspx)
also asks them to protect employees' information, to keep information only as long as is reasonable,
to name in their policies the countries where a provider outside Canada handles it, and to tell the
Commissioner of a breach with a real risk of significant harm.

## 2. The information Alaga stores

Every table that holds an organisation's data carries the organisation's ID. SQL Server
row-level security filters and blocks rows by that ID (`RowLevelSecurity`). Each such table has a
test that another organisation can neither read nor write it (a rule in `CLAUDE.md`).

### Children

| Information | Table | Purpose | Who sees it |
| --- | --- | --- | --- |
| Name, preferred name, date of birth, start date, centre, room, profile photo | `Children` | Care, ratios, attendance | The centre's staff; the child's guardians with an account |
| Moves to another centre of the organisation: from and to which centre, the room, the first day, who planned or cancelled it and when | `ChildMoves` | Moving a child between centres (4.3) with their history | Staff of the centres the child has been at, while they see the child |
| Individualized plans for a severe allergy or another medical need: what the child has, the signs, what staff do, the medication, where it is kept, until when it is good and who may carry it, medical devices, prevention, the help the child gets, and a health professional who was consulted. The parent's agreement: their name, who they are to the child, the day, and who typed in a form signed on paper. Which staff read it, and when | `IndividualPlans`, `IndividualPlanAgreements`, `IndividualPlanReadings` | Safety: what staff do in an allergic reaction or another medical emergency (O. Reg. 137/15, ss. 39 and 39.1; Alta. Reg. 143/2008, Schedule 1, s. 10(3)(b)) | Staff of the child's centre, in the office and on the tablet. A child's guardians see their own child's plan and who agreed to it, not which staff read it |
| Allergies, medical conditions, dietary needs, severity, instructions | `HealthAlerts` | Safety (s. 39 anaphylaxis policy), menus, the tablet | Staff; guardians |
| The list of allergies and food restrictions a centre puts up: the name and room of each child who has one, and what it is, printed from `HealthAlerts` and read on the wall by whoever comes into the kitchen or a room. Alaga itself keeps only when a list was put up, who said so, how many children were on it, and a code that tells whether the list has changed since | `AllergyListPostings` | The list Ontario asks for in each cooking, serving and play area (O. Reg. 137/15, s. 43(3)) | The centre's managers, on the page and in print. Staff see the same children on the tablet |
| Attendance: check-in, check-out, absence, room moves, who picked up, or that the child left for school or on their own; and which parent did it, when they checked their child in or out on their own phone at the door | `AttendanceEvents` | Ratios, attendance records | Staff. A child's guardians see today's check-in, check-out or absence, and whether the child left for school or on their own, but not the room, who picked up or which parent did it |
| What a parent allowed: that the child leaves for school, or on their own from a set time, what staff should know about it (such as the school's name), who in the family said so and how, when it ended, and who recorded each | `LeavingPermissions` | Letting a child go with nobody from the pickup list only when a parent allowed it (O. Reg. 137/15, s. 50) | Staff |
| What a family says about their child's coming days: that the child is away and why (sick, on vacation or another reason, with a note that can say more about an illness), comes late, or is picked up at another time or by someone new, with that person's name, phone number and who they are to the child; who in the family said it, how and when, who wrote it down, and when it was taken back. Also when staff called and nobody answered | `AttendanceNotices` | Knowing why a child isn't here, finding out when nobody said, and letting a child go only with someone a parent named (O. Reg. 137/15, s. 50) | Staff. The child's guardians see what stands, whoever said it, but not the notes staff add |
| Outings: where a room's children go, when, what they do, how they get there, who watches them and how to reach staff meanwhile. For each child, whether they may go: each answer with the name of the parent who signed, who they are to the child, the day, and who typed in a form signed on paper | `Outings`, `OutingRooms`, `OutingConsents` | Taking a child on an outing only when a parent agreed (Alta. Reg. 143/2008, Schedule 1, s. 4) | The centre's managers. Other staff see on the tablet whether a child may go. A child's guardians see their own child's outings, and the answer that stands with who signed it |
| The centre's calendar: closed days, early closings, days without school and events, which rooms each is about, and what families were last told of it. It names no child or parent, but it keeps the name of the staff member who wrote, changed or removed a day | `CalendarDays`, `CalendarDayRooms` | Telling families when the centre is closed, and not expecting children then. A parent handbook has to name the holidays observed (O. Reg. 137/15, s. 45(1)(a)(ii)) | The centre's managers. Other staff and guardians see the days, not who wrote them |
| Daily report entries: meals, naps, diapers and toileting, mood, temperature, notes, supply requests, sleep checks | `ReportEntries` | Daily reports to families, sleep supervision (s. 33.1) | Staff; guardians see each entry of today as soon as it is saved, and the sent reports, but not sleep checks or who made an entry |
| Incidents: what happened, injury, first aid, who was told, signed PDF | `Incidents`, `IncidentPdfs` | Incident records, family signature | Staff; the child's guardians |
| Medication authorizations and doses given | `MedicationAuthorizations`, `MedicationDoses` | s. 40 written authorization and record | Staff; guardians |
| Immunization record or exemption: what was received, when, next due | `ImmunizationRecords` | s. 35 | Staff; not shown to families yet |
| Photos (pixels only: camera and location data removed when saved), captions, tags, likes, comments | Files under the photo folder; `Photos`, `PhotoTags`, `PhotoLikes`, `PhotoComments` | Sharing the day with families | Staff; a family sees a photo only if it shows their child and every child in it has consent |
| Photo consent history | `PhotoConsents` | Consent before sharing | Staff; guardians |
| Messages between a family and the centre | `MessageThreads`, `Messages` | Communication | Staff; the child's guardians |
| What a parent raised with the centre as a concern, in their own words: about their child, the staff or the centre, so it can say more about a child's health or a person's conduct than anything else here. Who raised it, how and when, what the centre did about it, what they were told, and who wrote each down | `ParentConcerns`, `ParentConcernEntries` | Showing that the centre handles concerns as its own policy says (O. Reg. 137/15, s. 45.1) | The centre's directors, regional managers and owner; only the owner when the parent asks for it, because it is about someone who runs the centre. Not educators, and not the tablets. The parent who raised it on their own page sees it there with the answers, and not what the centre wrote down for itself; no other parent sees it |
| Enrollment forms: the child's details and health, up to four people, consents, signed PDF | `EnrollmentForms` | Enrollment (s. 72, not fully verified) | The centre's managers; the family who filled them in |
| The usual week: when the child arrives and leaves each day, twice for one who comes before and after school, from a given date | `ChildSchedules` | Planning staff (3.4); in Alberta also the hours a child is registered for | Staff |
| Observations: what a child did or said, the learning goals it shows, a photo. One can be about several children | `Observations`, `ObservationChildren` | Portfolios (3.1) | Staff; once shared, the family of each child it is about, who read the text as written |
| Serious occurrences (Ontario): what happened, what was done, each step with its note, the posted summary and the yearly analysis. The text can name children, parents or staff | `SeriousOccurrences`, `SeriousOccurrenceSteps`, `SeriousOccurrenceNotices`, `SeriousOccurrenceAnalyses` | Reporting to the ministry (s. 38) | The centre's managers |
| Incidents to report (Alberta): the kind, such as an injury or an allegation of abuse, when it happened and when the centre knew, what happened, what was done, and each step with its reference number and note, such as who was told or that the police were. The text can name children, parents or staff | `ReportableIncidents`, `ReportableIncidentSteps` | Reporting to the province's licensing staff (Alta. Reg. 143/2008, Schedule 1, s. 7) and, from March 1, 2027, telling the police and families | The centre's managers |
| Roll calls in an emergency: each person's name and room, and who accounted for them and when | `EmergencyRollCalls`, `EmergencyRollCallEntries` | Knowing that everyone is out (3.5) | The centre's staff |
| The monthly claim (Alberta): hours added by hand for a child or an educator with the reason, and each claim as it was sent, with every child's and educator's name and hours and every educator's hourly wage | `ClaimHours`, `MonthlyClaims` | The affordability grant and the wage top-up (Alberta plan, task 11) | The centre's owner and directors |
| How a child is billed (Alberta): who pays, the fee, an amount of their own or no invoice with the reason, which can say that they are in foster care or that a parent works here, and their last day. The optional services the family chose, with who agreed and when. The months and amount of their Child Care Subsidy, which tells that the family's income is under the province's limit | `ChildBillings`, `ServiceChoices`, `ChildSubsidies` | Monthly invoices (Alberta plan, task 13) | The centre's owner, directors and billing admins, who see no other part of the child's record |
| One-time charges and credits (Alberta): what for, the day, the amount, a note, and the parent who agreed to a service. Invoices as they were sent: who pays, the address it was emailed to, each child's name with what was charged for them, how to pay, and the reason when one was cancelled. A subsidy on one tells that the family's income is under the province's limit | `ChildCharges`, `Invoices`, `InvoiceLines` | Monthly invoices (Alberta plan, task 14) | The centre's owner, directors and billing admins; whoever pays gets their own by email, and finds them on their own page when they have an account, without the reason one was cancelled |
| What families paid (Alberta): who, the day, the amount, how (such as an e-transfer or a cheque), a reference and who recorded it, and so what each still owes. No bank account or card number is asked for. From these, the invoices and the children's records, the centre can download the record of fees the province asks for: each child's name and birth date, their parents' names, phone numbers and email addresses, the hours expected, and what was charged and collected each month | `FamilyPayments` | Payments recorded by hand, and the record of fees charged and collected (Alberta plan, task 15) | The centre's owner, directors and billing admins; the download only for the owner and directors. Whoever paid sees their own payments on their page, with the reference and without who recorded them |
| Notices sent: which child's report, photos, supply alert or announcement went out, when, and to how many addresses | `ReportSends`, `PhotoEmailSends`, `SupplyAlertSends`, `Announcements`, `AnnouncementRecipients` | Not sending twice; showing that it went | Staff |

An Alberta centre's **emergency records** (Alta. Reg. 143/2008, ss. 4(2), 22 and 24) have no table of
their own. Each sheet is made when someone opens it, from the child's date of birth, contacts with
their phone numbers, health alerts, immunization note and who must never be given the child. The
printed sheet leaves the building, so the centre has to keep it safe.

### Families and other contacts

| Information | Table | Purpose |
| --- | --- | --- |
| Full name, phone, email, relationship, guardian flag, emergency contact flag, pickup permission and note (including custody notes such as a court order), profile photo | `Contacts`, `ChildContacts` | Pickup safety, contact in an emergency |
| Email and notification choices | `Contacts` | Which emails and which notifications a family gets |
| The phones and browsers on which a parent turned notifications on: what kind it is, such as "iPhone", the address and keys its maker's push service gave it, and since when. Deleted when the parent turns it off or signs out there, when the push service says it is gone, and with the account | `NotificationDevices` | Notifications on families' phones (Gaps in the plan, task 4) |
| Inquiries: child's name, date of birth, wanted start, days, parent's name, email and phone, notes, waitlist priority and reason for removal, the language of the form (English or French, 4.4), and in Alberta the kind of care | `Inquiries` | The waitlist (s. 75.1); the language of the centre's emails to the family before they have an account |
| Offers of a place and the family's answer | `PlaceOffers` | Enrollment |
| Signatures on the parent handbook and program statement: typed name, time, account | `DocumentAcknowledgements` | The centre's record that the family had it (s. 45) |

### Staff and accounts

| Information | Table | Purpose |
| --- | --- | --- |
| Staff: full name, phone, email, kind, qualification and its reference number (for example an RECE number), start and end dates, PIN hash. In Alberta also the certificate level, whether they take the supervisor's place and, for someone under 18, the day they turn 18 | `Staff` | Ratios (qualified staff), tablet sign-in |
| Credentials: registration or certificate, first aid, record check and offence declaration, each with its dates, reference number and a note. No copy of the document is kept | `StaffCredentials` | What the regulation asks of each person (3.3; Alberta plan, task 7) |
| Training on the centre's policies: the day, how it was done, which policies it was about, who was there, who recorded it, and whether it was taken back | `StaffTrainings`, `StaffTrainingPeople` | Ontario asks that staff be trained on each policy from January 1, 2027 (O. Reg. 137/15, s. 58(1.1)); a centre shows who was (Gaps in the plan, task 1) |
| Which policies the centre keeps, when each last changed, what changed in a few words, and who recorded it. No copy of the policy is kept | `CentrePolicies` | To tell who was trained before a change (Gaps in the plan, task 1) |
| Shifts, clock punches, their corrections with the reason, and requests for time off with a note, which may say why | `StaffShifts`, `TimePunches`, `TimePunchCorrections`, `TimeOffRequests` | Scheduling and hours worked (3.4) |
| Hourly wage before the top-up, from a given day, and whether the person is on a salary (Alberta) | `StaffWages` | The province's monthly claim asks for it. Only the centre's owner and directors see it, on the claim |
| Alaga's own support staff, and each session one opened in a customer's centre: who, which centre, why, from when until when | `SupportStaff`, `SupportSessions` | Support access the centre can see (4.5) |
| Tablet unlocks, including wrong PINs | `TabletUnlocks` | Security |
| Accounts: email, display name, password hash, passkeys, lockout state, roles, chosen language (English or French, 4.4) | ASP.NET Core Identity tables, `RoleAssignments` | Sign-in; the language of the app and of the emails sent to the person |
| Sign-up requests: the organisation's name, the person's name and email, the link's hash, when it was asked and used. Belong to no organisation; deleted a week after they were made | `SignUpRequests` | Public sign-up (4.1), until the emailed link is opened |
| Classroom tablets: name, secret hash, push ID | `ClassroomTablets` | Device registration, push notifications |

Most tables also keep the name of the person who made the entry. In `PlannedActivities`,
`MenuPublications`, `CentreDocuments`, `SafetyDrills`, `Hazards`, `HazardSteps`, `CentreFees` and
`FeePrices` that is the only information about a person, unless someone types more into a note.

### The audit log

`AuditLog` records every change to an organisation's data. Each entry has who made it, when,
and the values before and after. Files are recorded as their SHA-256 hash and size, not their
content. The log is append-only: a database trigger refuses updates and deletes. Every personal
value written anywhere above is therefore also kept in the log, and is never removed. **This is
the main tension with retention and correction (section 6, risk R1).** An educator's wage is in the
log too; the Audit log page names the entry and leaves out the amount. A parent's concern that only
the owner may read shows on that page to the owner alone.

## 3. Where it is stored

| What | Where today (staging) | Where planned (production) |
| --- | --- | --- |
| Database | SQL Server Express on Ravni's own Windows server with IIS (decision 2026-12-02) | Not decided (audit M6): Azure SQL in Canada Central as the product plan says, or an own server |
| Photos and profile photos | Files in `C:\ProgramData\Alaga\photos` on the same server, readable only by the site's app pool account, SYSTEM and administrators (`deploy/README.md`) | Same choice as the database |
| Signed PDFs (incident reports, enrollment forms) and published documents | Inside the database | Same |
| Database backups | Nightly, on the same server, seven kept; each is restored once to prove it works (`deploy/Backup-Alaga.ps1`). Photos aren't in the backup | Product plan: backups in Canada East |
| The Android app on a classroom tablet | The day's room data, unsent check-ins and entries, and the centre's PIN hashes, encrypted with a key in the device's secure storage; Android backup is off for the app. In an Alberta centre the day's data includes the children's emergency records: date of birth, contacts with phone numbers, health needs, and who must never be given the child. The app uses its copy for at most 24 hours without a connection | Same |

**The staging server's physical location and who can reach it should be written here (Ravni).**
The product plan promises Canadian residency, so production hosting must keep every store and
backup in Canada.

## 4. How information is protected (what the code does)

- **Tenant isolation:** row-level security in SQL Server, on top of the app's own checks, with a test for each tenant table.
- **Roles:** each area of the app checks the person's role and centre (`AppAreas`, `ChildrenAccess`, `SetupAccess`). Educators read children but don't change them. Families see only children they are linked to as a guardian who may pick up.
- **Sign-in:** passwords with lockout after repeated failures (`SignInRules`), passkeys, password reset links that last 3 hours, and invitations that last 7 days. Classroom tablets are registered devices, and staff unlock them with a PIN (stored only as a hash), with lockout. A tablet session lasts at most 12 hours and ends at once when the tablet is revoked.
- **Links sent by email:** waitlist, offer and enrollment links carry a secret, and only its SHA-256 is stored. Photo links last 15 minutes and work only for the account they were made for.
- **Files:** PDFs are served with `Cache-Control: private, no-store`, and only to the centre's staff or the child's family. Anyone else gets "not found".
- **Push notifications to classroom tablets:** they say only that a family wrote. No name or text goes through Google's servers.
- **Notifications on families' phones:** each is encrypted for the one browser it goes to (RFC 8291), so the service that carries it can't read it. It can show on a locked phone, so it names the centre and the child and says what is new, but not what a message or a report says, nor an amount. What to bring for a child, and an announcement's title, are in the open. A browser gets them only for the person who turned them on there last, and none once they sign out.
- **Append-only records:** incidents once signed, medication authorizations and doses, attendance, photo consents, consents to outings and what each outing said, individualized plans with the parents' agreement and who read them, published documents, signatures and immunization records can't be changed or deleted, even in the database. Nor can an Alberta centre's incidents and their steps, wages, hours added by hand and sent claims; the last two can only be marked as taken back.
- **Support access:** Alaga's support staff see a centre's data only in a session they open with a reason, for an hour at most. The centre's owners, regional managers and directors are emailed at once and see a banner while it is open, and the audit log keeps the session and every change made in it (4.5).

Not in place yet, from the product plan or the audit:

- encryption at rest of the database and backups (SQL Server Express has no transparent data encryption; Azure SQL encrypts by default, **to confirm**);
- the external security test (audit H8, before Milestone 1.8);
- a breach response plan, terms of service, a privacy policy, a data processing agreement and cyber insurance (product plan: before the first pilot).

## 5. Subprocessors and data leaving Alaga

| Service | What it receives | Status |
| --- | --- | --- |
| Email provider (SMTP) | Recipients' addresses and the email text: daily reports, incident notices, messages, announcements, offers, enrollment links, photo updates, outings to answer, a plan to read (without what the child has) and, in Alberta, invoices. Some of these name the child and describe their day or where they will be, or say what the family pays and whether it has a subsidy | Not chosen yet (waiting on Ravni). Where it stores mail must be listed |
| Firebase Cloud Messaging (Google) | A tablet's push ID and a notice with no name or text | Configured with a temporary service account key; the key should be revoked and replaced (Ravni) |
| The push service of a parent's browser: Google's (Chrome), Apple's (Safari), Mozilla's (Firefox) or Microsoft's (Edge) | An address that stands for one browser, when a notification goes to it, how long to keep it, and the notification encrypted so that only that browser reads it | Used for each parent who turns notifications on; the parent's browser chose the service, and Alaga has no account there. Whether they count as subprocessors is for the lawyer |
| Stripe | Families' payment and PAD details | Not built (Milestone 2.3) |
| GitHub | Source code only; no customer data | In use |

**Whether any of these stores data outside Canada, and whether that needs the families'
knowledge or a transfer assessment under the coming law, is for the lawyer (section 8).**

## 6. Risks and what would reduce them

| # | Risk | Likelihood and impact | What would reduce it | Owner |
| --- | --- | --- | --- | --- |
| R1 | The audit log keeps every personal value forever, even after the record it describes has been corrected. A family asking for correction or deletion can't get it fully, and retention limits can't be met. | Certain; medium | Decide a retention period for each record type with the lawyer. Then either cap the log's age with a purge process outside the app that is itself logged, or keep IDs rather than values for personal fields. This needs a decision, because the log is append-only by design | Ravni, lawyer, then Claude |
| R2 | No retention or deletion: children who leave, closed inquiries and staff who leave are kept indefinitely. Nothing in the app deletes a child. | Certain; medium | Retention rules per record type, based on the operator's obligations under O. Reg. 137/15 (the retention period wasn't checked here) and PIPEDA Principle 5. In Alberta, attendance is kept for two years (Alta. Reg. 143/2008), and a centre on the affordability grant keeps its claim records, attendance included, for six years after the grant agreement ends ([funding guide](https://open.alberta.ca/publications/alberta-child-care-affordability-grant-funding-guide), June 2026). Then a scheduled archive or delete | Ravni, lawyer, then Claude |
| R3 | Health, custody and immunization information is sensitive, and children can't consent for themselves. | Certain; high impact if breached | Keep access by role as now. Add support-access logging. Consider showing families what the centre holds about their child (Principle 9) | Claude |
| R4 | Staging holds demo data only, but if real data reaches it, it sits on one server with backups on the same disk, unencrypted, and photos aren't backed up. | Low while demo-only; high if real | Keep real data off staging. Production hosting with encryption at rest and off-site backups in Canada | Ravni |
| R5 | Email carries children's information to an email provider and to inboxes outside the centre's control. | Certain; medium | Choose a provider that stores data in Canada, or say where in the privacy policy. Keep emails short and link back to the app for details. Families can already turn most emails off | Ravni |
| R6 | A shared classroom tablet: one staff member could see another's session, and the room's data is cached offline. | Medium; medium | Already: PIN per staff member, lock, 12-hour sessions, encrypted cache, revocation. Check on a real device (Waiting on Ravni) | Ravni to check |
| R7 | Photos of several children: one family's consent doesn't cover the others. | Medium; high | Already: a photo is shared only when every pictured child has consent. Face recognition is deliberately not built | — |
| R8 | The temporary Firebase key was shared in chat. | Happened; medium | Revoke it and make a new one kept only on the server (Waiting on Ravni) | Ravni |
| R9 | No breach plan, privacy policy or data processing agreement yet. | Certain; high before a pilot | Write them before Milestone 1.8 (product plan) | Ravni, lawyer |
| R10 | An Alberta centre's emergency records leave the building on paper, and stay on the tablet for use without a connection. A lost sheet or tablet would show families' phone numbers and custody notes. | Low; high | Already: the tablet's copy is encrypted, needs a staff PIN and is used for 24 hours at most, and a lost tablet can be revoked. The centre has to look after the printed sheets | Ravni to tell pilot centres |
| R11 | A family sees each entry of its child's day as soon as it is saved (decision 2026-12-22). An entry made for the wrong child shows to another family until somebody removes it, and a parent may read a temperature or a health note before the centre has called. | Medium; low to medium | Already: the form says so where the entry is saved, a correction or removal shows on the family's page at once, and what is new shows only while the page is open: no entry sends a notification, only the whole day's report. Ask a director whether temperatures and health notes should wait until the family was called | Ravni, with a director |

## 7. Families' and staff's rights

- **Access (Principle 9):** families see their children's day while it happens, reports, photos, incidents, medications, messages, menus, documents and signed enrollment forms in the app. They don't see the audit log, sleep checks or immunization records. A request for everything held about a child has no export yet.
- **Correction (Principle 6):** the centre corrects details on the child's page. Append-only records are corrected by a new entry, and the old one stays (see R1).
- **Withdrawing consent:** photo consent can be changed at any time, and consent to an outing until the children leave. A child's photos are checked against the consent that stands when a family opens them, so earlier photos stop showing in the app, but emails already sent stay sent. Email and notification choices are the family's own.
- **Challenging compliance (Principle 10):** needs a named privacy contact for Alaga and for each operator, in the privacy policy.

## 8. Questions for the lawyer

1. Which law applies to Alaga and to its operator customers: PIPEDA, Bill C-36 if passed, MFIPPA for any municipal centre, PHIPA for health information? Is Alaga a processor (service provider) under each?
2. How long must and may each record type be kept? O. Reg. 137/15 sets retention for some records (not checked here). What about inquiries that never become a place?
3. Does an append-only audit log that keeps personal values satisfy correction and deletion duties? If not, what may it keep (R1)?
4. Are cross-border transfers involved (email provider, Firebase, GitHub-hosted CI that uses only test data)? What notice or assessment do they need under PIPEDA and Bill C-36?
5. What consents should the enrollment forms collect beyond photos and skin products (for example, email delivery of reports)? Who may consent for a child with two guardians under a custody order?
6. What must the data processing agreement with operators and the privacy policy for families say about the items above?
7. For an Alberta centre whose records are kept in Ontario: does Alberta's PIPA apply, PIPEDA, or both, to the centre and to Alaga? Does it cover educators' wages and record checks? What must the centre's privacy policy say about tablet notifications that pass through Google?

## 9. Keeping this up to date

Each new table that holds personal information adds a row to section 2 in the same pull request;
`PrivacyAssessmentTests` fails when a table is neither named here nor listed there as holding none.
A new subprocessor adds a row to section 5. Risks are closed by changing their row, not by
deleting it.
