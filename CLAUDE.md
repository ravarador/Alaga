# Working on Alaga

Standing instructions for every Claude session in this repository. Read this file, then
`docs/STATUS.md` and `docs/DECISIONS.md`, before changing anything.

## Where the plan lives

- `docs/STATUS.md`: every milestone and task, with its state and the pull request that delivered
  it. It is the single source of truth for what is done. If the code and this file disagree, stop
  and report the difference instead of guessing.
- `docs/DECISIONS.md`: dated decisions from Ravni. Don't reverse or work around one; if a decision
  looks wrong, say so and ask.
- The product and build plans live outside the repository, in the project's shared folder
  ("Alaga — Product & Build Plan.md" and "Build plan.md"), with the Dec 2, 2026 audit beside
  them. Ravni accepted the audit's recommendations on Dec 4, 2026, so where the audit and the
  build plan disagree, the audit applies unless `docs/DECISIONS.md` says otherwise.

## How to pick work

1. Take the first task in `docs/STATUS.md` whose state is "Next" or "Not started", in order.
   Skip a task whose state says "Needs from Ravni" and take the next one; come back to it once
   Ravni has supplied what it needs (decision 2026-12-04). Don't add features that neither the
   build plan nor the accepted audit asks for.
2. Mark it "In progress" in the same branch as the work.
3. When it is done, mark it "Merged" with the pull request number in the same pull request.
4. Milestone checklists and gates don't stop work: keep building while Ravni's checks wait
   (decision 2026-12-04). When Ravni reports a check that fails, fixing it becomes the next task.
5. Work continuously: after a merge, take the next task without waiting to be asked, and post a
   short summary of each merge in the project thread. Stop only for something that needs Ravni,
   and say exactly what it is.

## Definition of done

A task is done only when all of these hold:

- `dotnet build Alaga.Server.slnf` has no errors.
- `dotnet test Alaga.Server.slnf` passes locally, and the CI workflow passes on the pull request.
- New behaviour has tests: unit tests for rules, integration tests against SQL Server for data and
  tenant isolation, browser tests for screens.
- The pull request lists the test counts, and everything that could not be tested here (for
  example Windows Hello, a real tablet, real email delivery) as "Ravni to check".
- `docs/STATUS.md` is updated.

## Merging

Ravni has given permission to merge (Dec 2, 2026), under one rule: merge only when the CI workflow
on the pull request is green. Never merge with failing or skipped checks, and never skip, disable
or weaken a test to get green. Hand checks that only Ravni can do are listed in the pull request
and in `docs/STATUS.md` under "Waiting on Ravni"; they don't block the merge.

## Facts and rules

- Every Ontario rule in code (ratios, fees, deadlines) cites its source in a comment: the
  regulation section or the Ministry page. A value not confirmed against a source is marked
  `UNVERIFIED` in that comment and listed in `docs/STATUS.md`.
- Don't state a library, API or regulation behaviour from memory when it matters. Check the
  official documentation, or say it was not checked.

## Code conventions

- Tenant data: every tenant-owned table implements `ITenantOwned`, joins the row-level security
  policy in its own migration (see `RowLevelSecurity`), and gets a cross-tenant test.
- Changes to tenant data are written to the audit log; the log is append-only.
- Rules that change over time are stored as effective-dated rule packs, never edited in place.
- Times: past events in UTC; future local times (opening hours, send times) as local time plus the
  centre's time zone.
