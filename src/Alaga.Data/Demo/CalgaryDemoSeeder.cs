using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data.Demo;

/// <summary>
/// Adds <see cref="CalgaryDemoData"/> to a centre <see cref="DemoDataSeeder"/> has made. Like the rest
/// of the demo data it only adds what is missing, by id, and never changes or removes anything. Each
/// start also fills the open days since the first of last month that have no attendance and no punches
/// at all, and the weeks from then to next week that have no shift, so the demo has a full month to
/// show whenever it is opened. A day someone used the centre on is left as they left it.
/// </summary>
internal sealed class CalgaryDemoSeeder(AlagaDbContext db, TimeProvider timeProvider)
{
    private const string RecordedBy = "Demo data";

    private const string Director = "Calgary Director";

    private static readonly Guid Organisation = CalgaryDemoData.OrganisationId;

    private static readonly Guid Centre = CalgaryDemoData.CentreId;

    private static readonly PasswordHasher<StaffMember> PinHasher = new();

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var centre = await db.Centres.SingleAsync(c => c.Id == Centre, cancellationToken);
        if (string.IsNullOrWhiteSpace(centre.WaitlistPolicy))
        {
            centre.WaitlistPolicy = CalgaryDemoData.WaitlistPolicy;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = timeProvider.GetUtcNow();
        var today = CentreTime.DayAt(now, centre.TimeZoneId);
        // Ages and days count from the day the centre was made, so what is added later still fits the rest.
        var madeOn = CentreTime.DayAt(centre.CreatedAtUtc, centre.TimeZoneId);
        DateTimeOffset At(DateOnly day, TimeOnly time) => new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), zone), TimeSpan.Zero);

        await SeedChildrenAsync(madeOn, now, cancellationToken);
        await SeedStaffAsync(madeOn, now, cancellationToken);
        await SeedProgramAsync(madeOn, now, At, cancellationToken);
        await SeedSafetyAsync(madeOn, today, At, cancellationToken);
        await SeedScheduleAsync(madeOn, today, now, cancellationToken);
        await SeedDaysAsync(madeOn, today, At, cancellationToken);
    }

    /// <summary>The rooms, the children in them, the people on each child's file, and what the centre knows about each child.</summary>
    private async Task SeedChildrenAsync(DateOnly madeOn, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await AddMissingAsync(CalgaryDemoData.Rooms.Select(r => new Room
        {
            Id = r.Id, OrganisationId = Organisation, CentreId = Centre, Name = r.Name, AgeGroup = r.AgeGroup, LicensedCapacity = r.LicensedCapacity,
            RestPeriodStartsAt = CalgaryDemoData.RestPeriodOf(r)?.StartsAt, RestPeriodMinutes = CalgaryDemoData.RestPeriodOf(r)?.Minutes,
            SleepCheckMinutes = CalgaryDemoData.SleepCheckMinutesOf(r), CreatedAtUtc = now,
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Children.Select(c => new Child
        {
            Id = c.Id, OrganisationId = Organisation, CentreId = Centre, RoomId = c.Room.Id, FirstName = c.FirstName, LastName = c.LastName,
            DateOfBirth = madeOn.AddMonths(-c.AgeInMonths), StartDate = madeOn.AddMonths(-c.StartedMonthsAgo), CreatedAtUtc = now,
        }), cancellationToken);

        var parentEmail = CalgaryDemoData.Logins.Single(l => l.Role == Role.Parent).Email;
        var parentId = await db.Users.Where(u => u.Email == parentEmail).Select(u => (Guid?)u.Id).SingleOrDefaultAsync(cancellationToken);
        var contacts = new List<Contact>();
        var links = new List<ChildContact>();
        void Add(CalgaryDemoData.CalgaryChild child, int which, Guid contactId, string name, string relationship, string? phone, PickupPermission pickup, string? note = null)
        {
            var isDemoParent = child == CalgaryDemoData.Poppy && which == 0;
            contacts.Add(new Contact
            {
                Id = contactId, OrganisationId = Organisation, FullName = name, Phone = phone,
                Email = isDemoParent ? parentEmail : null, UserId = isDemoParent ? parentId : null, CreatedAtUtc = now,
            });
            links.Add(new ChildContact
            {
                Id = CalgaryDemoData.ChildContactId(child, which), OrganisationId = Organisation, ChildId = child.Id, ContactId = contactId,
                Relationship = relationship, IsGuardian = which != 1, IsEmergencyContact = which == 1, Pickup = pickup, PickupNote = note, CreatedAtUtc = now,
            });
        }
        foreach (var child in CalgaryDemoData.Children)
        {
            Add(child, 0, child.GuardianId, child.Guardian.Name, child.Guardian.Is, CalgaryDemoData.GuardianPhone(child), PickupPermission.MayPickUp);
            if (child.Emergency is { } emergency)
            {
                Add(child, 1, child.EmergencyId, emergency.Name, emergency.Is, CalgaryDemoData.EmergencyPhone(child), PickupPermission.MayPickUp);
            }
        }
        Add(CalgaryDemoData.Theo, 2, CalgaryDemoData.RestrictedContactId, CalgaryDemoData.RestrictedContactName, "Father", null, PickupPermission.MayNotPickUp,
            "Court order of May 12, 2026 (demo). Copy in the office file. Call the director if he arrives.");
        await AddMissingAsync(contacts, cancellationToken);
        await AddMissingAsync(links, cancellationToken);

        await AddMissingAsync(
        [
            new HealthAlert
            {
                Id = CalgaryDemoData.AnikaAllergyId, OrganisationId = Organisation, ChildId = CalgaryDemoData.Anika.Id, Kind = HealthAlertKind.Allergy,
                Name = "Tree nuts", IsSevere = true, Instructions = "Anaphylactic. EpiPen in the red bag by the Foxes door; call 911, then her mother.", CreatedAtUtc = now,
            },
            new HealthAlert
            {
                Id = CalgaryDemoData.OscarAsthmaId, OrganisationId = Organisation, ChildId = CalgaryDemoData.Oscar.Id, Kind = HealthAlertKind.MedicalCondition,
                Name = "Asthma", IsSevere = false, Instructions = "Blue inhaler in his cubby, two puffs if he is wheezing.", CreatedAtUtc = now,
            },
        ], cancellationToken);

        await AddMissingAsync(CalgaryDemoData.Children.Select(c =>
        {
            var week = new ChildSchedule
            {
                Id = CalgaryDemoData.UsualWeekId(c), OrganisationId = Organisation, ChildId = c.Id, StartsOn = madeOn.AddMonths(-c.StartedMonthsAgo),
                RecordedAtUtc = now, RecordedByName = RecordedBy,
            };
            foreach (var day in Enum.GetValues<DayOfWeek>().Where(c.ComesOn))
            {
                week.Set(day, (c.Arrives, c.Leaves));
            }
            return week;
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Children.Select(c => new ImmunizationRecord
        {
            Id = CalgaryDemoData.ImmunizationId(c), OrganisationId = Organisation, ChildId = c.Id, Status = ImmunizationStatus.Record,
            ReceivedOn = madeOn.AddMonths(-c.StartedMonthsAgo), NextDueOn = madeOn.AddDays(60 + (c.Number * 9)), RecordedAtUtc = now, RecordedByName = RecordedBy,
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Children.Select(c => new PhotoConsent
        {
            Id = CalgaryDemoData.PhotoConsentId(c), OrganisationId = Organisation, ChildId = c.Id, IsGiven = true,
            GivenBy = $"{c.Guardian.Name}, on the enrolment form", RecordedAtUtc = now,
        }), cancellationToken);
    }

    /// <summary>
    /// The staff with their credentials, and what the monthly claim asks about them. A PIN is set where
    /// there is none, so one removed on Tablets comes back at the next start.
    /// </summary>
    private async Task SeedStaffAsync(DateOnly madeOn, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await AddMissingAsync(CalgaryDemoData.Staff.Select(s => new StaffMember
        {
            Id = s.Id, OrganisationId = Organisation, CentreId = Centre, FullName = s.FullName, Kind = s.Kind, Qualification = s.Qualification,
            QualificationReference = s.Certificate, StandsInForSupervisor = s.StandsInForSupervisor, StartDate = madeOn.AddDays(-s.StartedDaysAgo), CreatedAtUtc = now,
        }), cancellationToken);
        var pins = CalgaryDemoData.Staff.Where(s => s.Pin is not null).ToDictionary(s => s.Id, s => s.Pin!);
        var withoutPin = await db.Staff.Where(s => pins.Keys.Contains(s.Id) && s.PinHash == null).ToListAsync(cancellationToken);
        foreach (var member in withoutPin)
        {
            member.PinHash = PinHasher.HashPassword(member, pins[member.Id]);
        }
        await db.SaveChangesAsync(cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Credentials.Select(c => new StaffCredential
        {
            Id = c.Id, OrganisationId = Organisation, StaffMemberId = c.Staff.Id, Kind = c.Kind, IssuedOn = madeOn.AddDays(-c.IssuedDaysAgo),
            ExpiresOn = c.ExpiresInDays is { } days ? madeOn.AddDays(days) : null, Reference = c.Reference, RecordedAtUtc = now, RecordedByName = RecordedBy,
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Wages.Select(w => new StaffWage
        {
            Id = w.Id, OrganisationId = Organisation, StaffMemberId = w.Staff.Id, StartsOn = w.StartsOn(madeOn), HourlyRate = w.HourlyRate,
            IsSalaried = w.IsSalaried, RecordedAtUtc = now, RecordedByName = RecordedBy,
        }), cancellationToken);
        await AddMissingAsync(
        [
            new ClaimHours
            {
                Id = CalgaryDemoData.TalaMeetingId, OrganisationId = Organisation, CentreId = Centre, Month = CalgaryDemoData.LastMonth(madeOn),
                Kind = ClaimHoursKind.Childcare, StaffMemberId = CalgaryDemoData.Tala.Id, Minutes = CalgaryDemoData.TalaMeetingMinutes,
                Reason = "Paid staff meeting after closing, 6:00 to 7:30 PM", RecordedAtUtc = now, RecordedByName = Director,
            },
        ], cancellationToken);
    }

    /// <summary>Observations, two rooms' plans for the week after, and the waitlist.</summary>
    private async Task SeedProgramAsync(DateOnly madeOn, DateTimeOffset now, Func<DateOnly, TimeOnly, DateTimeOffset> at, CancellationToken cancellationToken)
    {
        await AddMissingAsync(CalgaryDemoData.Observations.Select(o =>
        {
            var observation = new Observation
            {
                Id = o.Id, OrganisationId = Organisation, CentreId = Centre, ObservedOn = o.ObservedOn(madeOn), Text = o.Text,
                Foundations = o.Goals, SharedWithFamily = o.SharedWithFamily, RecordedAtUtc = now, RecordedByName = RecordedBy,
            };
            observation.Children.AddRange(o.Children.Select(c => new ObservationChild
            {
                Id = Guid.NewGuid(), OrganisationId = Organisation, ObservationId = o.Id, ChildId = c.Id,
            }));
            return observation;
        }), cancellationToken);
        var nextMonday = CalgaryDemoData.Monday(madeOn).AddDays(7);
        await AddMissingAsync(CalgaryDemoData.PlannedActivities.Select(a => new PlannedActivity
        {
            Id = a.Id, OrganisationId = Organisation, CentreId = Centre, RoomId = a.Room.Id, Day = nextMonday.AddDays(a.Weekday),
            Title = a.Title, Description = a.Description, Foundations = a.Goals, PlannedAtUtc = now, PlannedByName = RecordedBy,
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Waitlist.Select(i => new Inquiry
        {
            Id = i.Id, OrganisationId = Organisation, CentreId = Centre, ChildFirstName = i.FirstName, ChildLastName = i.LastName,
            ChildDateOfBirth = madeOn.AddMonths(-i.AgeInMonths), WantedStartDate = madeOn.AddMonths(i.StartsInMonths), Days = CareDays.Weekdays,
            Program = i.Program, ParentName = i.Parent, ParentEmail = i.Email, Notes = i.Notes, Priority = i.Priority, ReceivedAtUtc = at(madeOn.AddDays(-i.AskedDaysAgo), new(19, 40)),
        }), cancellationToken);
    }

    /// <summary>The incidents to report with what was done about each, and the last six months' fire drills.</summary>
    private async Task SeedSafetyAsync(DateOnly madeOn, DateOnly today, Func<DateOnly, TimeOnly, DateTimeOffset> at, CancellationToken cancellationToken)
    {
        var steps = new List<ReportableIncidentStep>();
        await AddMissingAsync(CalgaryDemoData.Incidents.Select(i =>
        {
            var day = CalgaryDemoData.OpenBefore(madeOn.AddDays(-i.DaysAgo));
            var occurred = at(day, i.At);
            steps.AddRange(i.Done.Select(d =>
            {
                var done = d.NextOpenDayAt is { } time ? at(CalgaryDemoData.OpenFrom(day.AddDays(1)), time) : occurred.AddMinutes(d.AfterMinutes);
                return new ReportableIncidentStep
                {
                    Id = i.StepId(d.Kind), OrganisationId = Organisation, CentreId = Centre, ReportableIncidentId = i.Id, Kind = d.Kind,
                    DoneAtUtc = done, Reference = d.Reference, Note = d.Note, RecordedAtUtc = done, RecordedByName = Director,
                };
            }));
            return new ReportableIncident
            {
                Id = i.Id, OrganisationId = Organisation, CentreId = Centre, Kind = i.Kind, OccurredAtUtc = occurred, AwareAtUtc = occurred,
                WhatHappened = i.WhatHappened, ActionTaken = i.ActionTaken, StartedAtUtc = occurred.AddMinutes(15), StartedByName = Director,
            };
        }), cancellationToken);
        await AddMissingAsync(steps, cancellationToken);

        var month = new DateOnly(today.Year, today.Month, 1);
        await AddMissingAsync(Enumerable.Range(1, CalgaryDemoData.DrillMonths).Select(ago =>
        {
            var held = CalgaryDemoData.OpenFrom(month.AddMonths(-ago).AddDays(9));
            return new SafetyDrill
            {
                Id = CalgaryDemoData.DrillId(held), OrganisationId = Organisation, CentreId = Centre, Kind = SafetyDrillKind.FireDrill,
                HeldAtUtc = at(held, new(10, 20)), DurationSeconds = 160 + (held.Month * 5), ChildrenCount = 19, StaffCount = 7,
                RecordedAtUtc = at(held, new(11, 0)), RecordedByName = Director,
            };
        }), cancellationToken);
    }

    /// <summary>
    /// The schedule from the first of last month, for the timesheets to compare with, to the end of next
    /// week, and Joy's request for a day off. A week with a shift in it is left alone. A holiday ahead is
    /// planned like any other weekday: Alaga doesn't know which days a centre is closed, so it would list
    /// every room as short of staff on one.
    /// </summary>
    private async Task SeedScheduleAsync(DateOnly madeOn, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var first = CalgaryDemoData.Monday(new DateOnly(today.Year, today.Month, 1).AddMonths(-1));
        var last = CalgaryDemoData.Monday(today).AddDays(7);
        var planned = (await db.StaffShifts.Where(s => s.CentreId == Centre && s.Day >= first).Select(s => s.Day).Distinct().ToListAsync(cancellationToken))
            .Select(CalgaryDemoData.Monday).ToHashSet();
        for (var monday = first; monday <= last; monday = monday.AddDays(7))
        {
            if (planned.Contains(monday))
            {
                continue;
            }
            foreach (var day in Enumerable.Range(0, 7).Select(monday.AddDays).Where(d => d >= today || CalgaryDemoData.IsOpen(d)))
            {
                db.StaffShifts.AddRange(CalgaryDemoData.PlannedOn(day, madeOn).Select(p => new StaffShift
                {
                    Id = p.Id, OrganisationId = Organisation, CentreId = Centre, StaffMemberId = p.Shift.Staff.Id, RoomId = p.Shift.Room?.Id, Day = day,
                    StartsAt = p.Shift.StartsAt, EndsAt = p.Shift.EndsAt, BreakMinutes = p.Shift.BreakMinutes, PlannedAtUtc = now, PlannedByName = RecordedBy,
                }));
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        var weekAfter = CalgaryDemoData.Monday(madeOn).AddDays(7);
        await AddMissingAsync(
        [
            new TimeOffRequest
            {
                Id = CalgaryDemoData.JoyTimeOffId, OrganisationId = Organisation, CentreId = Centre, StaffMemberId = CalgaryDemoData.Joy.Id,
                FirstDay = weekAfter.AddDays(4), LastDay = weekAfter.AddDays(4), Note = "Moving house", RequestedAtUtc = now,
                RequestedByName = CalgaryDemoData.Joy.FullName, State = TimeOffState.Requested,
            },
        ], cancellationToken);
    }

    /// <summary>
    /// Attendance, punches and Poppy's report for each open day from the first of last month to yesterday that has neither of the first two.
    /// Nothing is added for today, so the classroom tablet starts on an empty day.
    /// </summary>
    private async Task SeedDaysAsync(DateOnly madeOn, DateOnly today, Func<DateOnly, TimeOnly, DateTimeOffset> at, CancellationToken cancellationToken)
    {
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var from = at(first, TimeOnly.MinValue);
        var attended = await db.AttendanceEvents.Where(e => e.CentreId == Centre && e.OccurredAtUtc >= from).Select(e => e.OccurredAtUtc).ToListAsync(cancellationToken);
        var punched = await db.TimePunches.Where(p => p.CentreId == Centre && p.AtUtc >= from).Select(p => p.AtUtc).ToListAsync(cancellationToken);
        var used = attended.Concat(punched).Select(t => CentreTime.DayAt(t, CalgaryDemoData.TimeZoneId)).ToHashSet();
        for (var day = first; day < today; day = day.AddDays(1))
        {
            if (used.Contains(day))
            {
                continue;
            }
            db.AttendanceEvents.AddRange(CalgaryDemoData.AttendanceOn(day, madeOn).Select(e => new AttendanceEvent
            {
                Id = e.Id, OrganisationId = Organisation, CentreId = Centre, Kind = e.Kind, ChildId = e.Child?.Id, StaffMemberId = e.Staff?.Id, RoomId = e.Room?.Id,
                Note = e.Note, OccurredAtUtc = at(day, e.At), ReceivedAtUtc = at(day, e.At),
                PickedUpByContactId = e.Kind == AttendanceKind.ChildCheckedOut ? e.Child?.GuardianId : null,
            }));
            db.TimePunches.AddRange(CalgaryDemoData.PunchesOn(day, madeOn).Select(p => new TimePunch
            {
                Id = p.Id, OrganisationId = Organisation, CentreId = Centre, StaffMemberId = p.Staff.Id, Kind = p.Kind, AtUtc = at(day, p.At), RecordedByName = p.Staff.FullName,
            }));
            var report = CalgaryDemoData.ReportOn(day, madeOn).ToList();
            db.ReportEntries.AddRange(report.Select(e => new ReportEntry
            {
                Id = e.Id, OrganisationId = Organisation, CentreId = Centre, ChildId = e.Child.Id, Kind = e.Kind, Meal = e.Lunch is null ? null : MealKind.Lunch,
                Text = e.Lunch, Eaten = e.Eaten, Mood = e.Mood, StartedAtUtc = e.AsleepFrom is { } asleep ? at(day, asleep) : null,
                EndedAtUtc = e.AsleepFrom is null ? null : at(day, e.At), OccurredAtUtc = at(day, e.At), ReceivedAtUtc = at(day, e.At),
            }));
            // Sent when the centre closed, as the evening's send does.
            db.ReportSends.AddRange(report.GroupBy(e => e.Child).Select(r => new ReportSend
            {
                Id = CalgaryDemoData.ReportSentId(day, r.Key), OrganisationId = Organisation, CentreId = Centre, ChildId = r.Key.Id, Date = day,
                SentAtUtc = at(day, DemoData.ClosesAt), IsScheduled = true, EntryCount = r.Count(), EmailCount = 1,
            }));
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Adds the rows whose id isn't in the table yet.</summary>
    private async Task AddMissingAsync<T>(IEnumerable<T> rows, CancellationToken cancellationToken)
        where T : class, ITenantOwned
    {
        var wanted = rows.ToDictionary(r => db.Entry(r).Property<Guid>("Id").CurrentValue);
        var ids = wanted.Keys.ToList();
        var there = await db.Set<T>().Where(r => ids.Contains(EF.Property<Guid>(r, "Id"))).Select(r => EF.Property<Guid>(r, "Id")).ToListAsync(cancellationToken);
        db.AddRange(wanted.Where(w => !there.Contains(w.Key)).Select(w => w.Value));
        await db.SaveChangesAsync(cancellationToken);
    }
}
