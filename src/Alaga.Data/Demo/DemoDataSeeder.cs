using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Alaga.Data.Demo;

/// <summary>
/// Adds the <see cref="DemoData"/> organisations, centres and test logins to the database.
/// Only adds what is missing, so it is safe to run at every start, and it never changes or
/// removes anything (a test login whose password you changed keeps the new one).
/// </summary>
public class DemoDataSeeder(
    AlagaDbContext db,
    UserManager<AlagaUser> userManager,
    TimeProvider timeProvider,
    ILogger<DemoDataSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var added = await SeedOrganisationAsync(
            DemoData.OrganisationId, DemoData.OrganisationName, DemoData.CentreId, DemoData.CentreName,
            DemoData.Logins, cancellationToken);
        added += await SeedOrganisationAsync(
            DemoData.SecondOrganisationId, DemoData.SecondOrganisationName, DemoData.SecondCentreId, DemoData.SecondCentreName,
            DemoData.SecondOrganisationLogins, cancellationToken);
        added += await SeedOrganisationAsync(
            CalgaryDemoData.OrganisationId, CalgaryDemoData.OrganisationName, CalgaryDemoData.CentreId, CalgaryDemoData.CentreName,
            CalgaryDemoData.Logins, cancellationToken, Provinces.Alberta, CalgaryDemoData.TimeZoneId);
        await SeedRoomsAndChildrenAsync(cancellationToken);
        added += await SeedFrenchParentAsync(cancellationToken);
        added += await SeedSupportStaffAsync(cancellationToken);
        added += await SeedMoreCentresAsync(cancellationToken);
        await SeedUsualWeeksAsync(cancellationToken);
        await SeedStaffAsync(cancellationToken);
        await SeedScheduleAsync(cancellationToken);
        await SeedSafetyAsync(cancellationToken);
        await SeedInspectionAsync(cancellationToken);
        await SeedWaitlistAsync(cancellationToken);
        await new CalgaryDemoSeeder(db, timeProvider).SeedAsync(cancellationToken);

        logger.LogInformation("Demo data is in place; added {Count} test logins", added);
    }

    private async Task<int> SeedOrganisationAsync(
        Guid organisationId,
        string organisationName,
        Guid centreId,
        string centreName,
        IReadOnlyList<DemoData.Login> logins,
        CancellationToken cancellationToken,
        string province = Provinces.Ontario,
        string timeZoneId = OpeningHours.DefaultTimeZoneId)
    {
        var now = timeProvider.GetUtcNow();

        if (await db.Organisations.FindAsync([organisationId], cancellationToken) is null)
        {
            db.Organisations.Add(new Organisation { Id = organisationId, Name = organisationName, CreatedAtUtc = now });
        }

        var centre = await db.Centres.FindAsync([centreId], cancellationToken);
        if (centre is null)
        {
            centre = new Centre
            {
                Id = centreId,
                OrganisationId = organisationId,
                Name = centreName,
                Province = province,
                TimeZoneId = timeZoneId,
                CreatedAtUtc = now,
            };
            db.Centres.Add(centre);
        }
        // Demo hours for the Milestone 1.2 checklist ("a program that opens at 7:00"), only where
        // none are set, so hours someone changed on staging are kept.
        if (centre.OpensAt is null && !centre.IsOpen24Hours)
        {
            centre.OpensAt = DemoData.OpensAt;
            centre.ClosesAt = DemoData.ClosesAt;
        }

        await db.SaveChangesAsync(cancellationToken);

        var added = 0;
        foreach (var login in logins)
        {
            var user = await userManager.FindByEmailAsync(login.Email);
            if (user is null)
            {
                user = new AlagaUser
                {
                    UserName = login.Email,
                    Email = login.Email,
                    EmailConfirmed = true,
                    DisplayName = login.DisplayName,
                    CreatedAtUtc = now,
                };
                var result = await userManager.CreateAsync(user, DemoData.Password);
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Could not create test login {login.Email}: {string.Join(" ", result.Errors.Select(e => e.Description))}");
                }
                added++;
            }

            Guid? loginCentreId = login.WholeOrganisation ? null : centreId;
            var hasRole = await db.RoleAssignments.AnyAsync(
                r => r.UserId == user.Id && r.Role == login.Role && r.OrganisationId == organisationId && r.CentreId == loginCentreId,
                cancellationToken);
            if (!hasRole)
            {
                db.RoleAssignments.Add(new RoleAssignment
                {
                    UserId = user.Id,
                    Role = login.Role,
                    OrganisationId = organisationId,
                    CentreId = loginCentreId,
                    CreatedAtUtc = now,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return added;
    }

    /// <summary>
    /// The demo centre's waitlist (Milestone 2.5, task 6): its policy, only where the centre has none
    /// (a policy written on Enrollment is kept), and each <see cref="DemoData.Waitlist"/> inquiry
    /// whose id is missing. The inquiries have no link for the family, since none was emailed.
    /// </summary>
    private async Task SeedWaitlistAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var centre = await db.Centres.FindAsync([DemoData.CentreId], cancellationToken);
        if (centre is not null && string.IsNullOrWhiteSpace(centre.WaitlistPolicy))
        {
            centre.WaitlistPolicy = DemoData.WaitlistPolicy;
        }
        foreach (var inquiry in DemoData.Waitlist)
        {
            if (await db.Inquiries.FindAsync([inquiry.Id], cancellationToken) is not null)
            {
                continue;
            }
            db.Inquiries.Add(new Inquiry
            {
                Id = inquiry.Id,
                OrganisationId = DemoData.OrganisationId,
                CentreId = DemoData.CentreId,
                ChildFirstName = inquiry.ChildFirstName,
                ChildLastName = inquiry.ChildLastName,
                ChildDateOfBirth = today.AddMonths(-inquiry.AgeInMonths),
                WantedStartDate = today.AddMonths(inquiry.StartsInMonths),
                Days = inquiry.Days,
                ParentName = inquiry.ParentName,
                ParentEmail = inquiry.ParentEmail,
                Notes = inquiry.Notes,
                Priority = inquiry.Priority,
                ReceivedAtUtc = now.AddDays(-inquiry.AskedDaysAgo),
            });
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Hashes the demo PINs as the web app hashes PINs it is given: the default password hasher,
    /// whose stored hash names its own format, so the web app's hasher checks it.
    /// </summary>
    private static readonly PasswordHasher<StaffMember> PinHasher = new();

    /// <summary>
    /// The demo children's usual weeks (Milestone 3.4, task 1), each added only if its id is
    /// missing and its child is there, from the day the child started.
    /// </summary>
    private async Task SeedUsualWeeksAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var ids = DemoData.UsualWeeks.Select(w => w.Id).ToList();
        var recorded = await db.ChildSchedules.Where(w => ids.Contains(w.Id)).Select(w => w.Id).ToListAsync(cancellationToken);
        var childIds = DemoData.UsualWeeks.Select(w => w.Child.Id).ToList();
        var started = await db.Children.Where(c => childIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.StartDate ?? DateOnly.FromDateTime(now.UtcDateTime), cancellationToken);
        foreach (var demo in DemoData.UsualWeeks.Where(w => !recorded.Contains(w.Id) && started.ContainsKey(w.Child.Id)))
        {
            var week = new ChildSchedule
            {
                Id = demo.Id,
                OrganisationId = DemoData.OrganisationId,
                ChildId = demo.Child.Id,
                StartsOn = started[demo.Child.Id],
                RecordedAtUtc = now,
                RecordedByName = "Demo data",
            };
            foreach (var day in demo.Days)
            {
                week.Set(day, (demo.Arrives, demo.Leaves));
            }
            db.ChildSchedules.Add(week);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The demo centre's staff, each added only if its id is missing, and each demo PIN set where
    /// the staff member has none: a PIN changed on Tablets is kept, and a PIN removed there comes
    /// back at the next start. Then their credentials, each added only if its id is missing.
    /// </summary>
    private async Task SeedStaffAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var startDate = DateOnly.FromDateTime(now.UtcDateTime).AddYears(-1);
        foreach (var member in DemoData.Staff)
        {
            var stored = await db.Staff.FindAsync([member.Id], cancellationToken);
            if (stored is null)
            {
                stored = new StaffMember
                {
                    Id = member.Id,
                    OrganisationId = DemoData.OrganisationId,
                    CentreId = DemoData.CentreId,
                    FullName = member.FullName,
                    Kind = member.Kind,
                    Qualification = member.Qualification,
                    QualificationReference = member.Reference,
                    StartDate = startDate,
                    CreatedAtUtc = now,
                };
                db.Staff.Add(stored);
            }
            if (member.Pin is not null && stored.PinHash is null)
            {
                stored.PinHash = PinHasher.HashPassword(stored, member.Pin);
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        // Their credentials (Milestone 3.3, task 3): each once, by its id, with days at the centre.
        var recorded = await db.StaffCredentials
            .Where(c => c.OrganisationId == DemoData.OrganisationId)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);
        var zone = await db.Centres.Where(c => c.Id == DemoData.CentreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        var today = CentreTime.DayAt(now, zone);
        foreach (var demo in DemoData.StaffCredentials.Where(c => !recorded.Contains(c.Id)))
        {
            db.StaffCredentials.Add(new StaffCredential
            {
                Id = demo.Id,
                OrganisationId = DemoData.OrganisationId,
                StaffMemberId = demo.StaffId,
                Kind = demo.Kind,
                IssuedOn = today.AddDays(-demo.IssuedDaysAgo),
                ExpiresOn = demo.ExpiresInDays is { } days ? today.AddDays(days) : null,
                Reference = demo.Reference,
                RecordedAtUtc = now,
                RecordedByName = "Demo data",
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        await SeedTrainingAsync(now, today, cancellationToken);
        await SeedPlanAsync(now, today, cancellationToken);
        await SeedCalendarAsync(now, today, cancellationToken);
    }

    /// <summary>The calendar's days, when nothing in it is to come, not even something taken out (gaps in the plan, task 7).</summary>
    private async Task SeedCalendarAsync(DateTimeOffset now, DateOnly today, CancellationToken cancellationToken)
    {
        if (await db.CalendarDays.AnyAsync(d => d.CentreId == DemoData.CentreId && d.LastDay >= today, cancellationToken))
        {
            return;
        }
        var director = DemoData.Logins.Single(l => l.Role == Role.Director).DisplayName;
        foreach (var entry in DemoData.Calendar(today))
        {
            var day = DemoData.CalendarDayOf(entry, DemoData.OrganisationId, DemoData.CentreId, now, director);
            day.Tell(now);
            db.CalendarDays.Add(day);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Maya's plan and who read it (gaps in the plan, task 6), when she is there and never had one: a plan
    /// that somebody changed or ended stays as they left it.
    /// </summary>
    private async Task SeedPlanAsync(DateTimeOffset now, DateOnly today, CancellationToken cancellationToken)
    {
        if (!await db.Children.AnyAsync(c => c.Id == DemoData.Maya.Id, cancellationToken)
            || await db.IndividualPlans.AnyAsync(p => p.ChildId == DemoData.Maya.Id, cancellationToken))
        {
            return;
        }
        var director = DemoData.Logins.Single(l => l.Role == Role.Director).DisplayName;
        db.IndividualPlans.Add(IndividualPlan.From(
            DemoData.MayaPlan, DemoData.MayaPlanId, DemoData.OrganisationId, DemoData.Maya.Id, today.AddDays(DemoData.MayaMedicationDays), now, director));
        db.IndividualPlanReadings.AddRange(DemoData.MayaPlanReaders.Select(r => new IndividualPlanReading
        {
            Id = DemoData.MayaPlanReadingId(r), OrganisationId = DemoData.OrganisationId, PlanId = DemoData.MayaPlanId, StaffMemberId = r.Id,
            ReadAtUtc = now, RecordedByName = r.Pin is null ? director : null,
        }));
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The demo staff's training on policies and the change of one of them (gaps in the plan, task 1), each
    /// added only if its id is missing.
    /// </summary>
    private async Task SeedTrainingAsync(DateTimeOffset now, DateOnly today, CancellationToken cancellationToken)
    {
        var trainingIds = DemoData.Trainings.Select(t => t.Id).ToList();
        var recorded = await db.StaffTrainings.Where(t => trainingIds.Contains(t.Id)).Select(t => t.Id).ToListAsync(cancellationToken);
        foreach (var demo in DemoData.Trainings.Where(t => !recorded.Contains(t.Id)))
        {
            db.StaffTrainings.Add(new StaffTraining
            {
                Id = demo.Id, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, HeldOn = today.AddDays(-demo.DaysAgo),
                How = demo.How, Policies = string.Join(' ', demo.PolicyKeys), RecordedAtUtc = now, RecordedByName = "Demo data",
            });
            db.StaffTrainingPeople.AddRange(demo.People.Select(p => new StaffTrainingPerson
            {
                Id = demo.PersonId(p), OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, TrainingId = demo.Id, StaffMemberId = p.Id,
            }));
        }
        if (!await db.CentrePolicies.AnyAsync(p => p.Id == DemoData.PlaygroundPolicyId, cancellationToken))
        {
            var changed = today.AddDays(2 - DemoData.Occurrences[0].DaysAgo);
            db.CentrePolicies.Add(new CentrePolicy
            {
                Id = DemoData.PlaygroundPolicyId, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, PolicyKey = "playground",
                IsUsed = true, ChangedOn = changed, TrainedSince = changed, Note = DemoData.PlaygroundPolicyNote, RecordedAtUtc = now, RecordedByName = "Demo data",
            });
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The demo staff's shifts, punches and a time off request (Milestone 3.4, task 7), each added
    /// only if its id is missing: shifts for the week after the demo data is made and for the two
    /// weeks before the week it is made in (the last pay period), the four educators' punches for
    /// those two weeks, and Jordan's request for next Friday, waiting for the director.
    /// </summary>
    private async Task SeedScheduleAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var zoneId = await db.Centres.Where(c => c.Id == DemoData.CentreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        var zone = CentreTime.Zone(zoneId);
        var local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var monday = local.AddDays(-(((int)local.DayOfWeek + 6) % 7));
        var staff = DemoData.Staff.Select(m => m.Id).ToList();
        var present = await db.Staff.Where(m => staff.Contains(m.Id)).Select(m => m.Id).ToListAsync(cancellationToken);
        var rooms = await db.Rooms.Where(r => r.CentreId == DemoData.CentreId).Select(r => r.Id).ToListAsync(cancellationToken);

        var shiftIds = await db.StaffShifts.Where(x => x.CentreId == DemoData.CentreId).Select(x => x.Id).ToListAsync(cancellationToken);
        foreach (var week in new[] { -2, -1, 0 })
        {
            var weekMonday = monday.AddDays(7 * (week + (week == 0 ? 1 : 0)));
            foreach (var pattern in DemoData.ShiftPatterns)
            {
                var member = DemoData.Staff[pattern.StaffIndex];
                if (!present.Contains(member.Id) || (pattern.Room is { } room && !rooms.Contains(room.Id)))
                {
                    continue;
                }
                foreach (var weekday in Enumerable.Range(0, 5).Where(d => !shiftIds.Contains(DemoData.ShiftId(week, pattern.StaffIndex, d))))
                {
                    db.StaffShifts.Add(new StaffShift
                    {
                        Id = DemoData.ShiftId(week, pattern.StaffIndex, weekday),
                        OrganisationId = DemoData.OrganisationId,
                        CentreId = DemoData.CentreId,
                        StaffMemberId = member.Id,
                        RoomId = pattern.Room?.Id,
                        Day = weekMonday.AddDays(weekday),
                        StartsAt = pattern.StartsAt,
                        EndsAt = pattern.EndsAt,
                        BreakMinutes = pattern.BreakMinutes,
                        PlannedAtUtc = now,
                        PlannedByName = "Demo data",
                    });
                }
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        // The last pay period's punches, on its weekdays; the time clock's tablet is unknown.
        var periodMonday = monday.AddDays(-14);
        var punchIds = await db.TimePunches.Where(p => p.CentreId == DemoData.CentreId).Select(p => p.Id).ToListAsync(cancellationToken);
        DateTimeOffset At(DateOnly day, TimeOnly time) => new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), zone), TimeSpan.Zero);
        foreach (var (staffIndex, clockIn, breakStarts, breakEnds, clockOut) in DemoData.PunchPatterns)
        {
            var member = DemoData.Staff[staffIndex];
            if (!present.Contains(member.Id))
            {
                continue;
            }
            foreach (var day in Enumerable.Range(0, 14).Where(d => d % 7 < 5))
            {
                var date = periodMonday.AddDays(day);
                var punches = new List<(TimePunchKind Kind, TimeOnly At)>
                {
                    (TimePunchKind.ClockIn, clockIn), (TimePunchKind.BreakStart, breakStarts), (TimePunchKind.BreakEnd, breakEnds),
                };
                if (!(staffIndex == 1 && day == DemoData.MissedClockOutDay))
                {
                    punches.Add((TimePunchKind.ClockOut, clockOut));
                }
                foreach (var (kind, at) in punches.Where(p => !punchIds.Contains(DemoData.PunchId(staffIndex, day, (int)p.Kind))))
                {
                    db.TimePunches.Add(new TimePunch
                    {
                        Id = DemoData.PunchId(staffIndex, day, (int)kind),
                        OrganisationId = DemoData.OrganisationId,
                        CentreId = DemoData.CentreId,
                        StaffMemberId = member.Id,
                        Kind = kind,
                        AtUtc = At(date, at),
                        RecordedByName = member.FullName,
                    });
                }
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        // Jordan asks for next Friday off, from a tablet.
        var jordan = DemoData.Staff[3];
        if (present.Contains(jordan.Id) && !await db.TimeOffRequests.AnyAsync(r => r.Id == DemoData.JordanTimeOffId, cancellationToken))
        {
            var friday = monday.AddDays(11);
            db.TimeOffRequests.Add(new TimeOffRequest
            {
                Id = DemoData.JordanTimeOffId,
                OrganisationId = DemoData.OrganisationId,
                CentreId = DemoData.CentreId,
                StaffMemberId = jordan.Id,
                FirstDay = friday,
                LastDay = friday,
                Note = "Medical appointment",
                RequestedAtUtc = now,
                RequestedByName = jordan.FullName,
                State = TimeOffState.Requested,
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// The demo centre's safety records (Milestone 3.5, task 7), each added only if its id is
    /// missing: two past serious occurrences with their checklist done and a posting notice, fire
    /// drills on the 10th of the six months before this one but the last, a fire alarm test, the
    /// north gate hazard still open with the families not told, and a common hazard put away.
    /// </summary>
    private async Task SeedSafetyAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var zoneId = await db.Centres.Where(c => c.Id == DemoData.CentreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        var zone = CentreTime.Zone(zoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        DateTimeOffset At(DateOnly day, TimeOnly time) => new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), zone), TimeSpan.Zero);
        const string director = "Demo Director";

        var occurrenceIds = DemoData.Occurrences.Select(o => o.Id).ToList();
        var present = await db.SeriousOccurrences.Where(o => occurrenceIds.Contains(o.Id)).Select(o => o.Id).ToListAsync(cancellationToken);
        for (var index = 0; index < DemoData.Occurrences.Count; index++)
        {
            var demo = DemoData.Occurrences[index];
            if (present.Contains(demo.Id))
            {
                continue;
            }
            var occurred = At(today.AddDays(-demo.DaysAgo), demo.At);
            var reported = occurred.AddHours(demo.ReportedAfterHours);
            db.SeriousOccurrences.Add(new SeriousOccurrence
            {
                Id = demo.Id, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, Category = demo.Category,
                Subcategory = demo.Subcategory, OccurredAtUtc = occurred, AwareAtUtc = occurred, WhatHappened = demo.WhatHappened,
                ActionTaken = demo.ActionTaken, StartedAtUtc = occurred.AddMinutes(30), StartedByName = director,
            });
            var steps = new List<(SeriousOccurrenceStepKind Kind, DateTimeOffset At, string? Reference)>
            {
                (SeriousOccurrenceStepKind.MinistryReported, reported, demo.Reference),
                (SeriousOccurrenceStepKind.FamiliesTold, occurred.AddHours(1), null),
                (SeriousOccurrenceStepKind.Posted, reported.AddDays(1), null),
            };
            db.SeriousOccurrenceNotices.Add(new SeriousOccurrenceNotice
            {
                Id = demo.NoticeId, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, SeriousOccurrenceId = demo.Id,
                Summary = demo.NoticeSummary, ActionTaken = demo.NoticeActionTaken, PreparedAtUtc = reported.AddHours(2), PreparedByName = director,
            });
            foreach (var (kind, at, reference) in steps)
            {
                db.SeriousOccurrenceSteps.Add(new SeriousOccurrenceStep
                {
                    Id = DemoData.OccurrenceStepId(index, kind), OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId,
                    SeriousOccurrenceId = demo.Id, Kind = kind, DoneAtUtc = at, Reference = reference, RecordedAtUtc = at, RecordedByName = director,
                });
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var drillIds = Enumerable.Range(2, 5).Select(DemoData.DrillId).Append(DemoData.FireAlarmTestId).ToList();
        var drillsPresent = await db.SafetyDrills.Where(d => drillIds.Contains(d.Id)).Select(d => d.Id).ToListAsync(cancellationToken);
        foreach (var monthsAgo in Enumerable.Range(2, 5).Where(m => !drillsPresent.Contains(DemoData.DrillId(m))))
        {
            var held = At(monthStart.AddMonths(-monthsAgo).AddDays(9), new TimeOnly(10, 15));
            db.SafetyDrills.Add(new SafetyDrill
            {
                Id = DemoData.DrillId(monthsAgo), OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, Kind = SafetyDrillKind.FireDrill,
                HeldAtUtc = held, DurationSeconds = 150 + (monthsAgo * 7), ChildrenCount = 14, StaffCount = 5, RecordedAtUtc = held.AddHours(1), RecordedByName = director,
            });
        }
        if (!drillsPresent.Contains(DemoData.FireAlarmTestId))
        {
            var tested = At(monthStart.AddMonths(-2).AddDays(2), new TimeOnly(16, 0));
            db.SafetyDrills.Add(new SafetyDrill
            {
                Id = DemoData.FireAlarmTestId, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, Kind = SafetyDrillKind.FireAlarmTest,
                HeldAtUtc = tested, Notes = "Yearly inspection by the alarm company; all devices sounded.", RecordedAtUtc = tested.AddHours(1), RecordedByName = director,
            });
        }
        await db.SaveChangesAsync(cancellationToken);

        var gateDay = today.AddDays(-DemoData.Occurrences[0].DaysAgo);
        if (!await db.Hazards.AnyAsync(h => h.Id == DemoData.GateHazardId, cancellationToken))
        {
            db.Hazards.Add(new Hazard
            {
                Id = DemoData.GateHazardId, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId,
                Location = "Outdoor play space, north gate", Description = "The gate's latch doesn't always close on its own.",
                Steps = "A staff member stays at the gate during outdoor play until a self-closing latch is fitted; the latch is ordered.",
                FoundOn = gateDay, RecordedAtUtc = At(gateDay, new TimeOnly(15, 0)), RecordedByName = director,
            });
        }
        if (!await db.Hazards.AnyAsync(h => h.Id == DemoData.CupboardHazardId, cancellationToken))
        {
            var found = today.AddDays(-30);
            db.Hazards.Add(new Hazard
            {
                Id = DemoData.CupboardHazardId, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId,
                Location = "Kitchen", Description = "Cleaning products were in the unlocked cupboard under the sink.",
                Steps = "Moved to the locked cabinet.", IsCommon = true,
                FoundOn = found, RecordedAtUtc = At(found, new TimeOnly(9, 0)), RecordedByName = director,
            });
            db.HazardSteps.Add(new HazardStep
            {
                Id = DemoData.CupboardRemovedId, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, HazardId = DemoData.CupboardHazardId,
                Kind = HazardStepKind.Removed, Note = "Everything is in the locked cabinet; staff reminded at the team meeting.",
                RecordedAtUtc = At(found, new TimeOnly(9, 30)), RecordedByName = director,
            });
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// What the 3.6 inspection checklist needs (Milestone 3.6, task 4): Aria's unsigned incident
    /// report, Isla's nap with a gap in its sleep checks, and a month of Busy Bees for the room
    /// records pack (<see cref="DemoData.PackChildren"/>). Each row is added once, by its id; days
    /// count from the day the demo data is first made, at the centre.
    /// </summary>
    private async Task SeedInspectionAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var zoneId = await db.Centres.Where(c => c.Id == DemoData.CentreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        var zone = CentreTime.Zone(zoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        DateTimeOffset At(DateOnly day, int hour, int minute) => new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), zone), TimeSpan.Zero);
        var day = today.AddDays(-DemoData.InspectionDaysAgo);
        var org = DemoData.OrganisationId;
        var centre = DemoData.CentreId;

        if (!await db.Incidents.AnyAsync(i => i.Id == DemoData.UnsignedIncidentId, cancellationToken))
        {
            db.Incidents.Add(new Incident
            {
                Id = DemoData.UnsignedIncidentId, OrganisationId = org, CentreId = centre, ChildId = DemoData.Aria.Id,
                OccurredAtUtc = At(day, 10, 30), Location = "Playground", WhatHappened = "Aria tripped on the edge of the sandbox and fell forward.",
                Injury = "A small scrape on her left knee.", FirstAid = "Washed with water and covered with a bandage.", WhoWasTold = "Grace Mensah",
                RecordedAtUtc = At(day, 10, 40), RecordedByName = "Liam Fraser", FamilyEmailedAtUtc = At(day, 10, 40), FamilyEmailCount = 0,
            });
        }

        var sleepIds = Enumerable.Range(0, 6).Select(DemoData.SleepRecordId).ToList();
        var attendancePresent = await db.AttendanceEvents.Where(e => sleepIds.Contains(e.Id)).Select(e => e.Id).ToListAsync(cancellationToken);
        var entriesPresent = await db.ReportEntries.Where(e => sleepIds.Contains(e.Id)).Select(e => e.Id).ToListAsync(cancellationToken);
        var isla = DemoData.Isla.Id;
        void Attendance(Guid id, AttendanceKind kind, Guid childId, Guid? roomId, DateTimeOffset at, ICollection<Guid> present)
        {
            if (!present.Contains(id))
            {
                db.AttendanceEvents.Add(new AttendanceEvent
                {
                    Id = id, OrganisationId = org, CentreId = centre, Kind = kind, ChildId = childId, RoomId = roomId, OccurredAtUtc = at, ReceivedAtUtc = at,
                });
            }
        }
        void Entry(ReportEntry entry, ICollection<Guid> present)
        {
            if (!present.Contains(entry.Id))
            {
                entry.OrganisationId = org;
                entry.CentreId = centre;
                entry.ReceivedAtUtc = entry.OccurredAtUtc;
                db.ReportEntries.Add(entry);
            }
        }
        Attendance(DemoData.SleepRecordId(0), AttendanceKind.ChildCheckedIn, isla, DemoData.InfantRoom.Id, At(day, 8, 0), attendancePresent);
        Entry(new ReportEntry
        {
            Id = DemoData.SleepRecordId(1), ChildId = isla, Kind = ReportEntryKind.Nap,
            StartedAtUtc = At(day, 12, 30), EndedAtUtc = At(day, 13, 50), OccurredAtUtc = At(day, 13, 50),
        }, entriesPresent);
        var checks = new[] { (12, 45), (13, 0), (13, 40) };
        for (var index = 0; index < checks.Length; index++)
        {
            Entry(new ReportEntry
            {
                Id = DemoData.SleepRecordId(2 + index), ChildId = isla, Kind = ReportEntryKind.SleepCheck, Position = SleepPosition.Back,
                OccurredAtUtc = At(day, checks[index].Item1, checks[index].Item2),
            }, entriesPresent);
        }
        Attendance(DemoData.SleepRecordId(5), AttendanceKind.ChildCheckedOut, isla, null, At(day, 16, 0), attendancePresent);
        await db.SaveChangesAsync(cancellationToken);

        // The month before: every weekday, Aria and Olivia in Busy Bees.
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var weekdays = Enumerable.Range(0, first.AddMonths(1).DayNumber - first.DayNumber)
            .Select(first.AddDays)
            .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            .ToList();
        var packIds = weekdays.SelectMany(d => Enumerable.Range(0, DemoData.PackChildren.Count)
            .SelectMany(c => Enumerable.Range(0, 4).Select(k => DemoData.PackRecordId(d.Day, c, k)))).ToList();
        var packAttendance = await db.AttendanceEvents.Where(e => packIds.Contains(e.Id)).Select(e => e.Id).ToListAsync(cancellationToken);
        var packEntries = await db.ReportEntries.Where(e => packIds.Contains(e.Id)).Select(e => e.Id).ToListAsync(cancellationToken);
        string[] lunches = ["Pasta with tomato sauce", "Chicken and rice", "Lentil soup and bread", "Fish, potatoes and peas", "Vegetable stir-fry with noodles"];
        foreach (var weekday in weekdays)
        {
            for (var c = 0; c < DemoData.PackChildren.Count; c++)
            {
                var child = DemoData.PackChildren[c].Id;
                Attendance(DemoData.PackRecordId(weekday.Day, c, 0), AttendanceKind.ChildCheckedIn, child, DemoData.ToddlerRoom.Id, At(weekday, 8, c * 15), packAttendance);
                Attendance(DemoData.PackRecordId(weekday.Day, c, 1), AttendanceKind.ChildCheckedOut, child, null, At(weekday, 16, 30 + (c * 15)), packAttendance);
                Entry(new ReportEntry
                {
                    Id = DemoData.PackRecordId(weekday.Day, c, 2), ChildId = child, Kind = ReportEntryKind.Meal, Meal = MealKind.Lunch,
                    Text = lunches[(int)weekday.DayOfWeek - 1], Eaten = c == 0 ? AmountEaten.Most : AmountEaten.Half, OccurredAtUtc = At(weekday, 11, 50),
                }, packEntries);
                if (c == 0)
                {
                    Entry(new ReportEntry
                    {
                        Id = DemoData.PackRecordId(weekday.Day, c, 3), ChildId = child, Kind = ReportEntryKind.Nap,
                        StartedAtUtc = At(weekday, 12, 45), EndedAtUtc = At(weekday, 14, 15), OccurredAtUtc = At(weekday, 14, 15),
                    }, packEntries);
                }
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The demo centre's rooms and children, with a severe peanut allergy and a contact who may not
    /// pick up, so the children screens show both on a fresh database (Milestone 1.1, task 2).
    /// Each row is added only if its id is missing; rooms or children changed on screen are kept.
    /// </summary>
    /// <summary>
    /// The demo organisation's other centres, each with a room and its children, and the regional
    /// manager of Sunrise Main Street and Sunrise Lakeshore (Milestone 4.3, task 4). Only what is
    /// missing is added: a centre renamed or a child moved during a walkthrough is left as it is.
    /// Returns 1 when the regional manager's login was added.
    /// </summary>
    private async Task<int> SeedMoreCentresAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        foreach (var centre in DemoData.MoreCentres)
        {
            if (await db.Centres.FindAsync([centre.Id], cancellationToken) is null)
            {
                db.Centres.Add(new Centre
                {
                    Id = centre.Id, OrganisationId = DemoData.OrganisationId, Name = centre.Name,
                    OpensAt = DemoData.OpensAt, ClosesAt = DemoData.ClosesAt, CreatedAtUtc = now,
                });
            }
            if (await db.Rooms.FindAsync([centre.Room.Id], cancellationToken) is null)
            {
                db.Rooms.Add(new Room
                {
                    Id = centre.Room.Id, OrganisationId = DemoData.OrganisationId, CentreId = centre.Id, Name = centre.Room.Name,
                    AgeGroup = centre.Room.AgeGroup, LicensedCapacity = centre.Room.LicensedCapacity, CreatedAtUtc = now,
                });
            }
            await db.SaveChangesAsync(cancellationToken);
            foreach (var child in centre.Children)
            {
                if (await db.Children.FindAsync([child.Id], cancellationToken) is null)
                {
                    db.Children.Add(new Child
                    {
                        Id = child.Id, OrganisationId = DemoData.OrganisationId, CentreId = centre.Id, RoomId = child.RoomId,
                        FirstName = child.FirstName, LastName = child.LastName, DateOfBirth = today.AddMonths(-child.AgeInMonths),
                        StartDate = today.AddMonths(-6), CreatedAtUtc = now,
                    });
                }
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        var login = DemoData.RegionalManager;
        var added = 0;
        var user = await userManager.FindByEmailAsync(login.Email);
        if (user is null)
        {
            user = new AlagaUser { UserName = login.Email, Email = login.Email, EmailConfirmed = true, DisplayName = login.DisplayName, CreatedAtUtc = now };
            var result = await userManager.CreateAsync(user, DemoData.Password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create test login {login.Email}: {string.Join(" ", result.Errors.Select(e => e.Description))}");
            }
            added++;
        }
        foreach (var centreId in DemoData.RegionalManagerCentres)
        {
            if (!await db.RoleAssignments.AnyAsync(
                    r => r.UserId == user.Id && r.Role == login.Role && r.OrganisationId == DemoData.OrganisationId && r.CentreId == centreId,
                    cancellationToken))
            {
                db.RoleAssignments.Add(new RoleAssignment
                {
                    UserId = user.Id, Role = login.Role, OrganisationId = DemoData.OrganisationId, CentreId = centreId, CreatedAtUtc = now,
                });
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        return added;
    }

    /// <summary>
    /// Milestone 4.4, task 6: a parent whose account is in French, as Chloe Gagnon's guardian at the
    /// English-speaking demo centre. A language someone changed on staging is kept.
    /// </summary>
    private async Task<int> SeedFrenchParentAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var login = DemoData.FrenchParent;
        var added = 0;
        var user = await userManager.FindByEmailAsync(login.Email);
        if (user is null)
        {
            user = new AlagaUser
            {
                UserName = login.Email, Email = login.Email, EmailConfirmed = true, DisplayName = login.DisplayName,
                Language = DemoData.FrenchParentLanguage, CreatedAtUtc = now,
            };
            var result = await userManager.CreateAsync(user, DemoData.Password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create test login {login.Email}: {string.Join(" ", result.Errors.Select(e => e.Description))}");
            }
            added++;
        }
        if (!await db.RoleAssignments.AnyAsync(
                r => r.UserId == user.Id && r.Role == login.Role && r.OrganisationId == DemoData.OrganisationId && r.CentreId == DemoData.CentreId,
                cancellationToken))
        {
            db.RoleAssignments.Add(new RoleAssignment
            {
                UserId = user.Id, Role = login.Role, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, CreatedAtUtc = now,
            });
        }
        if (!await db.Contacts.AnyAsync(c => c.Id == DemoData.FrenchParentContactId, cancellationToken)
            && await db.Children.AnyAsync(c => c.Id == DemoData.Chloe.Id, cancellationToken))
        {
            db.Contacts.Add(new Contact
            {
                Id = DemoData.FrenchParentContactId, OrganisationId = DemoData.OrganisationId, FullName = login.DisplayName,
                Phone = "514-555-0123", Email = login.Email, UserId = user.Id, CreatedAtUtc = now,
            });
            db.ChildContacts.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = DemoData.OrganisationId, ChildId = DemoData.Chloe.Id, ContactId = DemoData.FrenchParentContactId,
                Relationship = "Mother", IsGuardian = true, IsEmergencyContact = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        return added;
    }

    /// <summary>The demo's support person (Milestone 4.5, task 1): an account on the support staff, with no role.</summary>
    private async Task<int> SeedSupportStaffAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var added = 0;
        var user = await userManager.FindByEmailAsync(DemoData.SupportEmail);
        if (user is null)
        {
            user = new AlagaUser
            {
                UserName = DemoData.SupportEmail, Email = DemoData.SupportEmail, EmailConfirmed = true,
                DisplayName = DemoData.SupportName, CreatedAtUtc = now,
            };
            var result = await userManager.CreateAsync(user, DemoData.Password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create test login {DemoData.SupportEmail}: {string.Join(" ", result.Errors.Select(e => e.Description))}");
            }
            added++;
        }
        if (!await db.SupportStaff.AnyAsync(s => s.UserId == user.Id, cancellationToken))
        {
            db.SupportStaff.Add(new SupportStaffMember { UserId = user.Id, AddedAtUtc = now });
            await db.SaveChangesAsync(cancellationToken);
        }
        return added;
    }

    private async Task SeedRoomsAndChildrenAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        foreach (var room in DemoData.Rooms)
        {
            if (await db.Rooms.FindAsync([room.Id], cancellationToken) is null)
            {
                db.Rooms.Add(new Room
                {
                    Id = room.Id,
                    OrganisationId = DemoData.OrganisationId,
                    CentreId = DemoData.CentreId,
                    Name = room.Name,
                    AgeGroup = room.AgeGroup,
                    LicensedCapacity = room.LicensedCapacity,
                    CreatedAtUtc = now,
                });
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        foreach (var child in DemoData.Children)
        {
            if (await db.Children.FindAsync([child.Id], cancellationToken) is null)
            {
                db.Children.Add(new Child
                {
                    Id = child.Id,
                    OrganisationId = DemoData.OrganisationId,
                    CentreId = DemoData.CentreId,
                    RoomId = await db.Rooms.AnyAsync(r => r.Id == child.RoomId, cancellationToken) ? child.RoomId : null,
                    FirstName = child.FirstName,
                    LastName = child.LastName,
                    DateOfBirth = today.AddMonths(-child.AgeInMonths),
                    StartDate = today.AddMonths(-6),
                    CreatedAtUtc = now,
                });
            }
        }
        await db.SaveChangesAsync(cancellationToken);

        AddAlertIfMissing(DemoData.MayaPeanutAllergyId, DemoData.Maya.Id, HealthAlertKind.Allergy, "Peanuts", isSevere: true,
            "Anaphylactic. EpiPen in the red bag on the Busy Bees coat hook; call 911, then her mother.");
        AddAlertIfMissing(DemoData.NoahAsthmaId, DemoData.Noah.Id, HealthAlertKind.MedicalCondition, "Asthma", isSevere: false,
            "Blue inhaler in his cubby before outdoor play if he is wheezing.");

        var parent = await db.Users.SingleOrDefaultAsync(u => u.Email == "parent@demo.alaga.test", cancellationToken);
        AddContactIfMissing(DemoData.DemoParentContactId, "Demo Parent", "416-555-0101", parent?.Email, parent?.Id,
            DemoData.Maya.Id, "Mother", isGuardian: true, isEmergencyContact: true, PickupPermission.MayPickUp, note: null);
        AddContactIfMissing(DemoData.RestrictedContactId, DemoData.RestrictedContactName, null, null, null,
            DemoData.Maya.Id, "Father", isGuardian: true, isEmergencyContact: false, PickupPermission.MayNotPickUp,
            "Court order of March 3, 2026 (demo). Copy in the office file. Call the director if he arrives.");
        AddContactIfMissing(DemoData.GrandmotherContactId, "Grace Okafor", "647-555-0144", null, null,
            DemoData.Leo.Id, "Grandmother", isGuardian: false, isEmergencyContact: true, PickupPermission.MayPickUp, note: null);
        await db.SaveChangesAsync(cancellationToken);

        // Photo consent (Milestone 1.4, task 5): only for a child with no answer at all, so an
        // answer recorded during a walkthrough is never added to.
        var answered = await db.PhotoConsents
            .Where(c => c.OrganisationId == DemoData.OrganisationId)
            .Select(c => c.ChildId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var existing = await db.Children.Where(c => c.CentreId == DemoData.CentreId).Select(c => c.Id).ToListAsync(cancellationToken);
        foreach (var child in DemoData.Children.Where(c => existing.Contains(c.Id) && !answered.Contains(c.Id)))
        {
            if (DemoData.PhotoConsentOf(child) is not { } answer)
            {
                continue;
            }
            db.PhotoConsents.Add(new PhotoConsent
            {
                Id = Guid.NewGuid(),
                OrganisationId = DemoData.OrganisationId,
                ChildId = child.Id,
                IsGiven = answer.IsGiven,
                GivenBy = answer.GivenBy,
                RecordedAtUtc = now,
            });
        }
        await db.SaveChangesAsync(cancellationToken);

        // Immunization (Milestone 2.6, task 3): only for a child with no record at all, as for photo consent.
        var recorded = await db.ImmunizationRecords
            .Where(r => r.OrganisationId == DemoData.OrganisationId)
            .Select(r => r.ChildId)
            .Distinct()
            .ToListAsync(cancellationToken);
        foreach (var child in DemoData.Children.Where(c => existing.Contains(c.Id) && !recorded.Contains(c.Id)))
        {
            var (status, receivedOn, nextDueOn) = DemoData.ImmunizationOf(child, today);
            db.ImmunizationRecords.Add(new ImmunizationRecord
            {
                Id = Guid.NewGuid(),
                OrganisationId = DemoData.OrganisationId,
                ChildId = child.Id,
                Status = status,
                ReceivedOn = receivedOn,
                NextDueOn = nextDueOn,
                RecordedAtUtc = now,
                RecordedByName = "Demo data",
            });
        }
        await db.SaveChangesAsync(cancellationToken);

        // Observations (Milestone 3.1, task 5): each one once, by its id, when its children are there.
        var observed = await db.Observations
            .Where(o => o.OrganisationId == DemoData.OrganisationId)
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);
        foreach (var demo in DemoData.Observations.Where(o => !observed.Contains(o.Id) && o.Children.All(c => existing.Contains(c.Id))))
        {
            var observation = new Observation
            {
                Id = demo.Id,
                OrganisationId = DemoData.OrganisationId,
                CentreId = DemoData.CentreId,
                ObservedOn = today.AddDays(-demo.DaysAgo),
                Text = demo.Text,
                Foundations = demo.Foundations,
                SharedWithFamily = demo.SharedWithFamily,
                RecordedAtUtc = now,
                RecordedByName = "Demo data",
            };
            observation.Children.AddRange(demo.Children.Select(c => new ObservationChild
            {
                Id = Guid.NewGuid(), OrganisationId = DemoData.OrganisationId, ObservationId = demo.Id, ChildId = c.Id,
            }));
            db.Observations.Add(observation);
        }
        await db.SaveChangesAsync(cancellationToken);

        // Busy Bees' plan for next week (Milestone 3.2, task 3): each activity once, by its id.
        var planned = await db.PlannedActivities
            .Where(a => a.OrganisationId == DemoData.OrganisationId)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);
        if (await db.Rooms.AnyAsync(r => r.Id == DemoData.ToddlerRoom.Id, cancellationToken))
        {
            // Next week at the centre, in its own time zone, as the planner shows it.
            var zone = await db.Centres.Where(c => c.Id == DemoData.CentreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
            var local = CentreTime.DayAt(now, zone);
            var nextMonday = local.AddDays(7 - (((int)local.DayOfWeek + 6) % 7));
            foreach (var demo in DemoData.PlannedActivities.Where(a => !planned.Contains(a.Id)))
            {
                db.PlannedActivities.Add(new PlannedActivity
                {
                    Id = demo.Id,
                    OrganisationId = DemoData.OrganisationId,
                    CentreId = DemoData.CentreId,
                    RoomId = DemoData.ToddlerRoom.Id,
                    Day = nextMonday.AddDays(demo.Weekday),
                    Title = demo.Title,
                    Description = demo.Description,
                    Foundations = demo.Foundations,
                    PlannedAtUtc = now,
                    PlannedByName = "Demo data",
                });
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        void AddAlertIfMissing(Guid id, Guid childId, HealthAlertKind kind, string name, bool isSevere, string instructions)
        {
            if (db.HealthAlerts.Any(a => a.Id == id) || !db.Children.Any(c => c.Id == childId))
            {
                return;
            }
            db.HealthAlerts.Add(new HealthAlert
            {
                Id = id,
                OrganisationId = DemoData.OrganisationId,
                ChildId = childId,
                Kind = kind,
                Name = name,
                IsSevere = isSevere,
                Instructions = instructions,
                CreatedAtUtc = now,
            });
        }

        void AddContactIfMissing(
            Guid id, string fullName, string? phone, string? email, Guid? userId,
            Guid childId, string relationship, bool isGuardian, bool isEmergencyContact, PickupPermission pickup, string? note)
        {
            if (db.Contacts.Any(c => c.Id == id) || !db.Children.Any(c => c.Id == childId))
            {
                return;
            }
            db.Contacts.Add(new Contact
            {
                Id = id,
                OrganisationId = DemoData.OrganisationId,
                FullName = fullName,
                Phone = phone,
                Email = email,
                UserId = userId,
                CreatedAtUtc = now,
            });
            db.ChildContacts.Add(new ChildContact
            {
                Id = Guid.NewGuid(),
                OrganisationId = DemoData.OrganisationId,
                ChildId = childId,
                ContactId = id,
                Relationship = relationship,
                IsGuardian = isGuardian,
                IsEmergencyContact = isEmergencyContact,
                Pickup = pickup,
                PickupNote = note,
                CreatedAtUtc = now,
            });
        }
    }
}
