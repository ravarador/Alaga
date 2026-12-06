using System.Security.Claims;
using System.Text.Json;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Auditing;

/// <summary>One line of the audit log screen: when, who, and what changed, in words.</summary>
public sealed record AuditLine(long Id, DateTimeOffset OccurredAtUtc, string Who, string Summary, IReadOnlyList<string> Details);

/// <summary>Turns stored audit entries into words people read (Milestone 0.3, task 6).</summary>
public static class AuditWords
{
    // Columns every row has, which say nothing a reader needs.
    private static readonly HashSet<string> Hidden = new(StringComparer.Ordinal)
    {
        "Id", "OrganisationId", "CreatedAtUtc", "CentreId", "UserId", "RulePackId",
        "RoomId", "ChildId", "ContactId",
        "SecretHash", "PositionLinkHash", "AnswerLinkHash", "RegisteredAtUtc", "RegisteredByUserId", "RevokedByUserId",
    };

    private static readonly Dictionary<string, string> Things = new(StringComparer.Ordinal)
    {
        ["Organisation"] = "organisation",
        ["Centre"] = "centre",
        ["Room"] = "room",
        ["RoleAssignment"] = "role",
        ["Child"] = "child",
        ["Contact"] = "contact",
        ["ChildContact"] = "pickup and contact details for",
        ["HealthAlert"] = "health alert",
        ["StaffMember"] = "staff member",
        ["ClassroomTablet"] = "classroom tablet",
        ["MenuItem"] = "menu item",
    };

    // The field that names a row in a summary, where it isn't "Name".
    private static readonly Dictionary<string, string> NameFields = new(StringComparer.Ordinal)
    {
        ["RoleAssignment"] = "Role",
        ["Child"] = "FirstName",
        ["Contact"] = "FullName",
        // A link is named by its contact, from the row as it is now.
        ["ChildContact"] = "",
        ["StaffMember"] = "FullName",
        ["MenuItem"] = "Food",
    };

    // Optional settings that most rows never have: an added row without one says nothing about it.
    private static readonly HashSet<string> QuietWhenEmpty = new(StringComparer.Ordinal)
    {
        "ProfilePhotoId", "RestPeriodStartsAt", "RestPeriodMinutes", "OpensAt", "ClosesAt",
        "PinHash", "RevokedAtUtc", "ReportSendTime", "SleepCheckMinutes", "WaitlistPolicy",
    };

    private static readonly Dictionary<string, string> Fields = new(StringComparer.Ordinal)
    {
        ["Name"] = "Name",
        ["LicensedCapacity"] = "Licensed capacity",
        ["AgeGroup"] = "Age group",
        ["Province"] = "Province",
        ["Role"] = "Role",
        ["FirstName"] = "First name",
        ["LastName"] = "Last name",
        ["PreferredName"] = "Goes by",
        ["DateOfBirth"] = "Date of birth",
        ["StartDate"] = "First day",
        ["FullName"] = "Name",
        ["Phone"] = "Phone",
        ["Email"] = "Email",
        ["Relationship"] = "Relationship",
        ["IsGuardian"] = "Guardian",
        ["IsEmergencyContact"] = "Emergency contact",
        ["Pickup"] = "Pickup",
        ["PickupNote"] = "Pickup note",
        ["Kind"] = "Kind",
        ["IsSevere"] = "Severe",
        ["Instructions"] = "What staff do",
        ["Qualification"] = "Qualification",
        ["QualificationReference"] = "Registration number or reference",
        ["EndDate"] = "Last day",
        ["ProfilePhotoId"] = "Photo",
        ["TimeZoneId"] = "Time zone",
        ["OpensAt"] = "Opens",
        ["ClosesAt"] = "Closes",
        ["IsOpen24Hours"] = "Open 24 hours",
        ["RestPeriodStartsAt"] = "Rest period starts",
        ["RestPeriodMinutes"] = "Rest period (minutes)",
        ["ReportSendTime"] = "Daily report send time",
        ["SleepCheckMinutes"] = "Sleep checks every (minutes)",
        ["Date"] = "Day",
        ["Meal"] = "Meal",
        ["Food"] = "Food",
        ["ReportEmailsOff"] = "Daily report emails",
        ["MessageEmailsOff"] = "Message emails",
        ["AnnouncementEmailsOff"] = "Announcement emails",
        ["PhotoEmailsOff"] = "Photo emails",
        ["WaitlistPolicy"] = "Waitlist policy",
    };

    // A guardian's email settings (Milestone 1.5, task 3): shown as "on" or "off", and not at all
    // on a new contact that has them on, as every new contact does.
    private static readonly HashSet<string> EmailSettings = new(StringComparer.Ordinal)
    {
        "ReportEmailsOff", "MessageEmailsOff", "AnnouncementEmailsOff", "PhotoEmailsOff",
    };

    /// <summary>
    /// The summary and details for one entry. <paramref name="currentName"/> names the row when the
    /// change itself doesn't, for example a room whose capacity changed.
    /// </summary>
    public static (string Summary, IReadOnlyList<string> Details) Describe(
        string entityType, AuditAction action, string changesJson, string? currentName)
    {
        var changes = Parse(changesJson);
        if (entityType == "AttendanceEvent")
        {
            return DescribeAttendance(changes, currentName);
        }
        if (entityType == "TabletUnlock")
        {
            return DescribeUnlock(changes, currentName);
        }
        if (entityType == "ReportEntry")
        {
            return DescribeReportEntry(changes, currentName);
        }
        if (entityType == "Incident")
        {
            return DescribeIncident(action, changes, currentName);
        }
        if (entityType == "MedicationAuthorization")
        {
            return DescribeMedication(action, changes, currentName);
        }
        if (entityType == "MedicationDose")
        {
            return DescribeDose(changes, currentName);
        }
        if (entityType == "IncidentPdf")
        {
            return ($"Signed incident report kept as a PDF: {currentName ?? "a child"}", []);
        }
        if (entityType == "ReportSend")
        {
            return DescribeReportSend(changes, currentName);
        }
        if (entityType == "Photo")
        {
            // Milestone 1.4, task 2: the children are named in the tag entries beside it.
            var caption = Value(changes, "Caption", action == AuditAction.Deleted ? "old" : "new");
            var photoDetails = new List<string>();
            if (caption is not null)
            {
                photoDetails.Add($"Caption: {caption}");
            }
            if (DateTimeOffset.TryParse(Value(changes, "TakenAtUtc", action == AuditAction.Deleted ? "old" : "new"),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var taken))
            {
                photoDetails.Add($"Taken: {Alaga.Shared.DisplayTime.Format(taken)}");
            }
            return (action == AuditAction.Deleted ? "Photo removed" : "Photo added", photoDetails);
        }
        if (entityType == "PhotoTag")
        {
            return (action == AuditAction.Deleted
                ? $"Taken out of a photo: {currentName ?? "a child"}"
                : $"In a photo: {currentName ?? "a child"}", []);
        }
        if (entityType is "PhotoLike" or "PhotoComment")
        {
            // Milestone 1.4, task 4: "Photo liked: Maya Santos", by whom, and a comment's words.
            var side = action == AuditAction.Deleted ? "old" : "new";
            var reactionDetails = new List<string>();
            if (Value(changes, "Name", side) is { } by)
            {
                reactionDetails.Add($"By: {by}");
            }
            if (Value(changes, "Text", side) is { } text)
            {
                reactionDetails.Add($"Comment: {text}");
            }
            var what = entityType == "PhotoLike" ? "like" : "comment";
            return (action == AuditAction.Deleted
                ? $"Photo {what} removed: {currentName ?? "a child"}"
                : $"{(entityType == "PhotoLike" ? "Photo liked" : "Photo comment")}: {currentName ?? "a child"}", reactionDetails);
        }
        if (entityType == "Message")
        {
            // Milestone 1.5, task 1: "Message from the family: Maya Santos", who wrote and what.
            var fromFamily = Value(changes, "FromFamily", "new") == "true";
            var messageDetails = new List<string>();
            if (Value(changes, "SenderName", "new") is { } sender)
            {
                messageDetails.Add($"From: {sender}");
            }
            if (Value(changes, "Text", "new") is { } words)
            {
                messageDetails.Add($"Message: {words}");
            }
            return ($"Message {(fromFamily ? "from the family" : "to the family")}: {currentName ?? "a child"}", messageDetails);
        }
        if (entityType == "Announcement")
        {
            // Milestone 1.5, task 2: "Announcement scheduled: Closed Monday", then "sent" or "cancelled".
            var announcementTitle = Value(changes, "Title", "new") ?? currentName ?? "an announcement";
            if (action == AuditAction.Added)
            {
                var announcementDetails = new List<string>();
                if (Value(changes, "SendAtLocal", "new") is { } at
                    && DateTime.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var sendAt))
                {
                    announcementDetails.Add($"To go: {Alaga.Web.Announcements.AnnouncementService.Describe(sendAt)}");
                }
                if (Value(changes, "Text", "new") is { } words)
                {
                    announcementDetails.Add($"Announcement: {words}");
                }
                return ($"Announcement written: {announcementTitle}", announcementDetails);
            }
            if (Value(changes, "SentAtUtc", "new") is not null)
            {
                var emailCount = Value(changes, "EmailCount", "new");
                return ($"Announcement sent: {announcementTitle}", emailCount is null ? [] : [$"Emails: {emailCount}"]);
            }
            if (Value(changes, "CancelledAtUtc", "new") is not null)
            {
                return ($"Announcement cancelled: {announcementTitle}", []);
            }
            return ($"Announcement changed: {announcementTitle}", []);
        }
        if (entityType == "Inquiry")
        {
            // Milestone 2.5, task 1: "Inquiry received: Noah Tremblay", from the public form.
            var child = $"{Value(changes, "ChildFirstName", "new")} {Value(changes, "ChildLastName", "new")}".Trim();
            var inquiryDetails = new List<string>();
            if (Value(changes, "ParentName", "new") is { } parent)
            {
                inquiryDetails.Add($"From: {parent}");
            }
            if (action == AuditAction.Added)
            {
                return ($"Inquiry received: {(child.Length > 0 ? child : currentName ?? "a child")}", inquiryDetails);
            }
            // Milestone 2.5, task 2: the waitlist's changes.
            var named = currentName ?? (child.Length > 0 ? child : "a child");
            if (changes.ContainsKey("ClosedAtUtc"))
            {
                return Value(changes, "ClosedAtUtc", "new") is null
                    ? ($"Back on the waitlist: {named}", [])
                    : ($"Taken off the waitlist: {named}", Value(changes, "ClosedReason", "new") is { } why ? [$"Why: {why}"] : []);
            }
            if (changes.ContainsKey("Priority"))
            {
                var priority = Enum.TryParse<Alaga.Data.Entities.WaitlistPriority>(Value(changes, "Priority", "new"), out var given)
                    ? Alaga.Web.Enrollment.WaitlistRules.Describe(given)
                    : Value(changes, "Priority", "new") ?? "None";
                return ($"Waitlist priority set: {named}", [$"Priority: {priority}"]);
            }
            return ($"Inquiry changed: {named}", inquiryDetails);
        }
        if (entityType == "EnrollmentForm")
        {
            // Milestone 2.5, task 4: the forms' own fields are in the signed PDF, not repeated here.
            var formChild = currentName
                ?? ($"{Value(changes, "ChildFirstName", "new")} {Value(changes, "ChildLastName", "new")}".Trim() is { Length: > 0 } typedChild ? typedChild : "a child");
            if (action == AuditAction.Added)
            {
                return ($"Enrollment forms started: {formChild}", []);
            }
            return Value(changes, "SignedAtUtc", "new") is not null
                ? ($"Enrollment forms signed: {formChild}", Value(changes, "SignedByName", "new") is { } signer ? [$"Signed by: {signer}"] : [])
                : ($"Enrollment forms saved: {formChild}", []);
        }
        if (entityType == "PlaceOffer")
        {
            return DescribeOffer(action, changes, currentName);
        }
        if (entityType == "MenuPublication")
        {
            // Milestone 2.6, task 1: "Menu published to families: January 2027".
            return DateOnly.TryParse(Value(changes, "Month", "new"), System.Globalization.CultureInfo.InvariantCulture, out var month)
                ? ($"Menu published to families: {month.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-CA"))}", [])
                : ("Menu published to families", []);
        }
        if (entityType == "CentreDocument")
        {
            // Milestone 2.6, task 2: "Document published to families: Parent handbook, version 2".
            var documentKind = Enum.TryParse<Alaga.Data.Entities.DocumentKind>(Value(changes, "Kind", "new"), out var givenKind)
                ? Alaga.Web.Documents.DocumentService.Describe(givenKind)
                : "Document";
            var documentVersion = Value(changes, "Version", "new");
            return ($"Document published to families: {documentKind}{(documentVersion is null ? "" : $", version {documentVersion}")}",
                Value(changes, "Title", "new") is { } documentTitle ? [$"Title: {documentTitle}"] : []);
        }
        if (entityType == "DocumentAcknowledgement")
        {
            return ($"Document signed by a family: {currentName ?? "a document"}",
                Value(changes, "SignedByName", "new") is { } documentSigner ? [$"Signed by: {documentSigner}"] : []);
        }
        if (entityType == "AnnouncementRecipient")
        {
            return ($"Announcement reached the family of: {currentName ?? "a child"}", []);
        }
        if (entityType == "MessageThread")
        {
            return (action == AuditAction.Added
                ? $"Conversation with the family started: {currentName ?? "a child"}"
                : $"Family's messages read by the centre: {currentName ?? "a child"}", []);
        }
        if (entityType == "PhotoConsent")
        {
            // Milestone 1.4, task 1: "Photo consent given: Maya Santos", with who in the family answered.
            var given = Value(changes, "IsGiven", "new") == "true";
            var givenBy = Value(changes, "GivenBy", "new");
            return ($"Photo consent {(given ? "given" : "declined")}: {currentName ?? "a child"}",
                givenBy is null ? [] : [$"Answered by: {givenBy}"]);
        }
        if (entityType == "Observation")
        {
            // Milestone 3.1, task 1: the children are named in the entries beside it.
            if (action == AuditAction.Added)
            {
                var observationDetails = new List<string>();
                if (int.TryParse(Value(changes, "Foundations", "new"), out var foundations) && foundations > 0)
                {
                    observationDetails.Add($"Foundations: {Alaga.Shared.Observations.ObservationRules.List((LearningFoundation)foundations)}");
                }
                else if (Enum.TryParse<LearningFoundation>(Value(changes, "Foundations", "new"), out var named) && named != LearningFoundation.None)
                {
                    observationDetails.Add($"Foundations: {Alaga.Shared.Observations.ObservationRules.List(named)}");
                }
                if (Value(changes, "SharedWithFamily", "new") == "true")
                {
                    observationDetails.Add("Shared with the family");
                }
                return ("Observation logged", observationDetails);
            }
            if (changes.ContainsKey("SharedWithFamily") && changes.Count == 1)
            {
                return (Value(changes, "SharedWithFamily", "new") == "true" ? "Observation shared with the family" : "Observation no longer shared with the family", []);
            }
            return ("Observation changed", []);
        }
        if (entityType == "PlannedActivity")
        {
            // Milestone 3.2, task 1: "Activity planned: Leaf rubbings", with the day and foundations.
            var side = action == AuditAction.Deleted ? "old" : "new";
            var activityTitle = Value(changes, "Title", side) ?? currentName ?? "an activity";
            var activityDetails = new List<string>();
            if (DateOnly.TryParse(Value(changes, "Day", side), System.Globalization.CultureInfo.InvariantCulture, out var plannedDay))
            {
                activityDetails.Add($"Day: {Alaga.Web.Planner.PlannerRules.Day(plannedDay)}");
            }
            if (int.TryParse(Value(changes, "Foundations", side), out var plannedFoundations) && plannedFoundations > 0)
            {
                activityDetails.Add($"Foundations: {Alaga.Shared.Observations.ObservationRules.List((LearningFoundation)plannedFoundations)}");
            }
            else if (Enum.TryParse<LearningFoundation>(Value(changes, "Foundations", side), out var plannedNamed) && plannedNamed != LearningFoundation.None)
            {
                activityDetails.Add($"Foundations: {Alaga.Shared.Observations.ObservationRules.List(plannedNamed)}");
            }
            if (action == AuditAction.Modified && Value(changes, "DoneAtUtc", "new") is not null)
            {
                // Task 2: the entries it put in the children's reports are logged on their own.
                return ($"Activity marked done: {activityTitle}", []);
            }
            return (action switch
            {
                AuditAction.Added => $"Activity planned: {activityTitle}",
                AuditAction.Deleted => $"Activity taken off the plan: {activityTitle}",
                _ => $"Planned activity changed: {activityTitle}",
            }, action == AuditAction.Modified ? [] : activityDetails);
        }
        if (entityType == "ObservationChild")
        {
            return ($"Observation of: {currentName ?? "a child"}", []);
        }
        if (entityType == "ImmunizationRecord")
        {
            // Milestone 2.6, task 3: "Immunization recorded: Maya Santos", with what was received and when.
            var immunizationDetails = new List<string>();
            if (Enum.TryParse<ImmunizationStatus>(Value(changes, "Status", "new"), out var immunizationStatus))
            {
                immunizationDetails.Add(Alaga.Web.Children.ImmunizationRules.Describe(immunizationStatus));
            }
            if (Value(changes, "ReceivedOn", "new") is { } receivedOn)
            {
                immunizationDetails.Add($"Received: {receivedOn}");
            }
            if (Value(changes, "NextDueOn", "new") is { } nextDueOn)
            {
                immunizationDetails.Add($"Updated record due: {nextDueOn}");
            }
            return ($"Immunization recorded: {currentName ?? "a child"}", immunizationDetails);
        }
        if (entityType == "ChildSchedule")
        {
            // Milestone 3.4, task 1: "Usual week recorded: Maya Santos", with the days and from when.
            var days = Alaga.Web.Children.UsualWeekRules.Week
                .Select(d => TimeOnly.TryParse(Value(changes, $"{d}Arrives", "new"), System.Globalization.CultureInfo.InvariantCulture, out var arrives)
                    && TimeOnly.TryParse(Value(changes, $"{d}Leaves", "new"), System.Globalization.CultureInfo.InvariantCulture, out var leaves)
                        ? new Alaga.Web.Children.ScheduleDay(d, arrives, leaves)
                        : null)
                .OfType<Alaga.Web.Children.ScheduleDay>()
                .ToList();
            var weekDetails = new List<string> { Alaga.Web.Children.UsualWeekRules.Describe(days) };
            if (Value(changes, "StartsOn", "new") is { } startsOn)
            {
                weekDetails.Add($"From: {startsOn}");
            }
            return ($"Usual week recorded: {currentName ?? "a child"}", weekDetails);
        }
        if (entityType == "ChildMove")
        {
            // Milestone 4.3, task 3: "Move to another centre planned: Maya Santos", then "Moved to
            // another centre" or "… cancelled". A move for today is planned and made in one save.
            if (action == AuditAction.Added)
            {
                var moveDetails = new List<string>();
                if (Value(changes, "MovesOn", "new") is { } movesOn)
                {
                    moveDetails.Add($"First day at the new centre: {movesOn}");
                }
                return (Value(changes, "MovedAtUtc", "new") is not null
                    ? $"Moved to another centre: {currentName ?? "a child"}"
                    : $"Move to another centre planned: {currentName ?? "a child"}", moveDetails);
            }
            return Value(changes, "CancelledAtUtc", "new") is not null
                ? ($"Move to another centre cancelled: {currentName ?? "a child"}", [])
                : ($"Moved to another centre: {currentName ?? "a child"}", []);
        }
        if (entityType == "StaffShift")
        {
            // Milestone 3.4, task 2: "Shift planned: Grace Mensah", with the day, room and times.
            var side = action == AuditAction.Deleted ? "old" : "new";
            var shiftDetails = new List<string>();
            if (DateOnly.TryParse(Value(changes, "Day", side), System.Globalization.CultureInfo.InvariantCulture, out var shiftDay))
            {
                shiftDetails.Add($"Day: {Alaga.Web.Planner.PlannerRules.Day(shiftDay)}");
            }
            if (TimeOnly.TryParse(Value(changes, "StartsAt", side), System.Globalization.CultureInfo.InvariantCulture, out var shiftStarts)
                && TimeOnly.TryParse(Value(changes, "EndsAt", side), System.Globalization.CultureInfo.InvariantCulture, out var shiftEnds))
            {
                shiftDetails.Add($"From {Alaga.Web.Schedule.ScheduleRules.Time(shiftStarts)} to {Alaga.Web.Schedule.ScheduleRules.Time(shiftEnds)}");
            }
            if (Value(changes, "BreakMinutes", side) is { } shiftBreak && shiftBreak != "0")
            {
                shiftDetails.Add($"Unpaid break: {shiftBreak} min");
            }
            return (action switch
            {
                AuditAction.Added => $"Shift planned: {currentName ?? "a staff member"}",
                AuditAction.Deleted => $"Shift removed: {currentName ?? "a staff member"}",
                _ => $"Shift changed: {currentName ?? "a staff member"}",
            }, shiftDetails);
        }
        if (entityType == "TimeOffRequest")
        {
            // Milestone 3.4, task 5: "Time off requested: Grace Mensah", then approved or declined.
            if (action == AuditAction.Added)
            {
                var requestDetails = new List<string>();
                if (DateOnly.TryParse(Value(changes, "FirstDay", "new"), System.Globalization.CultureInfo.InvariantCulture, out var firstDay)
                    && DateOnly.TryParse(Value(changes, "LastDay", "new"), System.Globalization.CultureInfo.InvariantCulture, out var lastDay))
                {
                    requestDetails.Add(Alaga.Web.Schedule.TimeOffRules.Days(firstDay, lastDay));
                }
                if (Value(changes, "Note", "new") is { } requestNote)
                {
                    requestDetails.Add($"Note: {requestNote}");
                }
                return ($"Time off requested: {currentName ?? "a staff member"}", requestDetails);
            }
            var decided = Value(changes, "State", "new") switch
            {
                nameof(TimeOffState.Approved) => "approved",
                nameof(TimeOffState.Declined) => "declined",
                _ => "changed",
            };
            return ($"Time off {decided}: {currentName ?? "a staff member"}", []);
        }
        if (entityType == "EmergencyRollCall")
        {
            // Milestone 3.5, task 3: "Emergency roll call started: Fire alarm", then "Emergency roll call ended".
            return Value(changes, "Reason", "new") is { } rollCallReason
                ? ($"Emergency roll call started: {rollCallReason}", [])
                : ("Emergency roll call ended", Value(changes, "EndedByName", "new") is { } endedBy ? [$"By: {endedBy}"] : []);
        }
        if (entityType == "EmergencyRollCallEntry")
        {
            // Milestone 3.5, task 3: "On the roll call: Maya Santos" when it starts, then "Roll call: accounted for".
            return Value(changes, "Name", "new") is { } rollCallName
                ? ($"On the roll call: {rollCallName}", Value(changes, "RoomName", "new") is { } rollCallRoom ? [$"Room: {rollCallRoom}"] : [])
                : ("Roll call: accounted for", Value(changes, "AccountedByName", "new") is { } accountedBy ? [$"By: {accountedBy}"] : []);
        }
        if (entityType == "SeriousOccurrenceAnalysis")
        {
            // Milestone 3.5, task 6: "Serious occurrence analysis saved: 2026".
            return ($"Serious occurrence analysis saved: {Value(changes, "Year", "new") ?? "a year"}", []);
        }
        if (entityType == "Hazard")
        {
            // Milestone 3.5, task 5: "Hazard recorded: Outdoor play space, north gate".
            return ($"Hazard recorded: {Value(changes, "Location", "new") ?? "a hazard"}",
                Value(changes, "Description", "new") is { } hazardText ? [hazardText] : []);
        }
        if (entityType == "HazardStep")
        {
            // Milestone 3.5, task 5: "Hazard: Families told", "Hazard: Update", "Hazard: Removed".
            var hazardKind = Value(changes, "Kind", "new");
            var hazardStep = Enum.TryParse<HazardStepKind>(hazardKind, out var parsedHazardStep)
                ? Alaga.Web.Safety.HazardRules.StepText(parsedHazardStep)
                : hazardKind ?? "a step";
            return ($"Hazard: {hazardStep}", Value(changes, "Note", "new") is { } hazardNote ? [hazardNote] : []);
        }
        if (entityType == "SafetyDrill")
        {
            // Milestone 3.5, task 4: "Drill recorded: Fire drill".
            var drillKind = Value(changes, "Kind", "new");
            var drillText = Enum.TryParse<SafetyDrillKind>(drillKind, out var parsedDrill)
                ? Alaga.Web.Safety.DrillRules.Describe(parsedDrill)
                : drillKind ?? "a drill";
            return ($"Drill recorded: {drillText}", Value(changes, "Notes", "new") is { } drillNotes ? [$"Notes: {drillNotes}"] : []);
        }
        if (entityType == "SeriousOccurrence")
        {
            // Milestone 3.5, task 1: "Serious occurrence started: Category 5: Unplanned disruption of service (Fire)".
            // Never changed or removed.
            var occurrenceDetails = new List<string>();
            if (Value(changes, "WhatHappened", "new") is { } whatHappened)
            {
                occurrenceDetails.Add($"What happened: {whatHappened}");
            }
            if (Value(changes, "ActionTaken", "new") is { } actionTaken)
            {
                occurrenceDetails.Add($"Done straight away: {actionTaken}");
            }
            var occurrenceKind = Enum.TryParse<SeriousOccurrenceCategory>(Value(changes, "Category", "new"), out var category)
                ? Alaga.Web.Safety.SeriousOccurrenceRules.Describe(category, Value(changes, "Subcategory", "new"))
                : "a serious occurrence";
            return ($"Serious occurrence started: {occurrenceKind}", occurrenceDetails);
        }
        if (entityType == "SeriousOccurrenceNotice")
        {
            // Milestone 3.5, task 2: "Posting notice prepared", with what it says.
            var noticeDetails = new List<string>();
            if (Value(changes, "Summary", "new") is { } noticeSummary)
            {
                noticeDetails.Add($"Summary: {noticeSummary}");
            }
            if (Value(changes, "ActionTaken", "new") is { } noticeAction)
            {
                noticeDetails.Add($"Action taken: {noticeAction}");
            }
            return ("Serious occurrence: Posting notice prepared", noticeDetails);
        }
        if (entityType == "SeriousOccurrenceStep")
        {
            // Milestone 3.5, task 1: "Serious occurrence: Reported to the ministry", with the reference and note.
            var stepDetails = new List<string>();
            if (Value(changes, "Reference", "new") is { } stepReference)
            {
                stepDetails.Add($"Reference: {stepReference}");
            }
            if (Value(changes, "Note", "new") is { } stepNote)
            {
                stepDetails.Add($"Note: {stepNote}");
            }
            var stepKind = Enum.TryParse<SeriousOccurrenceStepKind>(Value(changes, "Kind", "new"), out var parsedStep)
                ? Alaga.Web.Safety.SeriousOccurrenceRules.StepText(parsedStep)
                : "Step recorded";
            return ($"Serious occurrence: {stepKind}", stepDetails);
        }
        if (entityType == "TimePunchCorrection")
        {
            // Milestone 3.4, task 6: "Punch added: Grace Mensah" or "Punch voided: Grace Mensah", with why.
            var correctionDetails = new List<string>();
            if (Enum.TryParse<TimePunchKind>(Value(changes, "Kind", "new"), out var addedKind))
            {
                correctionDetails.Add(Alaga.Web.Schedule.TimeClockRules.Describe(addedKind));
            }
            if (DateTimeOffset.TryParse(Value(changes, "AtUtc", "new"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var addedAt))
            {
                correctionDetails.Add($"At: {addedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)} UTC");
            }
            if (Value(changes, "Reason", "new") is { } correctionReason)
            {
                correctionDetails.Add($"Reason: {correctionReason}");
            }
            var voids = Value(changes, "VoidsPunchId", "new") is not null;
            return ($"{(voids ? "Punch voided" : "Punch added")}: {currentName ?? "a staff member"}", correctionDetails);
        }
        if (entityType == "TimePunch")
        {
            // Milestone 3.4, task 4: "Clocked in: Grace Mensah". A punch is never changed or removed.
            var punchKind = Enum.TryParse<TimePunchKind>(Value(changes, "Kind", "new"), out var parsedPunch) ? parsedPunch : (TimePunchKind?)null;
            var punchDetails = new List<string>();
            if (Value(changes, "TabletId", "new") is not null)
            {
                punchDetails.Add("On a classroom tablet");
            }
            return ($"{(punchKind is { } pk ? Alaga.Web.Schedule.TimeClockRules.Describe(pk) : "Time clock punch")}: {currentName ?? "a staff member"}", punchDetails);
        }
        if (entityType == "StaffCredential")
        {
            // Milestone 3.3, task 1: "Credential recorded: Grace Mensah", with what and its days.
            var credentialDetails = new List<string>();
            if (Enum.TryParse<StaffCredentialKind>(Value(changes, "Kind", "new"), out var credentialKind))
            {
                credentialDetails.Add(Alaga.Web.Staff.CredentialRules.Describe(credentialKind));
                if (Value(changes, "IssuedOn", "new") is { } issuedOn)
                {
                    credentialDetails.Add($"{Alaga.Web.Staff.CredentialRules.IssuedLabel(credentialKind)}: {issuedOn}");
                }
                if (Value(changes, "ExpiresOn", "new") is { } expiresOn)
                {
                    credentialDetails.Add($"{Alaga.Web.Staff.CredentialRules.ExpiresLabel(credentialKind)}: {expiresOn}");
                }
            }
            return ($"Credential recorded: {currentName ?? "a staff member"}", credentialDetails);
        }
        if (entityType == "PhotoEmailSend")
        {
            // Milestone 1.5, task 3: "Photo update for the family: Maya Santos", with how many and who was emailed.
            var photoDetails = new List<string>();
            if (int.TryParse(Value(changes, "PhotoCount", "new"), out var photoCount))
            {
                photoDetails.Add(photoCount == 1 ? "1 new photo" : $"{photoCount} new photos");
            }
            if (EmailedTo(changes) is { } photoEmailed)
            {
                photoDetails.Add(photoEmailed);
            }
            return ($"Photo update for the family: {currentName ?? "a child"}", photoDetails);
        }
        if (entityType == "SupplyAlertSend")
        {
            return ($"Supply alert sent: {currentName ?? "a child"}", EmailedTo(changes) is { } emailed ? [emailed] : []);
        }
        var thing = Things.GetValueOrDefault(entityType, entityType);
        var nameField = NameFields.GetValueOrDefault(entityType, "Name");
        var name = Value(changes, nameField, action == AuditAction.Deleted ? "old" : "new")
            ?? currentName;
        var verb = action switch
        {
            AuditAction.Added => "Added",
            AuditAction.Deleted => "Removed",
            _ => "Changed",
        };
        var summary = name is null ? $"{verb} {thing}" : $"{verb} {thing} {Show(name, nameField)}";

        var details = new List<string>();
        if (action == AuditAction.Modified)
        {
            foreach (var (field, values) in changes)
            {
                if (Hidden.Contains(field))
                {
                    continue;
                }
                if (field == "PinHash")
                {
                    // A PIN's hash means nothing to a reader, and shouldn't be shown.
                    details.Add((values.GetValueOrDefault("old"), values.GetValueOrDefault("new")) switch
                    {
                        (null, _) => "Tablet PIN set",
                        (_, null) => "Tablet PIN removed",
                        _ => "Tablet PIN changed",
                    });
                    continue;
                }
                if (field == "RevokedAtUtc")
                {
                    details.Add(values.GetValueOrDefault("new") is null ? "Revoking undone" : "Revoked: it can no longer be used");
                    continue;
                }
                if (field == "ProfilePhotoId")
                {
                    // Two photo ids side by side would mean nothing to a reader.
                    details.Add((values.GetValueOrDefault("old"), values.GetValueOrDefault("new")) switch
                    {
                        (null, _) => "Photo added",
                        (_, null) => "Photo removed",
                        _ => "Photo replaced",
                    });
                    continue;
                }
                var label = Fields.GetValueOrDefault(field, field);
                details.Add($"{label}: {Show(values.GetValueOrDefault("old"), field)} → {Show(values.GetValueOrDefault("new"), field)}");
            }
        }
        else
        {
            foreach (var (field, values) in changes)
            {
                if (Hidden.Contains(field) || field == nameField
                    || (QuietWhenEmpty.Contains(field) && values.GetValueOrDefault(action == AuditAction.Deleted ? "old" : "new") is null)
                    || (EmailSettings.Contains(field) && values.GetValueOrDefault(action == AuditAction.Deleted ? "old" : "new") is null or "false"))
                {
                    continue;
                }
                var label = Fields.GetValueOrDefault(field, field);
                details.Add($"{label}: {Show(values.GetValueOrDefault(action == AuditAction.Deleted ? "old" : "new"), field)}");
            }
        }

        return (summary, details);
    }

    /// <summary>
    /// An attendance event, which is only ever added: "Attendance: Maya Santos checked in", with
    /// when it happened by the device's clock, which can be earlier than the entry's own time when
    /// a tablet was offline. <paramref name="person"/> is the child's or staff member's name.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeAttendance(
        Dictionary<string, Dictionary<string, string?>> changes, string? person)
    {
        var kind = Enum.TryParse<Alaga.Ratios.AttendanceKind>(Value(changes, "Kind", "new"), out var k) ? k : (Alaga.Ratios.AttendanceKind?)null;
        var what = kind switch
        {
            Alaga.Ratios.AttendanceKind.ChildCheckedIn => "checked in",
            Alaga.Ratios.AttendanceKind.ChildCheckedOut => "checked out",
            Alaga.Ratios.AttendanceKind.ChildAbsent => "marked absent",
            Alaga.Ratios.AttendanceKind.ChildMoved => "moved to another room",
            Alaga.Ratios.AttendanceKind.StaffSignedIn => "signed in to a room",
            Alaga.Ratios.AttendanceKind.StaffSignedOut => "signed out of their room",
            _ => null,
        };
        // A check-out names the person as "Maya Santos|Ana Santos": the child, and who they went home with.
        var (name, releasedTo) = person?.Split('|') is [var child, var contact] ? (child, contact) : (person, null);
        var summary = kind == Alaga.Ratios.AttendanceKind.Undone || what is null
            ? "Attendance: an earlier entry undone"
            : $"Attendance: {name ?? "someone"} {what}";
        var details = new List<string>();
        if (releasedTo is not null)
        {
            details.Add($"Released to: {releasedTo}");
        }
        if (DateTimeOffset.TryParse(Value(changes, "OccurredAtUtc", "new"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var occurred))
        {
            details.Add($"Happened: {Alaga.Shared.DisplayTime.Format(occurred)}");
        }
        if (Value(changes, "Note", "new") is { } note)
        {
            details.Add($"Note: {note}");
        }
        return (summary, details);
    }

    /// <summary>
    /// A daily report entry (Milestone 1.3, task 1): "Daily report: Maya Santos, meal", with the
    /// entry in words. <paramref name="child"/> is the child's name.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeReportEntry(
        Dictionary<string, Dictionary<string, string?>> changes, string? child)
    {
        var kind = Enum.TryParse<Alaga.Ratios.ReportEntryKind>(Value(changes, "Kind", "new"), out var k) ? k : (Alaga.Ratios.ReportEntryKind?)null;
        var who = child ?? "a child";
        var corrects = Value(changes, "ReplacesEntryId", "new") is not null;
        var summary = kind switch
        {
            null => $"Daily report: an entry for {who}",
            Alaga.Ratios.ReportEntryKind.Removed => $"Daily report: an entry for {who} removed",
            { } entryKind when corrects => $"Daily report: {who}, {Alaga.Shared.Reports.ReportWords.Kind(entryKind).ToLowerInvariant()} corrected",
            { } entryKind => $"Daily report: {who}, {Alaga.Shared.Reports.ReportWords.Kind(entryKind).ToLowerInvariant()}",
        };
        var details = new List<string>();
        if (kind is { } known and not Alaga.Ratios.ReportEntryKind.Removed && ReportEntryFrom(changes, known) is { } entry)
        {
            details.Add($"Entry: {Alaga.Shared.Reports.ReportWords.Describe(entry, Alaga.Shared.DisplayTime.DefaultTimeZone)}");
        }
        if (DateTimeOffset.TryParse(Value(changes, "OccurredAtUtc", "new"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var occurred))
        {
            details.Add($"Recorded: {Alaga.Shared.DisplayTime.Format(occurred)}");
        }
        return (summary, details);
    }

    // An incident report's parts, in the order the report shows them (Milestone 1.6, task 1).
    private static readonly (string Field, string Label)[] IncidentParts =
    [
        ("OccurredAtUtc", "Happened"),
        ("Location", "Where"),
        ("WhatHappened", "What happened"),
        ("Injury", "Injury"),
        ("FirstAid", "First aid given"),
        ("WhoWasTold", "Who at the centre was told"),
    ];

    /// <summary>
    /// An incident report (Milestone 1.6, task 1): "Incident report logged: Maya Santos" with the
    /// report, or "Incident report corrected: Maya Santos" with each part that changed, before and
    /// after. <paramref name="child"/> is the child's name.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeIncident(
        AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? child)
    {
        string Part(string field, string? value) =>
            value is null ? "none"
            : field == "OccurredAtUtc" && DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at)
                ? Alaga.Shared.DisplayTime.Format(at)
                : value;
        var who = child ?? "a child";
        var details = new List<string>();
        if (action == AuditAction.Modified && Value(changes, "SignedAtUtc", "new") is not null)
        {
            // Milestone 1.6, task 2: a guardian signed it.
            return ($"Incident report signed by the family: {who}",
                Value(changes, "SignedByName", "new") is { } signer ? [$"Signed by: {signer}"] : []);
        }
        if (action == AuditAction.Modified && int.TryParse(Value(changes, "FamilyEmailCount", "new"), out var emailed))
        {
            return ($"Incident report sent to the family: {who}", [emailed switch
            {
                0 => "Not emailed (no guardian email on file): on their page only",
                1 => "Emailed to 1 guardian",
                _ => $"Emailed to {emailed} guardians",
            }]);
        }
        if (action == AuditAction.Modified)
        {
            foreach (var (field, label) in IncidentParts)
            {
                if (changes.TryGetValue(field, out var values))
                {
                    details.Add($"{label}: {Part(field, values.GetValueOrDefault("old"))} → {Part(field, values.GetValueOrDefault("new"))}");
                }
            }
            return ($"Incident report corrected: {who}", details);
        }
        var side = action == AuditAction.Deleted ? "old" : "new";
        foreach (var (field, label) in IncidentParts)
        {
            var value = Value(changes, field, side);
            if (value is not null || field == "Injury")
            {
                details.Add($"{label}: {Part(field, value)}");
            }
        }
        return (action == AuditAction.Deleted ? $"Incident report removed: {who}" : $"Incident report logged: {who}", details);
    }

    /// <summary>
    /// A medication authorization (Milestone 1.6, task 4): "Medication authorized: Maya Santos,
    /// Amoxicillin" with what the guardian authorized, or "Medication authorization ended".
    /// <paramref name="current"/> is "child|medication", from the row as it is now.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeMedication(
        AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? current)
    {
        var parts = current?.Split('|', 2);
        var child = parts is { Length: > 0 } && parts[0].Length > 0 ? parts[0] : "a child";
        var medication = Value(changes, "Medication", "new") ?? (parts is { Length: 2 } ? parts[1] : null);
        var what = medication is null ? child : $"{child}, {medication}";
        if (action == AuditAction.Modified && Value(changes, "EndedAtUtc", "new") is not null)
        {
            return ($"Medication authorization ended: {what}",
                Value(changes, "EndedByName", "new") is { } by ? [$"Ended by: {by}"] : []);
        }
        if (action != AuditAction.Added)
        {
            return ($"Medication authorization changed: {what}", []);
        }
        var details = new List<string>();
        var times = Alaga.Ratios.MedicationRules.ParseTimes(Value(changes, "Times", "new"));
        if (Value(changes, "Amount", "new") is { } amount)
        {
            details.Add($"How much and when: {amount} at {Alaga.Ratios.MedicationRules.TimesText(times)}");
        }
        if (DateOnly.TryParse(Value(changes, "StartsOn", "new"), System.Globalization.CultureInfo.InvariantCulture, out var starts)
            && DateOnly.TryParse(Value(changes, "EndsOn", "new"), System.Globalization.CultureInfo.InvariantCulture, out var ends))
        {
            details.Add($"Dates: {Alaga.Ratios.MedicationRules.DatesText(starts, ends)}");
        }
        if (Value(changes, "Instructions", "new") is { } instructions)
        {
            details.Add($"Instructions: {instructions}");
        }
        if (Value(changes, "AuthorizedByName", "new") is { } signer)
        {
            details.Add(Value(changes, "AuthorizedByRelationship", "new") is { Length: > 0 } relationship
                ? $"Authorized by: {signer} ({relationship})"
                : $"Authorized by: {signer}");
        }
        return ($"Medication authorized: {what}", details);
    }

    /// <summary>
    /// A dose given (Milestone 1.6, task 5): "Medication given: Maya Santos, Amoxicillin", with when
    /// and any note. <paramref name="current"/> is "child|medication", from its authorization.
    /// </summary>
    // Milestone 2.5, task 3: "Place offered: Noah Tremblay, Toddler room", then the family's answer
    // or the withdrawal. The name is the child's and the room's, from the row.
    private static (string Summary, IReadOnlyList<string> Details) DescribeOffer(
        AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? current)
    {
        var parts = current?.Split('|', 2);
        var child = parts is { Length: > 0 } && parts[0].Length > 0 ? parts[0] : "a child";
        var details = new List<string>();
        if (action == AuditAction.Added)
        {
            if (parts is { Length: 2 })
            {
                details.Add($"Room: {parts[1]}");
            }
            if (DateOnly.TryParse(Value(changes, "StartDate", "new"), System.Globalization.CultureInfo.InvariantCulture, out var start))
            {
                details.Add($"First day: {start.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-CA"))}");
            }
            if (DateOnly.TryParse(Value(changes, "AnswerBy", "new"), System.Globalization.CultureInfo.InvariantCulture, out var answerBy))
            {
                details.Add($"Answer by: {answerBy.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-CA"))}");
            }
            return ($"Place offered: {child}", details);
        }
        return Value(changes, "Answer", "new") switch
        {
            "Accepted" => ($"Place accepted: {child}", details),
            "Declined" => ($"Place declined: {child}", ["Still on the waitlist"]),
            "DeclinedAndLeft" => ($"Place declined: {child}", ["Asked to come off the waitlist"]),
            _ when Value(changes, "WithdrawnAtUtc", "new") is not null => ($"Offer withdrawn: {child}", details),
            // Milestone 2.5, task 5: the first day came and the forms were signed.
            _ when Value(changes, "ChildId", "new") is not null => ($"Child started at the centre: {child}", []),
            _ => ($"Offer changed: {child}", details),
        };
    }

    private static (string Summary, IReadOnlyList<string> Details) DescribeDose(
        Dictionary<string, Dictionary<string, string?>> changes, string? current)
    {
        var parts = current?.Split('|', 2);
        var child = parts is { Length: > 0 } && parts[0].Length > 0 ? parts[0] : "a child";
        var what = parts is { Length: 2 } ? $"{child}, {parts[1]}" : child;
        var details = new List<string>();
        if (DateTimeOffset.TryParse(Value(changes, "GivenAtUtc", "new"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var given))
        {
            details.Add($"Given: {Alaga.Shared.DisplayTime.Format(given)}");
        }
        if (Value(changes, "Note", "new") is { } note)
        {
            details.Add($"Note: {note}");
        }
        return ($"Medication given: {what}", details);
    }

    /// <summary>
    /// A daily report sent to a family (Milestone 1.3, task 4): "Daily report sent: Maya Santos,
    /// Monday, December 7, 2026". <paramref name="child"/> is the child's name.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeReportSend(
        Dictionary<string, Dictionary<string, string?>> changes, string? child)
    {
        var day = DateOnly.TryParse(Value(changes, "Date", "new"), System.Globalization.CultureInfo.InvariantCulture, out var date)
            ? $", {date.ToString("dddd, MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)}"
            : "";
        var details = new List<string>();
        if (Value(changes, "IsScheduled", "new") == "true")
        {
            details.Add("Sent by the scheduled send");
        }
        if (int.TryParse(Value(changes, "EntryCount", "new"), out var entries))
        {
            details.Add($"Entries: {entries}");
        }
        if (EmailedTo(changes) is { } emailed)
        {
            details.Add(emailed);
        }
        return ($"Daily report sent: {child ?? "a child"}{day}", details);
    }

    /// <summary>How many guardians something sent to a family was emailed to, in words.</summary>
    private static string? EmailedTo(Dictionary<string, Dictionary<string, string?>> changes) =>
        int.TryParse(Value(changes, "EmailCount", "new"), out var emails)
            ? emails switch
            {
                0 => "Not emailed (no guardian email on file, or they turned these emails off): on their page only",
                1 => "Emailed to 1 guardian",
                _ => $"Emailed to {emails} guardians",
            }
            : null;

    /// <summary>The entry as the audit log stored it, rebuilt to put into words.</summary>
    private static Alaga.Ratios.ReportEntryRecord? ReportEntryFrom(Dictionary<string, Dictionary<string, string?>> changes, Alaga.Ratios.ReportEntryKind kind)
    {
        string? New(string field) => Value(changes, field, "new");
        T? EnumOf<T>(string field) where T : struct, Enum => Enum.TryParse<T>(New(field), out var v) ? v : null;
        DateTimeOffset? TimeOf(string field) =>
            DateTimeOffset.TryParse(New(field), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t : null;
        return new Alaga.Ratios.ReportEntryRecord(
            Guid.Empty, Guid.Empty, kind, TimeOf("OccurredAtUtc") ?? default, default,
            Meal: EnumOf<Alaga.Ratios.MealKind>("Meal"),
            Eaten: EnumOf<Alaga.Ratios.AmountEaten>("Eaten"),
            Text: New("Text"),
            AmountMl: int.TryParse(New("AmountMl"), System.Globalization.CultureInfo.InvariantCulture, out var ml) ? ml : null,
            StartedAtUtc: TimeOf("StartedAtUtc"),
            EndedAtUtc: TimeOf("EndedAtUtc"),
            Bathroom: EnumOf<Alaga.Ratios.BathroomResult>("Bathroom"),
            Mood: EnumOf<Alaga.Ratios.Mood>("Mood"),
            TemperatureC: decimal.TryParse(New("TemperatureC"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var c) ? c : null,
            Supply: EnumOf<Alaga.Ratios.Supply>("Supply"),
            Position: EnumOf<Alaga.Ratios.SleepPosition>("Position"));
    }

    /// <summary>
    /// A PIN try on a classroom tablet, or a director clearing a lockout: "Tablet: Grace Mensah
    /// unlocked it". <paramref name="names"/> is the staff member's name and the tablet's, as
    /// "Grace Mensah|Busy Bees tablet".
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeUnlock(
        Dictionary<string, Dictionary<string, string?>> changes, string? names)
    {
        var parts = names?.Split('|', 2);
        var person = parts?[0] ?? "someone";
        var tablet = parts is { Length: 2 } ? parts[1] : "a classroom tablet";
        var what = Value(changes, "Outcome", "new") switch
        {
            nameof(TabletUnlockOutcome.Unlocked) => $"{person} unlocked {tablet}",
            nameof(TabletUnlockOutcome.WrongPin) => $"wrong PIN for {person} on {tablet}",
            nameof(TabletUnlockOutcome.WhileLockedOut) => $"{person} tried {tablet} while locked out",
            nameof(TabletUnlockOutcome.Cleared) => $"lockout cleared for {person} on {tablet}",
            _ => $"{person} on {tablet}",
        };
        // Milestone 1.7, task 5: checked on the tablet with no connection, and sent when it reconnected.
        var offline = Value(changes, "Offline", "new") == "true" ? " with no connection (sent later)" : "";
        return ($"Tablet: {what}{offline}", []);
    }

    /// <summary>The centre id a change records, old or new, if it records one.</summary>
    public static Guid? CentreIn(string changesJson) => IdIn(changesJson, "CentreId");

    /// <summary>The value of an id field a change records, new or old, if it records one.</summary>
    public static Guid? IdIn(string changesJson, string field)
    {
        var changes = Parse(changesJson);
        var value = Value(changes, field, "new") ?? Value(changes, field, "old");
        return Guid.TryParse(value, out var id) ? id : null;
    }

    private static string Show(string? value, string field) => value switch
    {
        null => "none",
        // The id names a file only staff can open; the log says a photo was set, not which.
        _ when field == "ProfilePhotoId" => "a photo",
        _ when field == "TimeZoneId" => OpeningHours.TimeZones.FirstOrDefault(z => z.Id == value).Name ?? value,
        _ when field is "OpensAt" or "ClosesAt" or "RestPeriodStartsAt" or "ReportSendTime" && TimeOnly.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var time) => time.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture),
        _ when field == "AgeGroup" && Enum.TryParse<AgeGroup>(value, out var ageGroup) => AgeGroupNames.Describe(ageGroup),
        _ when field == "Role" && Enum.TryParse<Role>(value, out var role) => RoleNames.Of(role),
        _ when field == "Province" && value.Trim() == Provinces.Ontario => "Ontario",
        _ when field == "Meal" && Enum.TryParse<Alaga.Ratios.MealKind>(value, out var meal) => Alaga.Shared.Reports.ReportWords.Meal(meal),
        _ when field == "Date" && DateOnly.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var date) => date.ToString("dddd, MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture),
        _ when field == "Kind" && Enum.TryParse<HealthAlertKind>(value, out var kind) => Children.ChildrenService.KindText(kind),
        _ when field == "Kind" && Enum.TryParse<StaffKind>(value, out var staffKind) => Staff.StaffService.KindText(staffKind),
        _ when field == "Qualification" && Enum.TryParse<StaffQualification>(value, out var qualification) => Staff.StaffService.QualificationText(qualification),
        _ when field == "Pickup" && Enum.TryParse<PickupPermission>(value, out var pickup) => Children.ChildrenService.PickupText(pickup),
        "true" when EmailSettings.Contains(field) => "off",
        "false" when EmailSettings.Contains(field) => "on",
        "true" when field.StartsWith("Is", StringComparison.Ordinal) => "yes",
        "false" when field.StartsWith("Is", StringComparison.Ordinal) => "no",
        _ => value,
    };

    private static string? Value(Dictionary<string, Dictionary<string, string?>> changes, string field, string which) =>
        changes.TryGetValue(field, out var values) ? values.GetValueOrDefault(which) : null;

    private static Dictionary<string, Dictionary<string, string?>> Parse(string changesJson)
    {
        var result = new Dictionary<string, Dictionary<string, string?>>(StringComparer.Ordinal);
        try
        {
            using var document = JsonDocument.Parse(changesJson);
            foreach (var field in document.RootElement.EnumerateObject())
            {
                var values = new Dictionary<string, string?>(StringComparer.Ordinal);
                foreach (var side in field.Value.EnumerateObject())
                {
                    values[side.Name] = side.Value.ValueKind switch
                    {
                        JsonValueKind.Null or JsonValueKind.Undefined => null,
                        JsonValueKind.String => side.Value.GetString(),
                        _ => side.Value.GetRawText(),
                    };
                }
                result[field.Name] = values;
            }
        }
        catch (JsonException)
        {
            // An entry that doesn't parse still shows who did what and when.
        }
        return result;
    }
}

/// <summary>Who sees which entries: the owner all of them, a director those about their centres.</summary>
public static class AuditLogAccess
{
    /// <summary>The centres whose entries this person sees, or null for every entry in the organisation.</summary>
    public static IReadOnlySet<Guid>? CentresFor(ClaimsPrincipal user)
    {
        var roles = AlagaClaims.RolesOf(user);
        if (roles.Any(r => r.Role == Role.Owner))
        {
            return null;
        }
        // A director sees their centre's entries; a regional manager each of theirs (Milestone 4.3, task 1).
        return roles.Where(r => r.Role is Role.Director or Role.RegionalManager && r.CentreId is not null).Select(r => r.CentreId!.Value).ToHashSet();
    }
}

/// <summary>Reads the audit log, newest first, for the signed-in person.</summary>
public sealed class AuditLogReader(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser)
{
    public const int PageSize = 50;

    /// <summary>
    /// Up to <see cref="PageSize"/> lines older than <paramref name="beforeId"/>, and whether there
    /// are more. A director's entries are picked out of the organisation's, so this reads in batches.
    /// </summary>
    public async Task<(IReadOnlyList<AuditLine> Lines, bool More)> PageAsync(long? beforeId, CancellationToken cancellationToken = default)
    {
        var centres = AuditLogAccess.CentresFor(currentUser.User);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var lines = new List<AuditLine>();
        var cursor = beforeId;
        while (true)
        {
            var batch = await db.AuditLog.AsNoTracking()
                .Where(e => cursor == null || e.Id < cursor)
                .OrderByDescending(e => e.Id)
                .Take(PageSize * 2)
                .ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                return (lines, false);
            }

            var names = await NamesAsync(db, batch, cancellationToken);
            foreach (var entry in batch)
            {
                if (centres is not null && !(await CentreOfAsync(db, entry, centres, cancellationToken) is { } centre && centres.Contains(centre)))
                {
                    continue;
                }
                if (lines.Count == PageSize)
                {
                    return (lines, true);
                }
                var (summary, details) = AuditWords.Describe(entry.EntityType, entry.Action, entry.Changes, names.GetValueOrDefault((entry.EntityType, entry.EntityId)));
                lines.Add(new AuditLine(entry.Id, entry.OccurredAtUtc, entry.ActorName, summary, details));
            }
            cursor = batch[^1].Id;
        }
    }

    /// <summary>Current names of the organisations, centres and rooms a batch mentions.</summary>
    private static async Task<Dictionary<(string, string), string>> NamesAsync(
        AlagaDbContext db, List<AuditEntry> batch, CancellationToken cancellationToken)
    {
        var names = new Dictionary<(string, string), string>();
        var ids = batch.Select(e => Guid.TryParse(e.EntityId, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList();
        foreach (var o in await db.Organisations.Where(o => ids.Contains(o.Id)).Select(o => new { o.Id, o.Name }).ToListAsync(cancellationToken))
        {
            names[("Organisation", o.Id.ToString())] = o.Name;
        }
        foreach (var c in await db.Centres.Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken))
        {
            names[("Centre", c.Id.ToString())] = c.Name;
        }
        foreach (var r in await db.Rooms.Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken))
        {
            names[("Room", r.Id.ToString())] = r.Name;
        }
        foreach (var c in await db.Children.Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.FirstName, c.LastName }).ToListAsync(cancellationToken))
        {
            names[("Child", c.Id.ToString())] = $"{c.FirstName} {c.LastName}";
        }
        foreach (var c in await db.Contacts.Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.FullName }).ToListAsync(cancellationToken))
        {
            names[("Contact", c.Id.ToString())] = c.FullName;
        }
        foreach (var l in await db.ChildContacts.Where(l => ids.Contains(l.Id)).Select(l => new { l.Id, l.Contact.FullName }).ToListAsync(cancellationToken))
        {
            names[("ChildContact", l.Id.ToString())] = l.FullName;
        }
        foreach (var a in await db.HealthAlerts.Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.Name }).ToListAsync(cancellationToken))
        {
            names[("HealthAlert", a.Id.ToString())] = a.Name;
        }
        foreach (var a in await db.Announcements.Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.Title }).ToListAsync(cancellationToken))
        {
            names[("Announcement", a.Id.ToString())] = a.Title;
        }
        foreach (var i in await db.Inquiries.Where(i => ids.Contains(i.Id)).Select(i => new { i.Id, i.ChildFirstName, i.ChildLastName }).ToListAsync(cancellationToken))
        {
            names[("Inquiry", i.Id.ToString())] = $"{i.ChildFirstName} {i.ChildLastName}";
        }
        foreach (var f in await db.EnrollmentForms.Where(f => ids.Contains(f.Id)).Select(f => new { f.Id, f.ChildFirstName, f.ChildLastName }).ToListAsync(cancellationToken))
        {
            names[("EnrollmentForm", f.Id.ToString())] = $"{f.ChildFirstName} {f.ChildLastName}";
        }
        foreach (var o in await db.PlaceOffers.Where(o => ids.Contains(o.Id))
            .Select(o => new { o.Id, o.Inquiry.ChildFirstName, o.Inquiry.ChildLastName, Room = o.Room.Name }).ToListAsync(cancellationToken))
        {
            names[("PlaceOffer", o.Id.ToString())] = $"{o.ChildFirstName} {o.ChildLastName}|{o.Room}";
        }
        foreach (var a in await db.DocumentAcknowledgements.Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Document.Kind, a.Document.Version }).ToListAsync(cancellationToken))
        {
            names[("DocumentAcknowledgement", a.Id.ToString())] = $"{Alaga.Web.Documents.DocumentService.Describe(a.Kind)}, version {a.Version}";
        }
        foreach (var m in await db.Staff.Where(m => ids.Contains(m.Id)).Select(m => new { m.Id, m.FullName }).ToListAsync(cancellationToken))
        {
            names[("StaffMember", m.Id.ToString())] = m.FullName;
        }
        // A credential (Milestone 3.3, task 1), a shift (3.4, task 2) and a time clock punch
        // (3.4, task 4) are named by their staff member.
        var credentialStaff = batch.Where(e => e.EntityType is "StaffCredential" or "StaffShift" or "TimePunch" or "TimePunchCorrection")
            .Select(e => (e.EntityType, e.EntityId, Staff: AuditWords.IdIn(e.Changes, "StaffMemberId")))
            .Where(c => c.Staff is not null)
            .ToList();
        if (credentialStaff.Count > 0)
        {
            var staffIds = credentialStaff.Select(c => c.Staff!.Value).Distinct().ToList();
            var staffNames = await db.Staff.Where(m => staffIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.FullName, cancellationToken);
            foreach (var (entityType, entityId, staff) in credentialStaff)
            {
                if (staffNames.TryGetValue(staff!.Value, out var staffName))
                {
                    names[(entityType, entityId)] = staffName;
                }
            }
        }
        // A time off request (3.4, task 5) is named by its staff member; its decision doesn't say who, so look it up.
        var requestIds = batch.Where(e => e.EntityType == "TimeOffRequest" && Guid.TryParse(e.EntityId, out _))
            .Select(e => Guid.Parse(e.EntityId)).Distinct().ToList();
        if (requestIds.Count > 0)
        {
            foreach (var r in await db.TimeOffRequests.Where(r => requestIds.Contains(r.Id))
                .Join(db.Staff, r => r.StaffMemberId, m => m.Id, (r, m) => new { r.Id, m.FullName }).ToListAsync(cancellationToken))
            {
                names[("TimeOffRequest", r.Id.ToString())] = r.FullName;
            }
        }
        foreach (var a in await db.PlannedActivities.Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.Title }).ToListAsync(cancellationToken))
        {
            names[("PlannedActivity", a.Id.ToString())] = a.Title;
        }

        foreach (var t in await db.ClassroomTablets.Where(t => ids.Contains(t.Id)).Select(t => new { t.Id, t.Name }).ToListAsync(cancellationToken))
        {
            names[("ClassroomTablet", t.Id.ToString())] = t.Name;
        }

        // A PIN try is named by its staff member and tablet.
        var unlocks = batch.Where(e => e.EntityType == "TabletUnlock")
            .Select(e => (e.EntityId, Staff: AuditWords.IdIn(e.Changes, "StaffMemberId"), Tablet: AuditWords.IdIn(e.Changes, "TabletId")))
            .ToList();
        if (unlocks.Count > 0)
        {
            var staffIds = unlocks.Select(u => u.Staff).OfType<Guid>().Distinct().ToList();
            var tabletIds = unlocks.Select(u => u.Tablet).OfType<Guid>().Distinct().ToList();
            var staffNames = await db.Staff.Where(m => staffIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.FullName, cancellationToken);
            var tabletNames = await db.ClassroomTablets.Where(t => tabletIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);
            foreach (var (entityId, staff, tablet) in unlocks)
            {
                if (staff is { } s && tablet is { } t && staffNames.TryGetValue(s, out var person) && tabletNames.TryGetValue(t, out var tabletName))
                {
                    names[("TabletUnlock", entityId)] = $"{person}|{tabletName}";
                }
            }
        }

        // An attendance event is named by its child or staff member, and a check-out also by who
        // the child was released to, as "Maya Santos|Ana Santos".
        var attendance = batch.Where(e => e.EntityType == "AttendanceEvent")
            .Select(e => (e.EntityId, Child: AuditWords.IdIn(e.Changes, "ChildId"), Staff: AuditWords.IdIn(e.Changes, "StaffMemberId"),
                PickedUpBy: AuditWords.IdIn(e.Changes, "PickedUpByContactId")))
            .ToList();
        var pickupIds = attendance.Select(a => a.PickedUpBy).OfType<Guid>().Distinct().ToList();
        var pickupNames = pickupIds.Count == 0
            ? []
            : await db.Contacts.Where(c => pickupIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, cancellationToken);
        var people = attendance.SelectMany(a => new[] { a.Child, a.Staff }).OfType<Guid>().Distinct().ToList();
        if (people.Count > 0)
        {
            var who = (await db.Children.Where(c => people.Contains(c.Id)).Select(c => new { c.Id, Name = c.FirstName + " " + c.LastName }).ToListAsync(cancellationToken))
                .Concat(await db.Staff.Where(m => people.Contains(m.Id)).Select(m => new { m.Id, Name = m.FullName }).ToListAsync(cancellationToken))
                .ToDictionary(p => p.Id, p => p.Name);
            foreach (var (entityId, child, staff, pickedUpBy) in attendance)
            {
                if ((child ?? staff) is { } person && who.TryGetValue(person, out var name))
                {
                    names[("AttendanceEvent", entityId)] = pickedUpBy is { } contact && pickupNames.TryGetValue(contact, out var contactName)
                        ? $"{name}|{contactName}"
                        : name;
                }
            }
        }
        // A daily report entry, a report sent, a supply alert sent or a photo consent answer is named by its child.
        var reportChildren = batch.Where(e => e.EntityType is "Incident" or "ReportEntry" or "ReportSend" or "SupplyAlertSend" or "PhotoConsent" or "PhotoTag" or "PhotoLike" or "PhotoComment" or "MessageThread" or "AnnouncementRecipient" or "PhotoEmailSend" or "ImmunizationRecord" or "ObservationChild" or "ChildSchedule")
            .Select(e => (e.EntityType, e.EntityId, Child: AuditWords.IdIn(e.Changes, "ChildId")))
            .ToList();
        // A change to an incident report records only what changed, so its child is the row's
        // (Milestone 1.6, task 1); a signed report's PDF is named by its report's child (task 2).
        var incidentIds = batch.Where(e => e.EntityType == "Incident" || e.EntityType == "IncidentPdf")
            .Select(e => e.EntityType == "IncidentPdf" ? AuditWords.IdIn(e.Changes, "IncidentId") : Guid.TryParse(e.EntityId, out var id) ? id : null)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        if (incidentIds.Count > 0)
        {
            var incidentChildren = await db.Incidents.Where(i => incidentIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.ChildId, cancellationToken);
            reportChildren = reportChildren
                .Select(r => r.EntityType == "Incident" && r.Child is null && Guid.TryParse(r.EntityId, out var id) && incidentChildren.TryGetValue(id, out var child)
                    ? (r.EntityType, r.EntityId, (Guid?)child)
                    : r)
                .ToList();
            reportChildren.AddRange(batch.Where(e => e.EntityType == "IncidentPdf")
                .Select(e => ("IncidentPdf", e.EntityId,
                    AuditWords.IdIn(e.Changes, "IncidentId") is { } incident && incidentChildren.TryGetValue(incident, out var child) ? (Guid?)child : null)));
        }
        // A move to another centre is named by its child; a move made or cancelled records only
        // what changed, so its child is the row's (Milestone 4.3, task 3).
        var moveIds = batch.Where(e => e.EntityType == "ChildMove" && AuditWords.IdIn(e.Changes, "ChildId") is null)
            .Select(e => Guid.TryParse(e.EntityId, out var id) ? id : (Guid?)null)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var moveChildren = moveIds.Count > 0
            ? await db.ChildMoves.Where(m => moveIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.ChildId, cancellationToken)
            : [];
        reportChildren.AddRange(batch.Where(e => e.EntityType == "ChildMove")
            .Select(e => ("ChildMove", e.EntityId,
                AuditWords.IdIn(e.Changes, "ChildId") ?? (Guid.TryParse(e.EntityId, out var id) && moveChildren.TryGetValue(id, out var child) ? child : (Guid?)null))));
        // A medication authorization, and a dose given under it, is named by its child and
        // medication, from the authorization, which is never deleted (Milestone 1.6, tasks 4 and 5).
        var medicationEntries = batch.Where(e => e.EntityType is "MedicationAuthorization" or "MedicationDose")
            .Select(e => (e.EntityType, e.EntityId,
                Id: e.EntityType == "MedicationDose" ? AuditWords.IdIn(e.Changes, "AuthorizationId") : Guid.TryParse(e.EntityId, out var id) ? id : (Guid?)null))
            .ToList();
        var medicationIds = medicationEntries.Select(e => e.Id).OfType<Guid>().Distinct().ToList();
        if (medicationIds.Count > 0)
        {
            var medications = await db.MedicationAuthorizations.Where(m => medicationIds.Contains(m.Id))
                .Select(m => new { m.Id, Child = m.ChildId, m.Medication })
                .ToListAsync(cancellationToken);
            var medicationChildren = medications.Select(m => m.Child).Distinct().ToList();
            var medicationChildNames = await db.Children.Where(c => medicationChildren.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.FirstName + " " + c.LastName, cancellationToken);
            var byId = medications.ToDictionary(m => m.Id);
            foreach (var (entityType, entityId, id) in medicationEntries)
            {
                if (id is { } key && byId.TryGetValue(key, out var m))
                {
                    names[(entityType, entityId)] = $"{medicationChildNames.GetValueOrDefault(m.Child)}|{m.Medication}";
                }
            }
        }
        // A message is named by its conversation's child (Milestone 1.5, task 1).
        var messageThreads = batch.Where(e => e.EntityType == "Message")
            .Select(e => (e.EntityId, Thread: AuditWords.IdIn(e.Changes, "ThreadId")))
            .ToList();
        var threadIds = messageThreads.Select(m => m.Thread).OfType<Guid>().Distinct().ToList();
        if (threadIds.Count > 0)
        {
            var threadChildren = await db.MessageThreads.Where(t => threadIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.ChildId, cancellationToken);
            reportChildren.AddRange(messageThreads.Select(m => ("Message", m.EntityId,
                m.Thread is { } t && threadChildren.TryGetValue(t, out var child) ? (Guid?)child : null)));
        }
        var reportChildIds = reportChildren.Select(r => r.Child).OfType<Guid>().Distinct().ToList();
        if (reportChildIds.Count > 0)
        {
            var childNames = await db.Children.Where(c => reportChildIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.FirstName + " " + c.LastName, cancellationToken);
            foreach (var (entityType, entityId, child) in reportChildren)
            {
                if (child is { } c && childNames.TryGetValue(c, out var name))
                {
                    names[(entityType, entityId)] = name;
                }
            }
        }
        return names;
    }

    /// <summary>The centre an entry is about, if any: from the change itself, or from the row as it is now.</summary>
    private static async Task<Guid?> CentreOfAsync(
        AlagaDbContext db, AuditEntry entry, IReadOnlySet<Guid> centres, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(entry.EntityId, out var id))
        {
            return null;
        }
        return entry.EntityType switch
        {
            "Centre" => id,
            "Room" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Rooms.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "RoleAssignment" => AuditWords.CentreIn(entry.Changes)
                ?? await db.RoleAssignments.Where(r => r.Id == id).Select(r => r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "Child" => AuditWords.CentreIn(entry.Changes) ?? await CentreOfChildAsync(db, id, cancellationToken),
            "AttendanceEvent" => AuditWords.CentreIn(entry.Changes),
            "ReportEntry" => AuditWords.CentreIn(entry.Changes),
            "Incident" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Incidents.Where(i => i.Id == id).Select(i => (Guid?)i.CentreId).SingleOrDefaultAsync(cancellationToken),
            "MedicationDose" => AuditWords.CentreIn(entry.Changes),
            "MedicationAuthorization" => AuditWords.CentreIn(entry.Changes)
                ?? await db.MedicationAuthorizations.Where(m => m.Id == id).Select(m => (Guid?)m.CentreId).SingleOrDefaultAsync(cancellationToken),
            "IncidentPdf" => await db.Incidents.Where(i => i.Id == AuditWords.IdIn(entry.Changes, "IncidentId")).Select(i => (Guid?)i.CentreId).SingleOrDefaultAsync(cancellationToken),
            "ReportSend" => AuditWords.CentreIn(entry.Changes),
            "SupplyAlertSend" => AuditWords.CentreIn(entry.Changes),
            "PhotoEmailSend" => AuditWords.CentreIn(entry.Changes),
            "MenuPublication" => AuditWords.CentreIn(entry.Changes),
            "CentreDocument" => AuditWords.CentreIn(entry.Changes),
            "PlannedActivity" => AuditWords.CentreIn(entry.Changes)
                ?? await db.PlannedActivities.Where(a => a.Id == id).Select(a => (Guid?)a.CentreId).SingleOrDefaultAsync(cancellationToken),
            "Observation" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Observations.Where(o => o.Id == id).Select(o => (Guid?)o.CentreId).SingleOrDefaultAsync(cancellationToken),
            "DocumentAcknowledgement" => await db.CentreDocuments.Where(d => d.Id == AuditWords.IdIn(entry.Changes, "DocumentId"))
                .Select(d => (Guid?)d.CentreId).SingleOrDefaultAsync(cancellationToken),
            // A menu item taken off the menu is gone, so a change before then finds its centre
            // in the entry that added it.
            "MenuItem" => AuditWords.CentreIn(entry.Changes)
                ?? await db.MenuItems.Where(m => m.Id == id).Select(m => (Guid?)m.CentreId).SingleOrDefaultAsync(cancellationToken)
                ?? AuditWords.CentreIn(await db.AuditLog
                    .Where(a => a.EntityType == entry.EntityType && a.EntityId == entry.EntityId && a.Action == AuditAction.Added)
                    .Select(a => a.Changes)
                    .FirstOrDefaultAsync(cancellationToken) ?? "{}"),
            "TabletUnlock" => AuditWords.CentreIn(entry.Changes),
            "ClassroomTablet" => AuditWords.CentreIn(entry.Changes)
                ?? await db.ClassroomTablets.Where(t => t.Id == id).Select(t => (Guid?)t.CentreId).SingleOrDefaultAsync(cancellationToken),
            "StaffShift" or "TimePunch" or "TimePunchCorrection" => AuditWords.CentreIn(entry.Changes),
            "SeriousOccurrence" or "SeriousOccurrenceStep" or "SeriousOccurrenceNotice" => AuditWords.CentreIn(entry.Changes),
            "EmergencyRollCall" => AuditWords.CentreIn(entry.Changes)
                ?? await db.EmergencyRollCalls.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "EmergencyRollCallEntry" => AuditWords.CentreIn(entry.Changes)
                ?? await db.EmergencyRollCallEntries.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "Hazard" or "HazardStep" or "SeriousOccurrenceAnalysis" => AuditWords.CentreIn(entry.Changes),
            "SafetyDrill" => AuditWords.CentreIn(entry.Changes)
                ?? await db.SafetyDrills.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "TimeOffRequest" => await db.TimeOffRequests.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "StaffMember" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Staff.Where(m => m.Id == id).Select(m => (Guid?)m.CentreId).SingleOrDefaultAsync(cancellationToken),
            "StaffCredential" => await db.Staff.Where(m => m.Id == AuditWords.IdIn(entry.Changes, "StaffMemberId"))
                .Select(m => (Guid?)m.CentreId).SingleOrDefaultAsync(cancellationToken),
            "ChildContact" => await CentreOfChildAsync(db, AuditWords.IdIn(entry.Changes, "ChildId")
                ?? await db.ChildContacts.Where(l => l.Id == id).Select(l => (Guid?)l.ChildId).SingleOrDefaultAsync(cancellationToken), cancellationToken),
            "PhotoConsent" or "PhotoTag" or "PhotoLike" or "PhotoComment" or "ImmunizationRecord" or "ObservationChild" or "ChildSchedule" => await CentreOfChildAsync(db, AuditWords.IdIn(entry.Changes, "ChildId"), cancellationToken),
            // A move belongs to both centres: shown to the managers of either (Milestone 4.3, task 3).
            "ChildMove" => await db.ChildMoves.Where(m => m.Id == id)
                .Select(m => (Guid?)(centres.Contains(m.FromCentreId) ? m.FromCentreId : m.ToCentreId))
                .SingleOrDefaultAsync(cancellationToken),
            "Photo" => AuditWords.CentreIn(entry.Changes),
            "MessageThread" => AuditWords.CentreIn(entry.Changes)
                ?? await db.MessageThreads.Where(t => t.Id == id).Select(t => (Guid?)t.CentreId).SingleOrDefaultAsync(cancellationToken),
            "Announcement" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Announcements.Where(a => a.Id == id).Select(a => (Guid?)a.CentreId).SingleOrDefaultAsync(cancellationToken),
            "Inquiry" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Inquiries.Where(i => i.Id == id).Select(i => (Guid?)i.CentreId).SingleOrDefaultAsync(cancellationToken),
            "EnrollmentForm" => AuditWords.CentreIn(entry.Changes)
                ?? await db.EnrollmentForms.Where(f => f.Id == id).Select(f => (Guid?)f.CentreId).SingleOrDefaultAsync(cancellationToken),
            "PlaceOffer" => AuditWords.CentreIn(entry.Changes)
                ?? await db.PlaceOffers.Where(o => o.Id == id).Select(o => (Guid?)o.CentreId).SingleOrDefaultAsync(cancellationToken),
            "AnnouncementRecipient" => await CentreOfChildAsync(db, AuditWords.IdIn(entry.Changes, "ChildId"), cancellationToken),
            "Message" => await db.MessageThreads.Where(t => t.Id == AuditWords.IdIn(entry.Changes, "ThreadId")).Select(t => (Guid?)t.CentreId).SingleOrDefaultAsync(cancellationToken),
            "HealthAlert" => await CentreOfChildAsync(db, AuditWords.IdIn(entry.Changes, "ChildId")
                ?? await db.HealthAlerts.Where(a => a.Id == id).Select(a => (Guid?)a.ChildId).SingleOrDefaultAsync(cancellationToken), cancellationToken),
            // A contact can be linked to children at several centres; a director sees the changes
            // to a contact of any child at one of their centres.
            "Contact" => (await db.ChildContacts.Where(l => l.ContactId == id).Select(l => l.Child.CentreId).Distinct().ToListAsync(cancellationToken))
                .Select(c => (Guid?)c).FirstOrDefault(c => centres.Contains(c!.Value)),
            _ => null,
        };
    }

    private static async Task<Guid?> CentreOfChildAsync(AlagaDbContext db, Guid? childId, CancellationToken cancellationToken) =>
        childId is null
            ? null
            : await db.Children.Where(c => c.Id == childId).Select(c => (Guid?)c.CentreId).SingleOrDefaultAsync(cancellationToken);
}
