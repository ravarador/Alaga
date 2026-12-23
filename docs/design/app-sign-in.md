# App sign-in and the tablet's device credential (Milestone 1.7, task 2)

Dec 5, 2026. How the Android app (1.7) registers a classroom tablet and unlocks it, following
`phase-1-spike.md`, sections 4 and 5. Server side first, on .NET 10 (decision 2026-12-05). The
endpoints live in the website, which already has the tablet and classroom services, tenancy and
audit (decision 2026-12-05).

## What the spike settles

- A tablet must be registered by a director before anyone can unlock it with a PIN (5.1).
- In the app, the device credential is kept in the device's `SecureStorage` (5.1).
- Educators unlock with a PIN of 4 to 6 digits, with the same lockouts as on the web (5.2).
- Parents and staff on their own phones sign in on the web in Phase 1; passkeys in the app wait
  for the family app in 2.6 (4).

## Endpoints, under `/api/app`

All JSON. Errors are a status code and a sentence the app shows as it is.

| Step | Request | Answer |
| --- | --- | --- |
| 1. The director signs in on the tablet | `POST /api/app/signin` with email and password | An access token for 1 hour. The handler also issues a refresh token, but no endpoint accepts one, so it can't be used. Same password lockout as the web (`SignInRules`). An account with only a passkey can't sign in in the app until 2.6, and the answer says so. |
| 2. They choose the centre | `GET /api/app/centres` with the director's token | The centres where they may register tablets: the same rule as the office Tablets page. |
| 3. They register the tablet | `POST /api/app/tablets` with the token, the centre and a name | The device credential, in the same form as the web's cookie. The server keeps only its hash, records who registered it and when, and audits it. The app keeps the credential in `SecureStorage` and forgets the director's token. |
| 4. The lock screen | `GET /api/app/tablet` with the credential in an `Alaga-Device` header | The centre's name, the staff who can unlock it (names only), and whether its parents check their children in and out themselves (step 11). A revoked tablet gets 401, and the app goes back to step 1. |
| 5. A PIN unlock | `POST /api/app/unlock` with the credential, the staff member and the PIN | A session token for the shift (12 hours, as on the web), or why not: a wrong PIN, how many tries are left, or until when that person is locked out. Same lockouts and audit as the web unlock. |
| 6. Classroom calls (tasks 3 and 4) | The credential in `Alaga-Device`, and the session token as `Authorization: Bearer` | Every call checks the tablet isn't revoked and the staff member still works at the centre with a PIN, as the web's session check does. If not, the answer is 401, and only a tablet that is gone is told that it needs registering again. |
| 7. Locking | The app forgets the session token | A token can't be recalled from the server before it expires; step 6's check stops it once the tablet is revoked or the person has left. |
| 8. PINs for offline (task 5) | `GET /api/app/pins` with the credential and a session token | Everyone who can unlock the tablet now, each with the PIN hash the server stores and their tries on this tablet in the last day, and when the server gave them. The app keeps them, refreshes them when a day loads and they are over 10 minutes old, and can't use them more than 24 hours after the server gave them. |
| 9. Offline tries (task 5) | `POST /api/app/unlocks` with the credential only, and up to 200 tries | Each try made offline is stored once, with the tablet's time, marked offline, and audited as the staff member on the tablet. Tries that can't have happened on this tablet (another centre's staff, a director's clear, a time before it was registered or ahead of now, 5 minutes allowed for the clock) are refused and listed. An offline unlock doesn't end a run of wrong PINs on the server. |
| 10. Push ID (task 6) | `PUT /api/app/push` with the credential only, and the push ID Firebase gave the install | 204: kept against the tablet and audited as the tablet; the same install registered as another tablet (in any organisation) stops notifying the old one. 400 for an ID with characters Firebase doesn't use, or over 256; 401 for a tablet the server doesn't know. The app sends it whenever Firebase gives it one (at start-up and when it changes) and after each registration. When a family writes, the website notifies the centre's tablets that aren't revoked, and drops an ID Firebase says is gone. |
| 11. The code for parents (gaps in the plan, task 3) | `GET /api/app/door` with the credential only: the tablet is locked while it shows the code | The code that counts now, as a drawing and as text, and the address to type it at. It changes every 30 seconds, so the app asks every 15 (`DoorCodes`). 204 when the centre leaves checking in and out to staff; 401 for a tablet the server doesn't know. |
| 12. Has anything changed? | `GET /api/app/changes` with the credential and a session token | The centre's mark, which each change that the web tablets hear of replaces: another tablet's entry, a parent's word or message, a new plan. `GET /api/app/day` comes with the mark from just before the day was read, in an `Alaga-Changes` header. While a room is open the app asks every 15 seconds, and loads the day again when the mark is another one, or when no answer comes: that load fails too, and the screen says that there is no connection. The marks are kept in the web server's memory, so a restart also makes the app load once more. |

## Tokens

- Steps 1 and 5 use ASP.NET Core's bearer token handler (`Microsoft.AspNetCore.Authentication.BearerToken`,
  in the shared framework). Its reference documentation (the SDK's
  `Microsoft.AspNetCore.Authentication.BearerToken.xml`) says an access token lasts 1 hour by
  default and a refresh token 14 days, and that an expired token is rejected even if sent later.
  The tokens are opaque and protected by the site's data protection keys, as its cookies are.
  The director's token and the tablet session token are separate schemes, so one can never act
  as the other, and neither opens office or family pages.
- The device credential isn't a bearer token: it lasts until the tablet is revoked, and the
  server checks its hash on each call, as with the web's device cookie.

## Not in this task

- Offline PIN unlock: built in task 5 (`AppTablet` and `OfflineUnlock` in `src/Alaga.Shared/Classroom/AppTablet.cs`,
  steps 8 and 9 above). With no connection the app checks the PIN against the kept hash with the
  same lockout, counting the server's tries and its own. The PIN stays in memory only, and the
  first call that reaches the server sends the offline tries and then unlocks online with it.
  The lock screen that calls it comes with the app's screens in task 3.
- The classroom endpoints themselves: built in task 4 (`src/Alaga.Web/App/AppClassroomEndpoints.cs`).
- Parents and staff signing in to the app on their own phones (2.6).

## Ravni to decide

- Offline unlock keeps the centre's PIN hashes on the tablet, as the spike planned (section 5,
  point 3). They are salted and slow to check, but a PIN has only 10,000 to 1,000,000 values, so
  someone who gets the app's data off the device could work the PINs out. Built in task 3, as
  recommended: every file the app keeps is encrypted with AES-GCM under a 256-bit key held in the
  device's secure storage (`FileClassroomDeviceCopy`, `DeviceCopyKey`), and Android backup is off
  for the app, so the files don't leave the device in a backup.

- A director whose account has only a passkey can't register an app tablet until they add a
  password, or until passkeys come to the app in 2.6. Registering on the web doesn't help: it
  gives a browser cookie, not the app's credential.
