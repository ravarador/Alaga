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
/// at all, the weeks from then to next week that have no shift, and the invoices of last month and this
/// one when there are none, so the demo has a full month to show whenever it is opened, and plans an
/// outing when none is to come. A day or a month someone used the centre in is left as they left it.
/// </summary>
internal sealed class CalgaryDemoSeeder(AlagaDbContext db, TimeProvider timeProvider)
{
    private const string RecordedBy = "Demo data";

    private const string Director = "Calgary Director";

    private const string Owner = "Calgary Owner";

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
        // Parents check their children in and out themselves here (gaps in the plan, task 3), unless
        // somebody has turned that on or off before.
        var centreId = Centre.ToString();
        if (!await db.AuditLog.AnyAsync(e => e.EntityType == nameof(Entities.Centre) && e.EntityId == centreId && e.Action == AuditAction.Modified
            && e.Changes.Contains(nameof(centre.ParentsCheckIn)), cancellationToken))
        {
            centre.ParentsCheckIn = true;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = timeProvider.GetUtcNow();
        var today = CentreTime.DayAt(now, centre.TimeZoneId);
        // Ages and days count from the day the centre was made, so what is added later still fits the rest.
        var madeOn = CentreTime.DayAt(centre.CreatedAtUtc, centre.TimeZoneId);
        DateTimeOffset At(DateOnly day, TimeOnly time) => new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), zone), TimeSpan.Zero);

        await SeedChildrenAsync(madeOn, today, now, cancellationToken);
        await SeedStaffAsync(madeOn, now, cancellationToken);
        await SeedCalendarAsync(today, now, cancellationToken);
        await SeedProgramAsync(madeOn, now, At, cancellationToken);
        await SeedSafetyAsync(madeOn, today, At, cancellationToken);
        await SeedScheduleAsync(madeOn, today, now, cancellationToken);
        await SeedDaysAsync(madeOn, today, At, cancellationToken);
        await SeedOutingsAsync(madeOn, today, now, cancellationToken);
        await SeedPlanAsync(today, now, cancellationToken);
        await SeedBillingAsync(centre, today, now, At, cancellationToken);
    }

    /// <summary>The rooms, the children in them, the people on each child's file, and what the centre knows about each child.</summary>
    private async Task SeedChildrenAsync(DateOnly madeOn, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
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

        ChildSchedule UsualWeek(CalgaryDemoData.CalgaryChild child, Guid id)
        {
            var week = new ChildSchedule
            {
                Id = id, OrganisationId = Organisation, ChildId = child.Id, StartsOn = madeOn.AddMonths(-child.StartedMonthsAgo),
                RecordedAtUtc = now, RecordedByName = RecordedBy,
            };
            foreach (var day in Enum.GetValues<DayOfWeek>().Where(child.ComesOn))
            {
                week.Set(day, child.Visits[0]);
                week.SetSecondVisit(day, child.Visits.Count > 1 ? child.Visits[1] : null);
            }
            return week;
        }
        await AddMissingAsync(CalgaryDemoData.Children.Select(c => UsualWeek(c, CalgaryDemoData.UsualWeekId(c))), cancellationToken);
        // A demo made when a day could hold one visit only has just the afternoon of these children, and
        // a recorded week never changes: it gets a new one, unless somebody has recorded one since.
        var beforeSchool = CalgaryDemoData.Children.Where(c => c.BeforeSchool).ToList();
        var theirIds = beforeSchool.Select(c => c.Id).ToList();
        var recorded = (await db.ChildSchedules.AsNoTracking().Where(s => theirIds.Contains(s.ChildId)).ToListAsync(cancellationToken)).ToLookup(s => s.ChildId);
        await AddMissingAsync(
            beforeSchool
                .Where(c => recorded[c.Id].ToList() is [var only] && only.Id == CalgaryDemoData.UsualWeekId(c) && only.SecondVisitOn(DayOfWeek.Monday) is null)
                .Select(c => UsualWeek(c, CalgaryDemoData.UsualWeekWithBothVisitsId(c))),
            cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Permissions.Select(p => new LeavingPermission
        {
            Id = p.Id, OrganisationId = Organisation, CentreId = Centre, ChildId = p.Child.Id, LeavesFor = p.LeavesFor, IsGiven = true, LeavesAt = p.LeavesAt,
            How = p.How, GivenBy = $"{p.Child.Guardian.Name}, on the enrolment form", RecordedAtUtc = now, RecordedByName = RecordedBy,
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Notices.Select(n =>
        {
            var day = CalgaryDemoData.Monday(today).AddDays(7 + n.Weekday);
            var isTheirPage = n.Heard == HeardBy.FamilyPage;
            return new AttendanceNotice
            {
                Id = n.Id, OrganisationId = Organisation, CentreId = Centre, ChildId = n.Child.Id, Kind = n.Kind, FirstDay = day, LastDay = day.AddDays(n.Days - 1),
                At = n.At, Reason = n.Reason, PersonName = n.Person?.Name, PersonRelationship = n.Person?.Relationship, PersonPhone = n.Person?.Phone,
                ToldBy = n.Child.Guardian.Name, Heard = n.Heard, RecordedAtUtc = now,
                RecordedByName = isTheirPage ? n.Child.Guardian.Name : Director, RecordedByUserId = isTheirPage ? parentId : null,
            };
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
    /// The staff with their credentials and their training on policies, and what the monthly claim asks about them. A PIN is set where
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
        await AddMissingAsync(CalgaryDemoData.Trainings.Select(t => new StaffTraining
        {
            Id = t.Id, OrganisationId = Organisation, CentreId = Centre, HeldOn = madeOn.AddDays(-t.DaysAgo), How = t.How,
            Policies = string.Join(' ', t.PolicyKeys), RecordedAtUtc = now, RecordedByName = RecordedBy,
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoData.Trainings.SelectMany(t => t.People.Select(p => new StaffTrainingPerson
        {
            Id = t.PersonId(p), OrganisationId = Organisation, CentreId = Centre, TrainingId = t.Id, StaffMemberId = p.Id,
        })), cancellationToken);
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
    /// week, and Joy's request for a day off. A week with a shift in it is left alone, and nobody works on a day
    /// the calendar has the centre closed. A holiday ahead that isn't in the calendar is planned like any other
    /// weekday, or the schedule would list every room as short of staff on it.
    /// </summary>
    private async Task SeedScheduleAsync(DateOnly madeOn, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var first = CalgaryDemoData.Monday(new DateOnly(today.Year, today.Month, 1).AddMonths(-1));
        var last = CalgaryDemoData.Monday(today).AddDays(7);
        var planned = (await db.StaffShifts.Where(s => s.CentreId == Centre && s.Day >= first).Select(s => s.Day).Distinct().ToListAsync(cancellationToken))
            .Select(CalgaryDemoData.Monday).ToHashSet();
        var closed = await ClosedDaysAsync(first, cancellationToken);
        for (var monday = first; monday <= last; monday = monday.AddDays(7))
        {
            if (planned.Contains(monday))
            {
                continue;
            }
            foreach (var day in Enumerable.Range(0, 7).Select(monday.AddDays).Where(d => (d >= today || CalgaryDemoData.IsOpen(d)) && !closed.Contains(d)))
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
        used.UnionWith(await ClosedDaysAsync(first, cancellationToken));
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
                PickedUpByContactId = e.Kind == AttendanceKind.ChildCheckedOut && e.LeftFor is null ? e.Child?.GuardianId : null, LeftFor = e.LeftFor,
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

    /// <summary>
    /// The price list, what each family is billed, and the invoices of last month and this one with what was
    /// paid. A centre whose price list somebody made by hand is left as it is, and so is a month that has an
    /// invoice.
    /// </summary>
    private async Task SeedBillingAsync(Centre centre, DateOnly today, DateTimeOffset now, Func<DateOnly, TimeOnly, DateTimeOffset> at, CancellationToken cancellationToken)
    {
        var fees = await db.CentreFees.Where(f => f.CentreId == Centre).ToDictionaryAsync(f => f.Id, f => f.RecordedAtUtc, cancellationToken);
        var isThere = fees.TryGetValue(CalgaryDemoBilling.FullTime.Id, out var recordedAt);
        if (!isThere && fees.Count > 0)
        {
            return;
        }
        // Not from the day the centre was made: one from before Alaga had invoices would have the first month's too late.
        var madeOn = isThere ? CentreTime.DayAt(recordedAt, centre.TimeZoneId) : today;
        var lastMonth = CalgaryDemoData.LastMonth(madeOn);
        if (string.IsNullOrWhiteSpace(centre.HowToPay))
        {
            centre.HowToPay = CalgaryDemoBilling.HowToPay;
        }
        await AddMissingAsync(CalgaryDemoBilling.Fees.Select(f =>
        {
            var fee = new CentreFee
            {
                Id = f.Id, OrganisationId = Organisation, CentreId = Centre, Kind = f.Kind, Name = f.Name, IsEachTime = f.IsEachTime, RecordedAtUtc = now, RecordedByName = RecordedBy,
            };
            fee.Prices.Add(new FeePrice
            {
                Id = f.PriceId, OrganisationId = Organisation, FeeId = f.Id, StartsOn = lastMonth, Amount = f.Price, RecordedAtUtc = now, RecordedByName = RecordedBy,
            });
            return fee;
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoBilling.Billings.Select(b => new ChildBilling
        {
            Id = b.Id, OrganisationId = Organisation, CentreId = Centre, ChildId = b.Child.Id, StartsOn = lastMonth, FeeId = b.Fee?.Id, OwnAmount = b.OwnAmount,
            Reason = b.Reason, RecordedAtUtc = now, RecordedByName = RecordedBy,
        }), cancellationToken);
        await AddMissingAsync(CalgaryDemoBilling.HotLunches.Select(c => new ServiceChoice
        {
            Id = CalgaryDemoBilling.HotLunchId(c), OrganisationId = Organisation, ChildId = c.Id, FeeId = CalgaryDemoBilling.HotLunch.Id, FirstMonth = lastMonth,
            AgreedByName = c.Guardian.Name, AgreedOn = lastMonth.AddDays(-12), RecordedAtUtc = now, RecordedByName = RecordedBy,
        }), cancellationToken);
        await AddMissingAsync(
        [
            new ChildSubsidy
            {
                Id = CalgaryDemoBilling.ZainabSubsidyId, OrganisationId = Organisation, ChildId = CalgaryDemoData.Zainab.Id, FirstMonth = lastMonth,
                LastMonth = lastMonth.AddMonths(CalgaryDemoBilling.ZainabSubsidyMonths - 1), Amount = CalgaryDemoBilling.ZainabSubsidy,
                Reference = CalgaryDemoBilling.ZainabSubsidyReference, RecordedAtUtc = now, RecordedByName = RecordedBy,
            },
        ], cancellationToken);
        await AddMissingAsync(CalgaryDemoBilling.Trips(madeOn).Select(t => new ChildCharge
        {
            Id = t.Id, OrganisationId = Organisation, CentreId = Centre, ChildId = t.Child.Id, Kind = ChargeKind.Service, FeeId = CalgaryDemoBilling.FieldTrip.Id,
            Note = t.Note, ChargedOn = t.On, Amount = CalgaryDemoBilling.FieldTrip.Price, AgreedByName = t.Child.Guardian.Name, AgreedOn = t.AgreedOn,
            RecordedAtUtc = now, RecordedByName = RecordedBy,
        }), cancellationToken);
        await SeedInvoicesAsync(centre, madeOn, today, at, cancellationToken);
    }

    /// <summary>
    /// The invoices of last month and this one, when there are none for the month, numbered on from the
    /// centre's last by who pays. The demo parent's went out by email; nobody else has an address.
    /// </summary>
    private async Task SeedInvoicesAsync(Centre centre, DateOnly madeOn, DateOnly today, Func<DateOnly, TimeOnly, DateTimeOffset> at, CancellationToken cancellationToken)
    {
        var last = CalgaryDemoData.LastMonth(today);
        var billed = await db.Invoices.Where(i => i.CentreId == Centre && i.Month >= last).Select(i => i.Month).Distinct().ToListAsync(cancellationToken);
        var number = await db.Invoices.Where(i => i.CentreId == Centre).MaxAsync(i => (int?)i.Number, cancellationToken) ?? 0;
        var parentEmail = CalgaryDemoData.Logins.Single(l => l.Role == Role.Parent).Email;
        foreach (var month in new[] { last, last.AddMonths(1) }.Except(billed))
        {
            var issuedOn = CalgaryDemoBilling.IssuedOn(month);
            foreach (var child in CalgaryDemoData.Children.OrderBy(c => c.Guardian.Name, StringComparer.Ordinal))
            {
                var lines = CalgaryDemoBilling.BillOf(child, month, madeOn);
                if (lines.Count == 0)
                {
                    continue;
                }
                var isEmailed = child == CalgaryDemoData.Poppy;
                var invoice = new Invoice
                {
                    Id = CalgaryDemoBilling.InvoiceId(child, month), OrganisationId = Organisation, CentreId = Centre, Number = ++number, Month = month,
                    PayerContactId = child.GuardianId, PayerName = child.Guardian.Name, CentreName = centre.Name, HowToPay = centre.HowToPay, IssuedOn = issuedOn,
                    DueOn = month, Total = lines.Sum(l => l.Amount), IssuedAtUtc = at(issuedOn, new(16, 10)), IssuedByName = Owner,
                    EmailedAtUtc = isEmailed ? at(issuedOn, new(16, 11)) : null, EmailedTo = isEmailed ? parentEmail : null,
                };
                invoice.Lines.AddRange(lines.Select((line, i) => new InvoiceLine
                {
                    Id = CalgaryDemoBilling.InvoiceLineId(child, month, i + 1), OrganisationId = Organisation, InvoiceId = invoice.Id, Position = i + 1,
                    ChildId = child.Id, ChildName = $"{child.FirstName} {child.LastName}", Kind = line.Kind, Fee = line.Fee?.Kind, Name = line.Fee?.Name,
                    Charge = line.Trip is null ? null : ChargeKind.Service, Note = line.Trip?.Note, ChargedOn = line.Trip?.On, ChargeId = line.Trip?.Id,
                    Amount = line.Amount, BilledFor = InvoiceLine.KeyOf(line.Kind, Centre, child.Id, month, line.ChoiceId, line.Trip?.Id),
                }));
                db.Invoices.Add(invoice);
                if (CalgaryDemoBilling.PaymentOf(child, month, madeOn) is { } payment)
                {
                    db.FamilyPayments.Add(new FamilyPayment
                    {
                        Id = payment.Id, OrganisationId = Organisation, CentreId = Centre, PayerContactId = child.GuardianId, PaidOn = payment.PaidOn, Method = payment.Method,
                        Amount = payment.Amount, Reference = payment.Reference, RecordedAtUtc = at(payment.PaidOn, new(17, 20)), RecordedByName = Owner,
                    });
                }
            }
        }
        // Together, so that no month is left with invoices and without what was paid.
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The playground with its consents, once; and a walk to the library when no outing is to come. An outing
    /// is added whole or not at all, so what somebody changed about one stays as they left it.
    /// </summary>
    private async Task SeedOutingsAsync(DateOnly madeOn, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        void Add(CalgaryDemoData.DemoOuting outing)
        {
            var plan = outing.Plan;
            var row = new Outing
            {
                Id = outing.Id, OrganisationId = Organisation, CentreId = Centre, Kind = plan.Kind, Place = plan.Place, Activity = plan.Activity,
                Day = plan.Day, LeavesAt = plan.LeavesAt, BackAt = plan.BackAt, HowOften = plan.HowOften, Transportation = plan.Transportation,
                Supervision = plan.Supervision, Contact = plan.Contact, Note = plan.Note, CreatedAtUtc = now, CreatedByName = Director,
            };
            row.Rooms.AddRange(outing.Rooms.Select(r => new OutingRoom
            {
                Id = r.Id, OrganisationId = Organisation, CentreId = Centre, OutingId = outing.Id, RoomId = r.Room.Id,
            }));
            db.Outings.Add(row);
            db.OutingConsents.AddRange(outing.Consents.Select(c => new OutingConsent
            {
                Id = c.Id, OrganisationId = Organisation, OutingId = outing.Id, ChildId = c.Child.Id, MayGo = c.MayGo, SignedByName = c.Child.Guardian.Name,
                SignedOn = c.SignedOn, RecordedAtUtc = now, RecordedByName = Director,
            }));
        }
        var playground = CalgaryDemoData.Playground(madeOn);
        if (!await db.Outings.AnyAsync(o => o.Id == playground.Id, cancellationToken))
        {
            Add(playground);
        }
        // Also when somebody called off the one to come.
        if (!await db.Outings.AnyAsync(o => o.CentreId == Centre && o.Day >= today, cancellationToken))
        {
            Add(CalgaryDemoData.Library(today));
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The calendar's days, when nothing in it is to come, not even something taken out (gaps in the plan, task
    /// 7). Families know of them, but not yet of the day without school, which the director still has to tell them.
    /// </summary>
    private async Task SeedCalendarAsync(DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await db.CalendarDays.AnyAsync(d => d.CentreId == Centre && d.LastDay >= today, cancellationToken))
        {
            return;
        }
        foreach (var entry in CalgaryDemoData.Calendar(today))
        {
            var day = DemoData.CalendarDayOf(entry, Organisation, Centre, now, Director);
            day.Rooms.AddRange((entry.RoomIds ?? []).Select(room => new CalendarDayRoom
            {
                Id = CalgaryDemoData.CalendarRoomId(entry), OrganisationId = Organisation, CentreId = Centre, CalendarDayId = day.Id, RoomId = room,
            }));
            if (entry.Kind != CalendarKind.NoSchool)
            {
                day.Tell(now);
            }
            db.CalendarDays.Add(day);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The days from one on that the calendar has the whole centre closed.</summary>
    private async Task<HashSet<DateOnly>> ClosedDaysAsync(DateOnly from, CancellationToken cancellationToken) =>
        (await db.CalendarDays.AsNoTracking()
            .Where(d => d.CentreId == Centre && d.Kind == CalendarKind.Closed && d.RemovedAtUtc == null && d.LastDay >= from && d.Rooms.Count == 0)
            .Select(d => new { d.FirstDay, d.LastDay })
            .ToListAsync(cancellationToken))
        .SelectMany(d => Enumerable.Range(0, d.LastDay.DayNumber - d.FirstDay.DayNumber + 1).Select(d.FirstDay.AddDays))
        .ToHashSet();

    /// <summary>
    /// Anika's plan, with her mother's agreement and who read it, when she never had one: a plan that somebody
    /// changed or ended stays as they left it.
    /// </summary>
    private async Task SeedPlanAsync(DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var anika = CalgaryDemoData.Anika;
        if (await db.IndividualPlans.AnyAsync(p => p.ChildId == anika.Id, cancellationToken))
        {
            return;
        }
        db.IndividualPlans.Add(IndividualPlan.From(
            CalgaryDemoData.AnikaPlan, CalgaryDemoData.AnikaPlanId, Organisation, anika.Id, today.AddDays(CalgaryDemoData.AnikaMedicationDays), now, Director));
        db.IndividualPlanAgreements.Add(new IndividualPlanAgreement
        {
            Id = CalgaryDemoData.AnikaPlanAgreementId, OrganisationId = Organisation, PlanId = CalgaryDemoData.AnikaPlanId, SignedByName = anika.Guardian.Name,
            SignedOn = today, RecordedAtUtc = now, RecordedByName = Director,
        });
        // Elena has no PIN for the tablets, so the director wrote down that she read it.
        db.IndividualPlanReadings.AddRange(CalgaryDemoData.Staff.Where(s => s != CalgaryDemoData.Sophie).Select(s => new IndividualPlanReading
        {
            Id = CalgaryDemoData.AnikaPlanReadingId(s), OrganisationId = Organisation, PlanId = CalgaryDemoData.AnikaPlanId, StaffMemberId = s.Id,
            ReadAtUtc = now, RecordedByName = s.Pin is null ? Director : null,
        }));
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
