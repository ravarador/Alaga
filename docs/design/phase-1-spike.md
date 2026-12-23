# Phase 1 design spike: offline, render modes, app sign-in, tablets

Dec 4, 2026. Settles the four questions the audit asked to decide before Milestone 1.2 (H5, H6,
M1). Ravni accepted the audit's recommended answers on Dec 4, 2026 (`DECISIONS.md`); this page
turns them into rules that Milestones 1.1 to 1.7 follow. A change to any rule here needs a new
dated decision.

## 1. What a dropped connection does today

Tried on Dec 4, 2026 against the current main build running in `Staging`, with Chromium driven by
Playwright and its network emulation (`Network.emulateNetworkConditions`). Screen: Organisation
(`/app/organisation`, Interactive Server), adding a centre.

| Case | What happened |
| --- | --- |
| Normal connection | Page interactive in 205 ms; adding a centre answered in 311 ms |
| 400 ms latency, 50 KB/s down | Page interactive in 2.7 s. Adding a centre answered in 226 ms, because the emulation slows new requests but not the already-open WebSocket, so this number says little |
| Offline for 15 s | No sign of trouble on screen. Typing still worked, and the screen carried on after the connection came back |
| Offline, then a click on "Add centre" | Nothing happened on screen for 10 s. When the connection came back, the centre was added: the click had waited in the socket and arrived late |
| Offline for 60 s | After about 30 s the "Rejoining the server" notice covered the page. It reconnected about 1 s after the connection came back; typed text was still in the field |
| Offline for 200 s | The notice ended in "Failed to rejoin. Please retry or reload the page." Reloading starts a new circuit, so anything not saved is lost |
| Sign-in form (server-rendered) submitted while offline | Chromium's own "no internet" page; nothing was sent or half-saved. Submitting again once online works |

What this means:

- For about 30 seconds a dropped connection is invisible, and taps made in that time arrive late
  or, if the circuit is gone, not at all. An educator can't tell whether a check-in counted.
- After roughly three minutes the server has let go of the circuit and the page must reload.
  Microsoft's documentation says the server "must release a disconnected circuit after a timeout
  or when the server is under memory pressure" and that the user then "receives a new circuit
  with newly initialized state". The exact timeout wasn't checked; 200 s was past it here.
- .NET 10 can keep component state across a lost circuit with `[PersistentState]` and
  `Blazor.pauseCircuit()` / `resumeCircuit()` (Microsoft Learn, "ASP.NET Core Blazor server-side
  state management"). It is "No guarantee of recovery", and a page refresh loses it.
- Caveat: browser emulation keeps the TCP connection open while "offline". A real Wi-Fi drop can
  behave differently, so Ravni checks it on a real tablet (see the end).

This confirms the audit's H6: Interactive Server is fine for the office, not for a classroom or a
parent's phone.

## 2. Render mode for each audience

| Who | Where | How it renders | Why |
| --- | --- | --- | --- |
| Directors, owners, billing | Office computer, browser | Interactive Server, as today | Rich screens on a wired or office connection. Forms that take more than a few fields keep their model in `[PersistentState]`. |
| Families | Their phone's browser (1.1 thin view, 1.5 full) | Static server rendering with plain forms and enhanced navigation; no circuit | A dropped connection fails one request visibly instead of freezing the page, and nothing is half-saved. Live parts (today's timeline in 1.5) refresh by fetching, not over a circuit. |
| Educators | Classroom tablet | From 1.2, the tablet screens on the web in Interactive Server; from 1.7, the same screens inside the .NET MAUI app with offline mode | The app can't be built in Claude's environment before 1.7 (see section 6), so the screens are written now so they move into the app unchanged. |

Rules for every educator screen from 1.2 on:

1. The screen is a Razor component in `Alaga.Shared`, which the web app and `Alaga.Mobile` both
   reference. It never touches `AlagaDbContext`; it talks to a classroom service interface (for
   example `IClassroomStore`). The web app implements it against the server; the app will
   implement it against a local store that syncs.
2. Every action an educator takes is recorded as an event with an id made on the device (a GUID)
   and the time it happened on the device, in UTC. The server ignores an event id it has already
   stored, so sending twice is safe.
3. A button shows "Saving…" until the server confirms, and "Not saved yet: waiting for the
   connection" if it doesn't confirm within a few seconds. Nobody has to guess whether a check-in
   counted.
4. The reconnect notice on tablet screens is replaced with one that says plainly which entries are
   waiting.
5. The ratio rules run in code with no database or server dependency, so the app can work out
   ratios offline. Today they sit in `Alaga.Data/Rules`; 1.2 moves the rule logic into a plain
   library that both sides reference.

## 3. Offline scope

As the audit recommends: three things work with no connection, in the app (1.7). Everything else
says "needs a connection" and stays disabled until it returns.

| Works offline | Includes |
| --- | --- |
| Check-in and check-out | Individual and group check-in, absences, room moves, the pickup check: who may and may not pick up, with photos |
| Daily report entries | Food, fluids, naps, diapers and toileting, mood, activities, notes |
| Sleep checks | The prompts at the policy's interval, and the recorded position |

To do that, the app keeps a copy of what one centre needs for the day: its rooms, the children
expected, allergies and medical alerts, pickup lists with photos, staff and their PIN hashes, and
the rule pack in force. It refreshes the copy at the start of each shift and whenever it is online.

Entries made offline wait in a queue on the device, in order, and are sent when the connection
returns, with their original times. Events are never edited. A correction is a new event, so two
devices can't overwrite each other, and the server keeps both in order.

Online only: messaging, announcements, incident reports and their signatures, medication
authorizations and doses, photos (they upload when online), setup, billing.

Ratios while offline are worked out from the device's own events. Another tablet's check-ins
arrive only when both are online, so an offline tablet shows "ratio based on this tablet only".

Built in 1.7, task 4: the room screen keeps the day from each load and the unsent entries on the
device through `IClassroomDeviceCopy` (`FileClassroomDeviceCopy` in the app), takes them back
when it starts, and works from today's copy with no connection. The copy is refreshed at every
load (every 10 minutes, after each send, and within 15 seconds of a change elsewhere at the
centre), not only at the start of a shift. Staff PIN hashes
join it in task 5.

## 4. Sign-in in the app

- **Parents and staff on their own phones** sign in on the web in Phase 1, with passwords or
  passkeys as now. Microsoft's guidance for a MAUI Blazor Hybrid app signs in through ASP.NET
  Core Identity's API endpoints (`MapIdentityApi`) and keeps the token in the device's
  `SecureStorage` (Microsoft Learn, "Secure a .NET MAUI Blazor Hybrid app and a Blazor Web App
  using ASP.NET Core Identity"). That page doesn't cover passkeys, so passkeys in the app wait for
  the family app in 2.6.
- **The API** has no sign-in today (a known gap in `STATUS.md`). ~~It gets the Identity API
  endpoints in 1.7, when the app first calls it.~~ Changed on Dec 5, 2026 (`DECISIONS.md`): the
  app calls the website's endpoints under `/api/app` instead; see `app-sign-in.md`.

## 5. Classroom tablets

A four-digit PIN is only safe on a tablet the centre controls (audit M1), so a tablet must be
registered before anyone can use a PIN on it.

1. **Registering.** A director signs in on the tablet once and chooses "Use this as a classroom
   tablet" for one centre. The server records the device: name, centre, who registered it, when.
   The tablet gets a device credential: a cookie in the browser (1.2), or a token in
   `SecureStorage` in the app (1.7).
2. **Using it.** Educators unlock with a personal PIN of 4 to 6 digits. The PIN works only on
   registered tablets of their own centre. Five wrong PINs lock that person out on that tablet
   until a director unlocks them or 15 minutes pass, matching the password lockout.
3. **Offline (app only).** The app checks a PIN against a salted, slow hash cached on the device,
   so it unlocks without a connection. Lockouts made offline are sent when it reconnects.
4. **Losing a tablet.** A director can revoke a device from the office screens. Its credential
   stops working at once online. Offline, it stops at the next refresh, and the cached data
   expires after 24 hours offline.
5. Every registration, PIN unlock, lockout and revocation goes in the audit log.

## 6. What this means for the milestones

| Milestone | Follows from this page |
| --- | --- |
| 1.1 | The thin parent view is server-rendered with plain forms. A staff record holds the qualified flag; PINs come in 1.2. |
| 1.2 | Tablet registration and staff PINs on the web; educator screens in `Alaga.Shared` behind `IClassroomStore`; events with device ids; "Saving…" and "Not saved yet"; the ratio logic in a plain library. |
| 1.3, 1.6 | Daily report entries and sleep checks follow the same event rules. |
| 1.5 | The family app is server-rendered; the timeline refreshes by fetching. |
| 1.7 | The MAUI app hosts the same components with a local store, the queue and offline PINs, on .NET 11 (audit H1). Building it needs the .NET MAUI workload: GitHub's Windows and macOS runners in CI, since Claude's environment doesn't have it. The milestone is four to five weeks. |

## Ravni to check

- On a real tablet or phone: open the Organisation screen, turn Wi-Fi off for a minute while
  typing, then on again. Does it behave as in section 1? Browser emulation may differ from a real
  drop.
