# Status

The single source of truth for what is built. Update it in the same pull request as the work.
States: **Merged** (on main), **In progress**, **Next** (the one to take), **Not started**.
Milestone checklists are in the build plan; each milestone is done when its checklist passes.

Last updated: 2026-12-04

## Phase 0 · Foundations

### 0.1 Skeleton that runs

| Task | State | Pull request |
| --- | --- | --- |
| Solution scaffold: Aspire host, API, web, shared, mobile, tests | Merged | #1 |
| SQL Server database, migrations, status page | Merged | #1 |
| Public website served from the web app | Merged | #2, #3 |

### 0.2 Sign-in and roles

| Task | State | Pull request |
| --- | --- | --- |
| 1. Account, organisation, centre and role tables | Merged | #4 |
| Tracking files: this file, `DECISIONS.md`, `CLAUDE.md` | Merged | #6 |
| 2. Test logins: demo organisation and one login per role | Merged | #6 |
| 3. Sign-in and sign-out with a password; app pages need sign-in | Merged | #6 |
| 4. Signed-in user's organisation drives the tenant scope and the audit log's "who"; a second demo organisation | Merged | #7 |
| 5. Menu that changes by role; pages refuse roles that may not see them | Merged | #8 |
| 6. Timed lockout after five wrong passwords (decision 2026-12-02) | Merged | #9 |
| 7a. Password reset, with a development outbox instead of real email | Merged | #10 |
| 7b. Invitations: an owner or director invites staff and parents; accepting confirms the email and sets a password | Merged | #11 |
| 8. Passkeys: add one, sign in with it, recover with a password or reset | Merged | #12 |
| 9. Organisation switcher for people in more than one organisation | Merged | #13 |

### 0.3 Organisations, centres and rooms

| Task | State | Pull request |
| --- | --- | --- |
| 1. Rooms and Ontario ratio rules | Merged | #5 |
| 2. Tenant isolation: query filters and row-level security | Merged | #5 |
| 3. Audit log, append-only | Merged | #5 |
| 4. Fix the qualified-staff rule: a share of all staff, not a ratio (audit H2) | Merged | #14 |
| 5. Setup screens: organisation, centres, rooms, with ratio and capacity warnings | Merged | #15 |
| 6. Audit log screen: who changed what, and when | Merged | #16 |

### 0.4 Staging site on Ravni's Windows server

Changed from Azure to Ravni's own Windows server with IIS (decision 2026-12-02). Setup and the
deploy steps are in `deploy/README.md`. The milestone checklist's "Your visit shows in
Application Insights" becomes "Your visit shows in the server's IIS log".

| Task | State | Pull request |
| --- | --- | --- |
| 1. Deploy on each green `main`: publish for Windows, then a runner on the server takes the sites offline, migrates, copies and checks the status pages | Merged | #17 |
| 2. Public HTTPS address for the website, so phones and passkeys work | Not started. Needs from Ravni: the domain, and how the server is reached from the internet | |
| 3. Nightly database backup, and a restore to a copy to prove it works | Merged | #19 |

## Phase 1 · Paperless centre, as re-cut by the audit (decision 2026-12-04)

Each milestone's checklist is in the build plan; the audit's changes are added to it. A
milestone's tasks are split into rows when it starts.

### Before 1.2

| Task | State | Pull request |
| --- | --- | --- |
| 1. Design spike: offline scope (check-in, daily report entries and sleep checks, queued until the connection returns), render mode per audience (family site as server-rendered forms, office screens interactive, educators on the hybrid app early), app sign-in and tablet registration. One screen tried on a throttled connection. Written to `docs/design/phase-1-spike.md` (H5, H6, M1) | Merged | #20 |
| 2. Ratio specification from the licensing manual and O. Reg. 137/15: rest-period and reduced ratios, who counts, minimum adults, mixed-age limits, family age groups (H3). Written to `docs/design/ratio-spec.md`. The advisor's review is in "Waiting on Ravni" | Merged | #21 |

### Milestones

| Milestone | State | Pull request |
| --- | --- | --- |
| 1.1 Children and families, plus a thin parent view, email delivery through an interface (development outbox until a provider exists), photo storage with profile photos, and a minimal staff record with a qualified flag (M7, H3). Tasks below | Merged; checklist waiting on Ravni | #22 to #28 |
| 1.2 Check-in, check-out and live ratios, plus staff room sign-in, built to the spike's design and the ratio specification (H3, H5). Tasks below | Merged; checklist waiting on Ravni | #29 to #36 |
| 1.3 Daily reports. Tasks below | Merged; checklist waiting on Ravni | #37 to #42 |
| 1.4 Photos and consent; photos only, no video (M5). Tasks below | Merged; checklist waiting on Ravni | #43 to #47 |
| 1.5 Family web app, reduced to messaging and announcements (M7). Tasks below | Merged; checklist waiting on Ravni | #48 to #52 |
| 1.6 Safety records, with PDF generation for signed incident reports (M7). Tasks below | In progress | |
| 1.7 Android app with offline mode and a TestFlight build, four to five weeks, starting on .NET 11 (H1, H5, H7). Store accounts are in "Waiting on Ravni" | Not started | |
| 1.8 Pilot preparation, with a scoped external security test first (H8). Needs from Ravni: the pilot agreement, a security tester, production hosting | Not started. Needs from Ravni | |

### 1.1 Children and families

| Task | State | Pull request |
| --- | --- | --- |
| 1. Children, contacts (guardians, emergency contacts, pickup people) and health alerts: tables, tenant isolation, audit | Merged | #22 |
| 2. Children screens: list by room with allergy badges and pickup flags, a child's page, add and edit a child, contacts and alerts; demo children | Merged | #23 |
| 3. Spreadsheet import: 40 children land in the right rooms | Merged | #24 |
| 4. Staff records with a qualified flag | Merged | #25 |
| 5. Profile photos in private storage with short-lived links | Merged | #26 |
| 6. Thin parent view: a parent's login sees only their own children (server-rendered) | Merged | #27 |
| 7. Email through a configurable SMTP sender, the development outbox in development. Real delivery needs from Ravni: an email provider and a verified sending domain | Merged | #28 |

### 1.2 Check-in, check-out and live ratios

Built to `docs/design/phase-1-spike.md` and `docs/design/ratio-spec.md`. The spec's values from
Schedules 1 and 4 stay UNVERIFIED until the advisor's review ("Waiting on Ravni"); building goes
on meanwhile (decision 2026-12-04).

| Task | State | Pull request |
| --- | --- | --- |
| 1. Centre opening hours and time zone, and room rest periods (the reduced-ratio windows' inputs, R5) | Merged | #29 |
| 2. The ratio guard: a plain library for R1 to R10 with the spec's 18 examples as unit tests; reduced ratios and minimum adults as rule-pack data | Merged | #30 |
| 3. Attendance events: child check-in, check-out, absence and room move, and staff signing in to a room, each an event with an id made on the device so sending twice is safe; tenant isolation; audit | Merged | #31 |
| 4. Classroom tablets: a director registers a tablet for a centre; staff PINs of 4 to 6 digits that work only on registered tablets, with lockout; revoking a tablet; all audited | Merged | #32 |
| 5. The tablet room screen in `Alaga.Shared` behind `IClassroomStore`: individual and group check-in, marking several children absent, moving a child to another room, the live ratio state, "Saving…" and "Not saved yet" | Merged | #33 |
| 6. Live updates: a check-in on one device shows on another within seconds | Merged | #34 |
| 7. Check-out: the pickup list with photos; a restricted guardian is blocked with an alert | Merged | #35 |
| 8. A demo clock and demo data for walking through the 1.2 checklist | Merged | #36 |

The audit also asks to reorder 1.3 to 1.6 by what directors rank as most painful (M2). Until
Ravni has those conversations, the order above stands.

### 1.3 Daily reports

Entries follow the same event rules as attendance (docs/design/phase-1-spike.md, sections 2 and 6):
an id made on the device, never edited, a correction is a new entry.

| Task | State | Pull request |
| --- | --- | --- |
| 1. Report entries: food, fluids, naps, diapers and toileting, mood, activities, health and temperature, notes and supply alerts, each an entry with an id made on the device; a correction replaces an entry; a child's report opens at check-in; tenant isolation; audit | Merged | #37 |
| 2. The report on the tablet room screen in `Alaga.Shared`: a child's report, adding entries, bulk entries for selected children (a nap for five at once), and changing an entry (one child's wake time) | Merged | #38 |
| 3. Menus: a director enters or uploads a week's menu for a centre; the meals pre-fill and the educator picks only how much was eaten | Merged | #39 |
| 4. Sending: a centre's send time (local time and time zone), a scheduled send that follows the demo clock, a one-tap send; the parent sees the report on their page and gets it by email | Merged | #40 |
| 5. Supply alerts reach the parent right away: sent by email as soon as the tablet saves one, and shown at the top of the child's page for 7 days; a correction goes as a change | Merged | #41 |
| 6. Demo data for walking through the 1.3 checklist: a sample week's menu to upload (`sample-menu-week.csv`), and a browser test of the whole checklist with the demo data alone | Merged | #42 |

### 1.4 Photos and consent

Photos only, no video (audit M5). The product plan's rule: a consent level per child, and a group
photo reaches only the families of the children in it, and never if a pictured child lacks
consent. Photos upload when online (docs/design/phase-1-spike.md, section 3).

| Task | State | Pull request |
| --- | --- | --- |
| 1. Photo consent per child: given or declined, who gave it and when, kept as a history; a director records it on the child's page; children without consent are marked "No photos" on the children list and the tablet; the parent sees it on their page; tenant isolation; audit | Merged | #43 |
| 2. Photos from the tablet: take or choose a photo in a room and tag the children in it; stored privately with camera and location data removed; the photo shows in each tagged child's report; tagging a child without consent warns, and the photo is then never shared | Merged | #44 |
| 3. The parent's photos: a family sees a photo only when it includes their child and every child in it has consent, on the child's page and in the sent report; each link lasts 15 minutes and works only for the person it was made for | Merged | #45 |
| 4. Likes and comments: a guardian likes or comments on a photo of their child; the centre's staff see them; other families don't (Claude's reading of "parents can like and comment" for group photos; listed for Ravni) | Merged | #46 |
| 5. Demo data for walking through the 1.4 checklist: photo consent answers for the demo children (Leo's family declined, Kai's not asked, the rest agreed), and a browser test of the whole checklist with the demo data alone | Merged | #47 |

### 1.5 Family web app: messaging and announcements

Re-cut by the audit (M7): the parent view, email delivery and photos moved earlier, and 1.5 is
messaging and announcements. The family site stays server-rendered pages with forms (H6), and
messaging and announcements need a connection (docs/design/phase-1-spike.md, section 3). The
build plan's checklist item "Watch today's timeline update while an educator logs entries" is
left out under the audit's re-cut; it is listed for Ravni.

| Task | State | Pull request |
| --- | --- | --- |
| 1. Messages between a family and the centre: one conversation per child; a guardian writes from the child's page; staff read and reply on the tablet (each child's unread messages are marked, and new ones show live) and directors from the child's page in the office; both sides see one conversation; a guardian gets an email when the centre replies; tenant isolation; audit | Merged | #48 |
| 2. Announcements: a director writes one to the whole centre or to a room, and sends it now or at a local time in the centre's time zone, which follows the demo clock; families of the children in it see it on their page and get it by email | Merged | #50 |
| 3. Email settings: a guardian turns email off or on for daily reports, messages, announcements and photo updates (an email when new photos of their child are shared, at most one an hour: Claude's reading of "photo updates", listed for Ravni); supply alerts always go | Merged | #51 |
| 4. Add to the home screen: the family pages as an installable web app (a manifest, icons and a start page at My children) | Merged | #52 |
| 5. Demo data for walking through the 1.5 checklist, and a browser test of the whole checklist with the demo data alone. The demo data already had what the checklist needs (the demo parent with an email address, Maya's photo consent, the tablet staff's PINs), so no rows were added | Merged | #52 |

### 1.6 Safety records

Incident reports that the family signs, with a PDF of the signed report (audit M7 adds the PDF
generation); sleep checks; and medication authorizations with a dose log. Serious occurrences
(O. Reg. 137/15, s. 38) are Milestone 3.5. Incidents, signatures and medication need a connection;
sleep checks follow the report entries' event rules, so they can work offline in 1.7
(docs/design/phase-1-spike.md, section 3).

| Task | State | Pull request |
| --- | --- | --- |
| 1. Incident reports: an educator logs one for a child on the tablet (when and where, what happened, any injury, the first aid given, who was told); it shows on the child's office page, where a director can correct it until the family signs; tenant isolation; audit | Merged | #53 |
| 2. The family reviews and signs: a guardian is told by email (s. 37(2)), reads the incident on the child's page and signs it on their phone; a PDF of the signed report is made and kept in the child's file (audit M7); the office shows who signed and when, with the PDF | Merged | #53 |
| 3. Sleep checks: the centre's sleep-check interval from its sleep policy (s. 33.1); while a child the rule covers is asleep, the tablet prompts a check at that interval; the educator records each check, with an infant's sleep position; a late check stands out; the same event rules as report entries | Merged | #53 |
| 4. Medication authorizations: a guardian authorizes a medication on the child's page, with the amounts and times to give it (s. 40(1)(d)) and the dates it covers; the director sees it on the child's page and can end it; tenant isolation; audit | Merged | #53 |
| 5. Medication doses: an educator logs each dose on the tablet against an active authorization; with none, logging is blocked; each dose shows on the family's page | Not started | |
| 6. Demo data for walking through the 1.6 checklist, and a browser test of the whole checklist with the demo data alone | Not started | |

## Phases 2 to 5

Not started. The audit's changes to them (H4, M3, M4, H1, H8) are recorded in `DECISIONS.md` and
are applied when each phase starts.

## Waiting on Ravni

Hand checks Claude can't do here. They don't block merging.

| What to check | From |
| --- | --- |
| Milestone 1.3 checklist, with the demo data alone, on staging after the deploy (or your PC). Sample file: `sample-menu-week.csv` (in the project's shared folder, `milestone-1.3`, and in `tests/Alaga.Tests/TestData`). As `director@demo.alaga.test`, on your PC open `/app/demo-clock` and set a weekday at 12:00 PM. (1) Open Menus, "Choose the file" with the sample file: "filled in 15 meals"; "Save the menu". (2) On a registered tablet unlocked as Liam (PIN 1357), in Busy Bees, "Sign in to Busy Bees" and check in Maya, Leo, Aria, Olivia and Kai. Select all 5, "Add to the report of selected", choose Nap, "Fell asleep" 11:45, "Save for 5 children". (3) Open Maya's report and "Add an entry": Lunch is chosen and the food is that day's lunch from the menu; pick how much she ate and save. (4) Add a Supply alert, Diapers, note "Running low": on your phone as `parent@demo.alaga.test`, Maya's page shows it under "Supply alerts" within a minute (by email too once real email is set up). (5) Move the demo clock to 2:00 PM; in Maya's report "Change the nap at 11:45 AM", Woke 1:30 PM, "Save the change": her nap shows 11:45 AM to 1:30 PM, and the others are still asleep. (6) Open Daily reports, set the send time to 5:30 PM and save; move the demo clock to 5:45 PM. Within a minute the parent's page lists that day under "Daily reports", with the nap, the lunch and the alert. Then "Send only by hand" and "Back to the real time". Untested here: a real tablet, real email, staging behind IIS | #42 |
| Milestone 1.4 checklist, with the demo data alone, on staging after the deploy (or your PC and phone). In the demo data Leo Okafor's family declined photos, Kai Nakamura's hasn't been asked, and every other family agreed. As `director@demo.alaga.test`, register a tablet and unlock it as Liam (PIN 1357); in Busy Bees, "Sign in to Busy Bees" and check in Maya Santos, Aria Chen, Olivia Martin and Leo Okafor. Leo and Kai show "📷✕ No photos". (1) Select Maya, Aria and Olivia, "Add a photo of selected", take a photo with the tablet's camera, add a caption, "Save the photo": it shows upright in each of the three reports. (2) Select Maya and Leo and take another: the form warns that Leo has no photo consent, and Maya's report marks it "Not shared". (3) On your phone as `parent@demo.alaga.test`, Maya's page shows the first photo under Photos but not the second. Press "♡ Like" and send a comment: on the tablet, Aria's report shows them under the photo as "Demo Parent (Maya Santos's family)". (4) Copy the photo's address from your phone into a browser where the director is signed in: "not found". Wait 15 minutes and open it on your phone: "not found"; reloading Maya's page shows the photo again. Also save a photo from the report on your PC and check it has no camera, date or location data. Untested here: a real tablet camera, a phone's screen, upload time over the centre's Wi-Fi, iPad HEIC photos (refused, as for profile photos), staging behind IIS | #47 |
| Incident reports (1.6, task 1), on staging or your PC and a tablet: on a tablet unlocked as Liam (PIN 1357), open Little Explorers, check Zara Ahmed in and press "Incident". The form starts at the time now and "Little Explorers"; write what happened and an injury, and "Save the incident report": it asks for the first aid given. Add it and save. As `educator@demo.alaga.test`, Zara's page shows the report under "Incident reports", with no way to correct it. As `director@demo.alaga.test`, "Correct this report", change where it happened and save; Audit log shows "Incident report logged" and "Incident report corrected" with the place before and after. Also decide: (a) a report can be logged only for a child checked in on that day; (b) "Who at the centre was told" is optional; (c) a director corrects a report in place, and the audit log keeps what it said before (the child's page shows only the latest). Untested here: a real tablet, typing on it | #53 |
| Signing incident reports (1.6, task 2), on staging or your PC and phone: on a tablet unlocked as Liam (PIN 1357), in Busy Bees, check Maya Santos in and log an incident for her with an injury and first aid. Once real email is set up, `parent@demo.alaga.test`'s inbox has "Incident report for Maya: please read and sign", with a link. On your phone as that parent, Maya's page lists the report under "Incident reports" as "Please read and sign"; open it, tick "I have read this incident report", type your name and "Sign the report". "Download the signed report (PDF)" and open it on the phone: check it reads well and prints on Letter paper. As `director@demo.alaga.test`, Maya's office page shows "Signed by …" with "Signed report (PDF)", and "Correct this report" is gone; Audit log shows "Incident report sent to the family", "Incident report signed by the family" and "Signed incident report kept as a PDF". Also decide: (a) the incident email goes to every guardian who may pick the child up, even one who turned all family emails off; (b) any one of those guardians signs for the family, and the first signature stands; (c) a typed name and a tick box are the signature (no drawn signature); (d) once signed, a report can't be corrected by anyone, even in the database: a mistake found later would be a new report. Untested here: real email delivery, a real phone's PDF viewer, printing | #53 |
| Sleep checks (1.6, task 3), on staging or your PC and a tablet: as `director@demo.alaga.test`, open Rooms, "Change Tiny Steps" and set "Check each sleeping child every" to your sleep policy's interval for infants (for example 15), and the other rooms to theirs; the Rooms list shows "Every 15 minutes". On a tablet unlocked as Liam (PIN 1357), in Tiny Steps, check Isla Campbell in, select her, "Add to the report of selected", Nap, "Fell asleep" 20 minutes ago, and save. Her row says "Sleep check late: was due at …" in red; press "Sleep check", choose "On their back": the row says "Sleep check due at …" 15 minutes on. Leave the tablet alone past that time: the row turns late by itself within 15 seconds. Isla's report shows "Sleep check: on their back.", and a check made late says so; the parent's page and the daily report email don't show sleep checks. Also decide: (a) sleep checks are the centre's supervision record and aren't shown or sent to families; (b) the tablet asks for the position only in infant rooms (other rooms record a check with one tap); (c) the interval is set per room (5 to 120 minutes, or none), not per age group or per child; (d) O. Reg. 137/15, s. 33.1 (read on e-Laws on Dec 5, 2026) requires checks of each sleeping child in infant and toddler groups, as often as the centre's sleep policy says, and sets no interval: the Rooms page says so, but doesn't stop an infant or toddler room being saved without one. Untested here: a real tablet, a nap across a change of the room's interval | #53 |
| Medication authorizations (1.6, task 4), on staging or your PC and phone: on your phone as `parent@demo.alaga.test`, open Maya's page, "Authorize a medication, or see past ones", and fill in a medication, "5 mL", two times, today to next week, and an instruction; tick "I authorize …", type your name and "Authorize". It shows as "Current" on that page and under "Medication" on Maya's page. As `director@demo.alaga.test`, Maya's office page shows it under "Medication authorizations" with who authorized it; as `educator@demo.alaga.test` there is no way to end it. As the director, "End this authorization", "Yes, end it": it shows "Ended" there and on the parent's page, and the Audit log has "Medication authorized" and "Medication authorization ended". Also decide: (a) a guardian who may pick the child up authorizes on their own phone, with a typed name and a tick box, as for incident reports; the centre's staff can't enter one for the family (for example from a paper form); (b) an authorization needs set times of day (s. 40(1)(d) asks for a schedule of times and amounts), so there is no "as needed", for example for a fever; (c) one amount for all the times; (d) to change the amount, times or dates the family authorizes again, and nothing about an authorization can be changed, even in the database; (e) only a director ends one: a guardian asks the director; (f) sunscreen, diaper cream and the other items of s. 40(3) also need written authorization (s. 40(4)) and aren't covered yet. Untested here: a real phone's date and time pickers | #53 |
| A photo right after a check-in, on a real tablet: check a child in, then at once select them and "Add a photo of selected". It should save, not say "None of the selected children is checked in today". The 1.5 checklist test hit that now and then in the full suite (not alone), and now waits for the check-in to show as saved first; the cause in the tablet wasn't found | #53 |
| Milestone 1.5 checklist, with the demo data alone, on staging after the deploy (on your PC and phone). (1) On your phone, open the sign-in page and add it to the home screen (Safari's Share, then "Add to Home Screen"; or Chrome's menu, then "Install app"). Open it from there and sign in as `parent@demo.alaga.test`: My children. (2) On your PC, as `director@demo.alaga.test`, open Announcements, write one, choose "At a set time" (tomorrow 8:00 AM is offered) and schedule it. Open `/app/demo-clock` and set tomorrow at 7:59 AM: My children on your phone doesn't show it. Set 8:01 AM: within a minute it does. (3) On your phone, open Maya, then "Messages with Sunrise Main Street about Maya", and send one. On a tablet unlocked as Liam (PIN 1357), in Busy Bees, Maya's "✉" shows it; open it and reply. Your phone shows both in one conversation. (4) On your phone, open "Email settings" from My children and untick "New photos of my child". On the tablet, check Maya in and take a photo of her. Move the demo clock 15 minutes on: the photo is on Maya's page, Audit log shows "Photo update for the family: Maya Santos" with "Not emailed", and no photo email arrives. Tick it again, then "Back to the real time". Left out under the audit's re-cut: "Watch today's timeline update while an educator logs entries" (see the decision row below). Untested here: a real phone's home screen, real email, a real tablet | #52 |
| Messages (1.5, task 1), on staging or your PC and phone: as `parent@demo.alaga.test`, open Maya's page, "Messages with Sunrise Main Street about Maya" and send one. On a tablet unlocked as Liam (PIN 1357), open Busy Bees: Maya's "✉" shows "1" within seconds; open it, the count goes, and send a reply. Your phone shows the reply after a reload, and once real email is set up the parent's inbox has "New message from Sunrise Main Street about Maya". Maya's office page shows the same conversation under "Messages with the family". Untested here: real email delivery, typing on a real tablet and phone | #48 |
| Decide about the family pages in 1.5: (a) the build plan's checklist item "Watch today's timeline update while an educator logs entries" is left out under the audit's re-cut (M7), so parents see the day when the report is sent in the evening; say if you want a live timeline back. (b) "Photo updates" in task 3 is read as an email when new photos of the child are shared, at most one an hour; say if you meant something else | #48 |
| Announcements (1.5, task 2), on staging or your PC and phone: as `director@demo.alaga.test`, open Announcements, write "Picture day", choose "At a set time" (tomorrow 8:00 AM is offered) and "Schedule the announcement". Open `/app/demo-clock` and set tomorrow at 7:59 AM: on your phone, `parent@demo.alaga.test`'s My children shows no announcement. Set 8:01 AM: within a minute it shows under "Announcements", and once real email is set up it is in the parent's inbox. Then send one "now" to Tiny Steps only: Maya's family (Busy Bees) doesn't get it. Then "Back to the real time". Untested here: real email delivery, a phone's screen | #50 |
| Email settings (1.5, task 3), on staging or your PC and phone: as `parent@demo.alaga.test`, open My children, then "Email settings" at the bottom: your address and four choices, all on. Untick "New photos of my child" and "Save the settings". On a tablet unlocked as Liam (PIN 1357), in Busy Bees, check Maya in and take a photo of her. Open `/app/demo-clock` and move it 10 minutes on: Audit log shows "Photo update for the family: Maya Santos" with "Not emailed", and no photo email arrives. Tick it again, take another photo, and move the clock past an hour after that entry: within a minute "A new photo of Maya" arrives (in the outbox at `/dev/outbox` on your PC, or your inbox once real email is set up). Then "Back to the real time". Also say whether the photo email's wording and pace (it waits 5 minutes after a photo, so a burst goes in one email, then at most one an hour) suit families. Untested here: real email delivery, a phone's screen | #51 |
| Add to the home screen (1.5, task 4), on staging (it needs HTTPS with a real certificate) on an iPhone and an Android phone: open the sign-in page. On iPhone, Safari's Share, then "Add to Home Screen"; on Android, Chrome's menu, then "Add to Home screen" or "Install app". The icon is a white "A" on the app's teal, named Alaga. Open it from the home screen: it opens without the browser's address bar, at sign-in; sign in as `parent@demo.alaga.test` and it shows My children. Close it and open it again: My children, still signed in. The icon is a placeholder until there is a logo: send one if you have it (`tools/make-app-icons.py` draws the sizes). Untested here: a real phone's install and its home screen | #52 |
| Decide about photos: (a) is "no answer means no photos" right, and should parents record their own answer from their page (#43); (b) the child's page lists 30 days of photos, older ones are in each day's report (#45); (c) a day's report is sent only when it has an entry, so a day with photos alone isn't sent (#45); (d) Claude read "parents can like and comment" as each family seeing only their own family's likes and comments on a group photo, with staff seeing all; a parent can't yet edit or delete a comment, staff can't hide one or reply, and staff see them only in the tablet's report (#46) | #43 to #46 |
| Supply alerts on staging, after the real-email check (#28) and the `Alaga:PublicBaseUrl` setting (#40): with your own email on Maya Santos's guardian, add a "Diapers" supply alert for Maya on the tablet. Within a minute the email "Supply alert for Maya" arrives, with a link to Maya's page, where "Supply alerts" shows it at the top. Then change the alert to "Wipes" on the tablet: a second email, "Changed supply alert for Maya". Untested here: real delivery, and the send under IIS (the app pool must stay running) | #41 |
| Daily reports on staging, after the real-email check (#28): put `"Alaga": { "PublicBaseUrl": "https://<your staging address>" }` in the website's `appsettings.Staging.json` (`deploy/README.md` step 6b). Give `parent@demo.alaga.test` your own email address as Maya Santos's guardian. As `director@demo.alaga.test`, add a few report entries for Maya on the tablet, then open Daily reports, set the send time to 5:30 PM and move the demo clock to 5:31 PM today: within a minute Maya's row shows "Sent … scheduled", and the email arrives with her day and a link that opens her report after sign-in. Then "Send again" for Maya: a second email. Untested here: real delivery, the link against the real address, the background send under IIS (the app pool must stay running for the scheduled send; check that it sends when nobody has the site open) | #40 |
| Real email: choose an email provider that offers SMTP and verify a sending domain with it (SPF and DKIM records), then put its settings in the website's `appsettings.Staging.json` as in `deploy/README.md` step 6b. On staging, use "Forgot your password?" for your own test login: the email arrives, from your sending address, with a working link. Invite someone from People and check the same. Untested here: any real provider, TLS against a real server, and delivery to real inboxes | #28 |
| Milestone 1.2 checklist, with the demo data alone, on staging after the deploy (or your PC). Demo PINs: Grace Mensah 2580, Liam Fraser 1357, Amara Osei 2468, Jordan Lee 3690, Sam Rivera 1470. As `director@demo.alaga.test`, register a tablet on Tablets and unlock it as Liam. (1) Between 8:30 AM and 5:00 PM (outside the reduced-ratio windows), in Busy Bees, sign Liam in and check in 5 toddlers: no warning; the 6th shows "Over ratio". (2) Open Busy Bees on a second device: a check-in on one shows on the other within seconds. (3) With Maya Santos checked in, press "Check out": her pickup list, with the photo of any guardian you gave one on her page; Daniel Santos is blocked with the red alert. (4) On your PC, open "Change it" on the yellow banner, or `/app/demo-clock`: set tomorrow at 7:15 AM. The banner shows the moved time on every page and on the tablet. In Busy Bees with Liam alone, 8 toddlers are within "Reduced toddler ratio 1:8 until 8:30 AM" and the 9th is over; in Tiny Steps, Amara alone with 4 infants is over, with "An infant group never runs at a reduced ratio". (5) Select 5 children and "Mark selected absent". (6) Move a child to another room: both rooms' counts change. Then "Back to the real time". Also check the demo clock stays put after the website's app pool recycles in IIS. Untested here: IIS restarts, a real tablet | #36 |
| Check-out on a real tablet: as `director@demo.alaga.test`, open Maya Santos and add a real photo for a guardian who may pick her up. On the tablet, unlock, sign in to Busy Bees, check Maya in, then "Check out". The pickup list shows each person's photo, name, relationship and phone; Daniel Santos is marked "May not pick up". Press "Daniel Santos is here": the red alert says not to release Maya and to tell the director, and there is no release button for him. Then "Release to" the guardian: her row says "Gone home", and Audit log shows "Released to:" with the guardian's name. Also say whether the photos are big enough to recognise someone at the door. Untested here: a real tablet, real photos at arm's length | #35 |
| Live updates on two real devices: register two tablets at Sunrise Main Street (or a tablet and a phone) and unlock both. Open Busy Bees on both. Check a child in on one: within a few seconds the other shows them without a tap. Then on one tablet turn Wi-Fi off for a minute: the notice says "No connection to the server" and, if an entry was still showing "Saving…", names it; turn Wi-Fi on and the notice goes away. Untested here: real Wi-Fi drops (the browser here can't cut the connection on cue, so the notice was tested by raising Blazor's own event) and the staging server behind IIS | #34 |
| The room screen on a real tablet: as `director@demo.alaga.test`, register a tablet and set a PIN as in the #32 check, then on the tablet unlock and sign yourself in to a toddler room. Check in 5 toddlers: no warning, and "At the limit" shows. Check in a 6th: the red "Over ratio" warning names the rule. Select 5 children and "Mark selected absent". Select a child who is here, choose another room under "Move to" and "Move selected": both rooms' counts change. Reload: everything is still there. Also say whether the buttons and checkboxes are big enough for a finger, and whether "Saving…" ever stays long enough to see on the centre's Wi-Fi. Untested here: a real tablet, touch, the centre's Wi-Fi | #33 |
| Classroom tablets, on a real tablet (an iPad or Android tablet in its own browser): as `director@demo.alaga.test`, open Tablets, set a PIN for a staff member (the PIN is typed twice), then on the tablet sign in, open Tablets and "Use this device as a tablet". The tablet is signed out and shows the lock screen with its name. Unlock with the PIN: the staff member's name shows, and typing `/app` in the address bar goes back to the tablet's screen. Lock, then type a wrong PIN five times: the lockout message. Clear it from Tablets on your PC, unlock again, then revoke the tablet: the tablet shows "Not a classroom tablet" at its next page. Also check the tablet stays registered after closing the browser and restarting the tablet, and say whether 12 hours unlocked is right. Untested here: a real tablet, its browser's cookie lifetime, and private browsing (which forgets the registration) | #32 |
| Milestone 1.1 checklist, parent item: on your phone, sign in as `parent@demo.alaga.test` and open "My children": only Maya Santos, with her Peanuts badge; her page shows her room and the EpiPen instructions, and nothing about Daniel Santos or the court order. Open `/app/family/0a1a6a00-0000-4000-8000-000000001002` (Leo Okafor, another family's child): "Child not found". Also decide: a guardian marked "may not pick up" (for example under a court order) currently sees none of that child's pages; say if some should see them | #27 |
| Profile photos: as `director@demo.alaga.test`, open Maya Santos and "Add a photo" with a real phone photo taken upright and one taken sideways (portrait), with location on: both show upright. Download the photo from the page (right-click, save) and check its properties: no camera, date or location. Add a photo for "Demo Parent" on their card. Copy the photo's address into another browser where `educator@demo.alaga.test` is signed in: "not found". Wait 15 minutes, then open the copied address in the director's browser: "not found". On staging, after `deploy/README.md` step 6a, photos survive a deploy. Untested here: real phone photos, an iPhone (HEIC photos are refused; whether the phone converts them to JPEG when uploading was not checked), the Windows folder rights | #26 |
| As `director@demo.alaga.test`, open Staff: 6 current staff, 3 qualified. Add yourself as a registered early childhood educator with your real College number format, set a last day on someone, and check they move to "Former staff". `educator@demo.alaga.test` has no Staff menu | #25 |
| Milestone 1.1 checklist, import item: as `director@demo.alaga.test`, open Children, then "Import children from a spreadsheet". Choose `sample-children-40.csv` (in the project's shared folder, `milestone-1.1`, and in `tests/Alaga.Tests/TestData`): the preview says 40 children are ready; import them; each is in the room its row names (Tiny Steps 8, Busy Bees 10 more, Little Explorers 12 more, Kinder Club 10). Also: open the downloaded template in your own Excel, add a child, save as "CSV UTF-8" and import it. Untested here: real Excel, and Excel's plain "CSV" on Windows (read as Windows-1252, tested only with bytes made in code) | #24 |
| Milestone 1.1 checklist, two of four items: as `director@demo.alaga.test`, open Children. Maya Santos in Busy Bees shows a red "Peanuts" badge and "May not pick up: Daniel Santos". Open Maya, add a guardian marked "May not pick up" (with a note): the red flag shows at the top of her page and on the list. Add a peanut allergy to another child: the badge shows on the list and on their page. Sign in as `educator@demo.alaga.test`: you can read but not change. On a phone, the list and Maya's page are readable without zooming | #23 |
| The advisor reviews `docs/design/ratio-spec.md`, especially the eight questions in section 5 and every UNVERIFIED value from Schedules 1 and 4 | #21 |
| On a real tablet or phone, open Organisation, turn Wi-Fi off for a minute while typing, then on again; compare with `docs/design/phase-1-spike.md` section 1 | #20 |
| After the staging setup: add `dbcreator` for the runner's account (`deploy/README.md` step 5), run **Actions → Back up staging → Run workflow**; the log ends with "Backed up and restored alagadb". Then restore one `.bak` to a copy in SSMS and open it (the 0.4 checklist item) | #19 |
| From the accepted audit: your weekly hours (C2); director conversations, a shadow day, an advisor and pilot centres (C1); a one-page financial model (H9); incorporation, lawyer, agreements and insurance (M8); the domain and a sending domain (M1, L5); production hosting (M6); Google Play and Apple accounts before 1.7 (H7) | Decision 2026-12-04 |
| Staging setup on your server, `deploy/README.md` steps 1 to 7, then the first deploy from Actions: `http://localhost/status` on the server shows the API running in Staging with the database connected, and `owner@demo.alaga.test` signs in. Untested here: IIS, the Hosting Bundle, the app pools' and runner's Windows logins to SQL Server, folder permissions, the runner service, WebSockets through IIS | #17 |
| After the #15 checks, open Audit log as `owner@demo.alaga.test` and as `director@demo.alaga.test`: each change shows who made it and when, in Ontario time; the director sees only Sunrise Main Street's changes | #16 |
| Milestone 0.3 checklist: as `director@demo.alaga.test`, on Rooms add "Toddler 2" (toddler): it shows 1:5 and a maximum group of 15. Change its capacity to 20: a warning that the maximum group is 15. Sign in as `owner@maple.alaga.test`: Toddler 2 isn't there. As `owner@demo.alaga.test`, rename a centre on Organisation | #15 |
| Sign in as `owner@maple.alaga.test` and, from People, invite `director@demo.alaga.test` as a director of Maple Grove West. Sign in as `director@demo.alaga.test`: the header has an organisation menu; switching shows only that organisation's centre and menu, and the choice is kept at the next sign-in | #13 |
| On Windows with Windows Hello (and, if you have one, a phone): sign in, open Passkeys, add one, sign out, then choose "Sign in with a passkey". Also check the email field offers the passkey in its autofill. Tests used Chromium's virtual authenticator only. | #12 |
| 0.1 checklist on your PC: Aspire dashboard, home page, restart keeps data | #1 |
| As `director@demo.alaga.test`, invite someone from People; open the invitation from `/dev/outbox`, choose a password, and you're signed in as an educator | #11 |
| On `/signin`, follow "Forgot your password?" for a test login, open the link from `/dev/outbox`, choose a new password and sign in with it | #10 |
| Five wrong passwords on one account show the lockout message; it signs in again after 15 minutes | #9 |
| Sign in as each test login: each sees a different menu. As `billing@demo.alaga.test`, open `/app/children/5d1e3c4a-0000-4000-8000-000000000001`: "Not allowed" | #8 |
| Sign in as `owner@maple.alaga.test`; the app home shows Maple Grove Child Care and only its centre | #7 |
| Sign in at `/signin` with each test login (password `Alaga-Demo-2026`) and sign out; the website still opens from Visual Studio with F5 | #6 |

## Known gaps

| Gap | Planned in |
| --- | --- |
| The API has no sign-in, so it sees no organisation data. The web app reads the database directly. | Milestone 1.7, when the mobile app calls the API |
| Email goes out only once an SMTP server is set in `Email:Smtp` (`deploy/README.md` step 6b). Without one, development keeps it in the outbox and other environments refuse to send, and say so. Each email is sent while the person waits; there is no queue or retry yet. A reply's email to a family that fails is logged and not sent again; the family still sees the reply on their page. | Not in the 1.5 tasks; Ravni to decide whether the pilot needs a queue with retries |
| Sending an invitation from People still uses Identity's database context for the whole circuit (Identity's `UserManager` needs one). Other interactive pages open a context per operation. | Fix if it shows up in logs; the pilot will tell |
| A role added or removed applies at the person's next sign-in, organisation switch, or Identity's claim refresh (every 30 minutes by default). Removing someone doesn't end their open session at once. | Not planned yet; Ravni to decide |
| Profile photos are files on the web server (`Photos:Root`), not in the database, so the nightly database backup doesn't include them. Staff records have no photo yet. | Photo storage moves with production hosting (M6); staff photos when a screen needs them |
| A room can't yet be set up as a family age group: the guard checks family age groups (R9) and the 2015 pack holds Schedule 4's values, but rooms take only Schedule 1's age groups. | When a pilot centre runs a family age group |
| A day's attendance is read from local midnight to midnight, so in a 24-hour centre a child or staff member there across midnight shows as not arrived after midnight until checked in again. | When a pilot centre runs overnight care |
| Attendance is entered only on classroom tablets; the office has no attendance screen. | Not planned yet; Ravni to decide |
| Live updates pass between room screens in memory on one web server. A second web server would need a way to pass changes between servers. | When there is more than one web server (production hosting, M6) |
| On a tablet, the connection notice lists the entries the screen showed as not confirmed when the connection dropped; the server may have saved some of them meanwhile. Taps made while the notice shows aren't sent, and after "The connection didn't come back" a reload loses entries that weren't saved. | Offline entries that wait on the device come with the app (Milestone 1.7) |
| Photos from the tablet need a connection: unlike entries, a photo isn't kept on the tablet to send later, and the screen says to try again. A photo is kept as a 1600-pixel JPEG on the web server beside the profile photos, so the nightly database backup doesn't include it either. | Offline photos with the app (Milestone 1.7); storage with production hosting (M6) |
| Photo consent answers are ordered by when they were recorded, by the site's clock. On a demo site, an answer recorded while the demo clock is moved ahead stays the latest after "Back to the real time", until a later answer is recorded with the clock moved further ahead. | Not planned: the demo clock is for walkthroughs only |
| The room list shows a child's initials, not their photo; the photo shows only beside the pickup list at check-out. | Not planned yet; the pilot will tell |
| When someone who may not pick up a child, or who isn't on the pickup list, arrives, the tablet blocks the release and tells staff to fetch the director, but the attempt itself isn't recorded anywhere. | Not planned yet; Ravni to decide whether it should be recorded and who is told |
| A child's row says "Gone home" after check-out, without who they were released to; the audit log has the name. | Not planned yet; the pilot will tell |
| Photo links on the tablet are refreshed by reloading the day every 10 minutes (each link lasts 15 minutes). A tablet whose connection drops for longer can show broken photos until it reconnects. | Offline photos come with the app (Milestone 1.7) |
| The demo clock (development and staging only) is the whole site's: everyone using the site sees the moved time, and records made meanwhile carry it, in the audit log too. Moving it more than 12 hours ahead locks unlocked tablets. The API keeps the real time (it reads no organisation data yet). | Not planned; it's a testing tool |
| A mistaken entry can't be undone from the tablet; the next entry puts it right (check in again, or move the child). Attendance events already support an undo. | Not planned yet; the pilot will tell |
| A child with no room set doesn't appear on any room's list, so can't be checked in from the tablet. | Not planned yet; set a room on the child's page |
| Staff of the kind "Other" (a cook, the office) can't sign in to a room, so the minimum adults on the premises (R6) counts only staff signed in to rooms, which can show a warning when another adult is in the building. A student who isn't an employee is named a volunteer in the ratio notes, because the staff record has one kind for both. | Not planned yet; the advisor's review of R3 and R6 |
| The supervisor's counted time (R4) is the time they have been signed in to a room today. With no opening hours set, a supervisor counts only where the centre needs fewer than 5 full-time staff. | The advisor's review of R4 |
| A tablet's registration is a browser cookie that lasts a year. Clearing the browser's data, private browsing or a new browser on the tablet loses it, and a director registers the device again (the old entry is revoked from Tablets). | Not planned; the native app in 1.7 keeps it in the device's secure storage |
| An unlocked tablet stays unlocked for 12 hours or until someone presses Lock; there is no lock after a period of no use yet. | With the room screen (task 5), if the pilot asks for it |
| The lockout counts wrong PINs per staff member per tablet: someone holding a registered tablet can try 5 PINs per staff member every 15 minutes. Revoking the tablet stops it at once. | Not planned; Ravni to decide if a centre-wide limit is wanted |
| The demo clock banner on a tablet shows the time it had when the page loaded; it catches up at the next page load. The room screen itself uses the moved clock at once. | Not planned; it's a testing tool |
| On the tablet, a child's report shows only today's entries, so an entry can be changed or removed only on the day. There is no office screen for reports yet. | Not planned yet; Ravni to decide |
| Menus are entered a week at a time (typed, or uploaded as CSV) and reach the classroom tablets only. Families don't see them yet, and nothing checks a menu against children's allergies. | Monthly menus with allergy checks, published to families: Milestone 2.6 |
| Daily reports: the scheduled send sends only the current day, so a day missed while the website was down isn't sent later; a report with nothing in it isn't sent; reports are sent from the office's Daily reports page, not from the tablet. Scheduled emails link to the family's page only when `Alaga:PublicBaseUrl` is set (`deploy/README.md`, step 6b). | Not planned yet; the pilot will tell |
| Supply alerts: an alert goes once, within seconds of reaching the server; one corrected or removed before then isn't sent, and one corrected later goes again as a change. An alert the server received more than 12 hours earlier (for example while the sender was stopped) isn't sent. Families see the alerts of the last 7 days on the child's page and can't mark one done; there is no phone notification yet. | Phone notifications with the family app (Milestone 1.5, 1.7); marking an alert done when the pilot asks for it |
| Photo consent: a director records the family's answer on the child's page; parents can't answer from their own page yet. A child with no answer is treated as "no photos". A tablet that is already open shows a changed answer at its next reload of the day (every 10 minutes, or a page load). | Parents answer themselves with the family app (Milestone 1.5); Ravni to decide |
| Messages: one conversation per child, shared by all of the child's guardians who may see the child; a guardian under a "may not pick up" order sees none. The centre sees new messages as a count on each child's ✉ button on the tablets; the office has no list of unread messages, only the conversation on each child's page. Families learn of a reply by email and see it after reloading their page. Messages can't be edited or deleted. | Not planned yet; the pilot will tell |
| Announcements reach the children at the centre, or in the room, when they go; a child who joins later doesn't see older ones. Families see them for 30 days. One can't be changed once written: cancel it (until it goes) and write another. One whose time passed while the website was down goes when it is back. | Not planned yet; the pilot will tell |
| Email settings: a guardian's choices hold for all their children in the organisation they are signed in to, not per child; the emails have no one-click unsubscribe link (the email says where the settings are). Photo emails count photos that reached the server in the last day, so photos taken while the website was down for longer aren't mentioned; a photo email is recorded (and in the audit log) even when no guardian gets it by email, so turning emails back on doesn't bring older photos. | Ravni to decide whether the pilot needs per-child settings or an unsubscribe link |
| The home-screen app is the family pages with a manifest: it needs a connection (no offline pages, no service worker) and has no phone notifications; it opens at sign-in once the sign-in has run out. Staff who add it get Today. The icon is a placeholder. | Phone notifications and the installable app in Milestone 1.7; a logo from Ravni |
| Interactive pages arrive prerendered, then render again when Blazor starts. A choice made in the organisation menu in that first moment is put back. | Not planned; noted for the pilot |
| Incident reports: logged only on a classroom tablet, for a child checked in that day; the office reads and corrects them on the child's page but can't log one. Who opened a report isn't logged yet (the product plan asks for every view of an incident to be in the audit log); changes are. A correction replaces the report on the child's page, and the audit log keeps each earlier version. Families are emailed when a report is logged (not again after a correction), and any guardian who may pick the child up signs it; there is no reminder for an unsigned report, and the office has no list of reports waiting for a signature, only each child's page. The PDF is in English only and kept in the database. | Logging views, reminders and an office form are not planned yet, Ravni to decide |
| Sleep checks: lateness is worked out with the room's interval as it is now, so changing a room's interval changes which earlier checks show as late. A check is due for any sleeping child in a room with an interval, by the room the child belongs to (or the room shown, for a child without one); there is no office screen of sleep checks and no alert beyond the tablet's row, and nothing is sent when a check is late. | Not planned yet; the pilot will tell |
| Medication authorizations: the family authorizes on their page and a director ends one; nobody is told when one is added or ended (no email to the centre or the family), a guardian can't withdraw one themselves, and the classroom tablet doesn't show them until doses are logged there (task 5). The items of O. Reg. 137/15, s. 40(3) (sunscreen, diaper cream and the like) aren't covered. | Doses: task 5; the rest not planned yet, Ravni to decide |

## Unverified facts in code

| Fact | Where | Why unverified |
| --- | --- | --- |
| Reduced-ratio inputs from s. 8(4) of O. Reg. 137/15 as the licensing manual, Part 3, gives them: programs of six hours or more get the longer windows; a rest period lasts at most 2 hours and only toddler and preschool groups may have one; the windows are the first 90 and last 60 minutes, or 30 and 30 under six hours | `src/Alaga.Ratios/ReducedRatioWindows.cs` (used by `src/Alaga.Data/Rules/OpeningHours.cs`) | Read from the manual, not the regulation text (see ratio-spec R5); part of the advisor's review |
| The ratio guard's rule-pack data from the licensing manual, Part 3, not the regulation text: lowest reduced ratios (toddler 1:8, preschool 1:12, kindergarten 1:20, primary/junior school age 1:23; none for infants and junior school age), mixed-age shares of licensed capacity (20, 20, 25, 25, 25 percent), two adults on the premises from 6 children or 4 infants, and the family age group values (at most 15 children and 6 under 24 months; 1, 2 or 3 staff). Section numbers in the guard's messages (s. 7(2), 8(1) to 8(6), 8.1, 10, 11) come from the manual and the spec | `src/Alaga.Data/Rules/OntarioRules.cs`, `src/Alaga.Data/Entities/RulePack.cs`, `src/Alaga.Data/Entities/RatioRule.cs`, `src/Alaga.Ratios/ReducedRatioWindows.cs` | Schedules 1 and 4 couldn't be read on e-Laws; the manual doesn't reproduce Schedule 4's table. Part of the advisor's review (ratio-spec questions 1 to 8) |
| The guard's interpretations, each marked in `docs/design/ratio-spec.md`: supervisor counting (R4), the larger of the two premises minimums (R6), qualified staff rounded down from the enrolment's staff (R7), the mixed-age limit as a share of licensed capacity and the kindergarten conditions left unchecked (R8), one staff at exactly 6 family-group children only with 3 or fewer under 24 months (R9) | `src/Alaga.Ratios/RatioGuard.cs` | For the advisor (ratio-spec section 5) |
| Schedule 1 of O. Reg. 137/15 (ratios, group sizes, qualified staff) taken from the Ministry's licensing manual, not the regulation text | `src/Alaga.Data/Rules/OntarioRules.cs` | The e-Laws page could not be read past section 61 on Dec 2, 2026 |
| Schedule 1, column 4 read as the share of staff who must be qualified (1 of 3, 1 of 3, 2 of 3, 1 of 2, 1 of 2, 1 of 1). The licensing manual (Part 3.2) agrees for preschool: 2 qualified staff for a group of 17 or more. The other rows aren't cross-checked. | `src/Alaga.Data/Entities/RatioRule.cs` | Same: Schedule 1 itself could not be read. Ask the advisor to confirm |
