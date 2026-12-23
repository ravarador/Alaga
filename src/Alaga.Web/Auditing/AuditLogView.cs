using System.Security.Claims;
using System.Text.Json;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Auditing;

/// <summary>
/// One line of the audit log screen: when, who, and what changed, in words. Its times are in
/// <paramref name="Zone"/>, the time zone of the centre it is about.
/// </summary>
public sealed record AuditLine(long Id, DateTimeOffset OccurredAtUtc, string Who, string Summary, IReadOnlyList<string> Details, TimeZoneInfo Zone);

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
        ["Organisation"] = "[audit thing] organisation",
        ["Centre"] = "[audit thing] centre",
        ["Room"] = "[audit thing] room",
        ["RoleAssignment"] = "[audit thing] role",
        ["Child"] = "[audit thing] child",
        ["Contact"] = "[audit thing] contact",
        ["ChildContact"] = "[audit thing] pickup and contact details for",
        ["HealthAlert"] = "[audit thing] health alert",
        ["StaffMember"] = "[audit thing] staff member",
        ["ClassroomTablet"] = "[audit thing] classroom tablet",
        ["MenuItem"] = "[audit thing] menu item",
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
        "PinHash", "RevokedAtUtc", "ReportSendTime", "SleepCheckMinutes", "WaitlistPolicy", "TurnsEighteenOn", "HowToPay",
    };

    // A setting that every new centre starts with says nothing until somebody changes it.
    private static bool IsAsNew(string field, string? value) =>
        field == "ConcernAnswerDays" && value == Alaga.Ratios.ParentConcernRules.DefaultAnswerDays.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // Yes-or-no settings that only some centres, or some centres' staff, have: a "no" on an added row
    // says nothing about it.
    private static readonly HashSet<string> QuietWhenNo = new(StringComparer.Ordinal) { "StandsInForSupervisor", "HasNoGrant", "ParentsCheckIn" };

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
        ["IsGuardian"] = "[audit field] Guardian",
        ["IsEmergencyContact"] = "Emergency contact",
        ["Pickup"] = "Pickup",
        ["PickupNote"] = "Pickup note",
        ["Kind"] = "Kind",
        ["IsSevere"] = "Severe",
        ["Instructions"] = "What staff do",
        ["Qualification"] = "Qualification",
        ["QualificationReference"] = "Registration number or reference",
        ["EndDate"] = "Last day",
        ["TurnsEighteenOn"] = "Turns 18 on",
        ["StandsInForSupervisor"] = "Takes the supervisor's place",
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
        ["ReportNotificationsOff"] = "Daily report notifications",
        ["MessageNotificationsOff"] = "Message notifications",
        ["AnnouncementNotificationsOff"] = "Announcement notifications",
        ["PhotoNotificationsOff"] = "Photo notifications",
        ["WaitlistPolicy"] = "Waitlist policy",
        ["ClaimRemindersOff"] = "Monthly claim reminders",
        ["HasNoGrant"] = "No agreement for the province's grant",
        ["HowToPay"] = "How families pay",
        ["ParentsCheckIn"] = "Parents check children in and out",
        ["ConcernAnswerDays"] = "First answer to a parent's concern within (business days)",
    };

    // A guardian's email settings (Milestone 1.5, task 3), what they want no notifications of (gaps in the
    // plan, task 4), and a centre's reminders of its monthly claim (Alberta plan, task 11): shown as "on"
    // or "off", and not at all on a new row that has them on, as every new one does.
    private static readonly HashSet<string> EmailSettings = new(StringComparer.Ordinal)
    {
        "ReportEmailsOff", "MessageEmailsOff", "AnnouncementEmailsOff", "PhotoEmailsOff", "ClaimRemindersOff",
        "ReportNotificationsOff", "MessageNotificationsOff", "AnnouncementNotificationsOff", "PhotoNotificationsOff",
    };

    /// <summary>
    /// The names the app's own jobs and links record changes under, kept in English in the log and
    /// translated as shown (Milestone 4.4, task 5c). A person's name is shown as it was recorded.
    /// </summary>
    public static readonly IReadOnlyList<string> SystemActors =
    [
        "Unknown",
        Alaga.Web.Reports.SupplyAlertSending.ActorName,
        Alaga.Web.Reports.ScheduledReportSending.ActorName,
        Alaga.Web.Enrollment.EnrollmentStarting.ActorName,
        Alaga.Web.Enrollment.InquiryService.ActorName,
        Alaga.Web.Push.TabletPushing.ActorName,
        Alaga.Web.Push.FamilyPushing.ActorName,
        Alaga.Web.Children.ChildMoving.ActorName,
        Alaga.Web.Photos.PhotoEmailSending.ActorName,
        Alaga.Web.Announcements.AnnouncementSending.ActorName,
        Alaga.Web.Enrollment.OfferService.ActorName,
    ];

    /// <summary>
    /// The texts the log translates by value rather than by a key written out in the code, so a
    /// test can check each has French: the things and fields named in summaries, the verbs, and
    /// the app's own names.
    /// </summary>
    public static IEnumerable<string> TextsChosenAtRunTime =>
        Things.Values.Concat(Fields.Values).Concat(IncidentParts.Select(p => p.Label)).Concat(SystemActors)
            .Concat(new[] { "Added", "Removed", "Changed" }.SelectMany(verb => new[] { verb + " {0}", verb + " {0} {1}" }))
            .Concat(new[] { "Time off approved: {0}", "Time off declined: {0}", "Time off changed: {0}" });

    /// <summary>Who made a change, as the log shows it.</summary>
    public static string Who(string actorName) =>
        SystemActors.Contains(actorName, StringComparer.Ordinal) ? Words.Of(actorName) : Support.SupportRules.ShowActor(actorName);

    /// <summary>
    /// The summary and details for one entry. <paramref name="currentName"/> names the row when the
    /// change itself doesn't, for example a room whose capacity changed. Times in the details are in
    /// <paramref name="zone"/>, the centre's; Eastern time when none is given. A word that differs
    /// from one province to another, such as a kind of staff, is the one of <paramref name="province"/>,
    /// the centre's; Ontario's when none is given.
    /// </summary>
    public static (string Summary, IReadOnlyList<string> Details) Describe(
        string entityType, AuditAction action, string changesJson, string? currentName, TimeZoneInfo? zone = null, string province = Provinces.Ontario)
    {
        zone ??= Alaga.Shared.DisplayTime.DefaultTimeZone;
        var changes = Parse(changesJson);
        if (entityType == "AttendanceEvent")
        {
            return DescribeAttendance(changes, currentName, zone);
        }
        if (entityType == "TabletUnlock")
        {
            return DescribeUnlock(changes, currentName);
        }
        if (entityType == "NotificationDevice")
        {
            // What the browser gave the site to reach it by says nothing to a reader.
            var device = Alaga.Web.Push.DeviceNames.InWords(Value(changes, "Name", "new") ?? Value(changes, "Name", "old") ?? currentName ?? "Browser");
            return (action switch
            {
                AuditAction.Added => Words.Of("Notifications turned on: {0}", device),
                AuditAction.Deleted => Words.Of("Notifications turned off: {0}", device),
                _ => Words.Of("Notifications turned on again: {0}", device),
            }, []);
        }
        if (entityType == "ReportEntry")
        {
            return DescribeReportEntry(changes, currentName, zone);
        }
        if (entityType == "Incident")
        {
            return DescribeIncident(action, changes, currentName, zone);
        }
        if (entityType == "MedicationAuthorization")
        {
            return DescribeMedication(action, changes, currentName);
        }
        if (entityType == "MedicationDose")
        {
            return DescribeDose(changes, currentName, zone);
        }
        if (entityType == "IncidentPdf")
        {
            return (Words.Of("Signed incident report kept as a PDF: {0}", currentName ?? Words.Of("a child")), []);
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
                photoDetails.Add(Words.Of("Caption: {0}", caption));
            }
            if (DateTimeOffset.TryParse(Value(changes, "TakenAtUtc", action == AuditAction.Deleted ? "old" : "new"),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var taken))
            {
                photoDetails.Add(Words.Of("Taken: {0}", Alaga.Shared.DisplayTime.Format(taken, zone)));
            }
            return (action == AuditAction.Deleted ? Words.Of("Photo removed") : Words.Of("Photo added"), photoDetails);
        }
        if (entityType == "PhotoTag")
        {
            return (action == AuditAction.Deleted
                ? Words.Of("Taken out of a photo: {0}", currentName ?? Words.Of("a child"))
                : Words.Of("In a photo: {0}", currentName ?? Words.Of("a child")), []);
        }
        if (entityType is "PhotoLike" or "PhotoComment")
        {
            // Milestone 1.4, task 4: "Photo liked: Maya Santos", by whom, and a comment's words.
            var side = action == AuditAction.Deleted ? "old" : "new";
            var reactionDetails = new List<string>();
            if (Value(changes, "Name", side) is { } by)
            {
                reactionDetails.Add(Words.Of("By: {0}", by));
            }
            if (Value(changes, "Text", side) is { } text)
            {
                reactionDetails.Add(Words.Of("Comment: {0}", text));
            }
            var reactionChild = currentName ?? Words.Of("a child");
            return ((action == AuditAction.Deleted, entityType == "PhotoLike") switch
            {
                (true, true) => Words.Of("Photo like removed: {0}", reactionChild),
                (true, false) => Words.Of("Photo comment removed: {0}", reactionChild),
                (false, true) => Words.Of("Photo liked: {0}", reactionChild),
                _ => Words.Of("Photo comment: {0}", reactionChild),
            }, reactionDetails);
        }
        if (entityType == "Message")
        {
            // Milestone 1.5, task 1: "Message from the family: Maya Santos", who wrote and what.
            var fromFamily = Value(changes, "FromFamily", "new") == "true";
            var messageDetails = new List<string>();
            if (Value(changes, "SenderName", "new") is { } sender)
            {
                messageDetails.Add(Words.Of("From: {0}", sender));
            }
            if (Value(changes, "Text", "new") is { } words)
            {
                messageDetails.Add(Words.Of("Message: {0}", words));
            }
            return (fromFamily ? Words.Of("Message from the family: {0}", currentName ?? Words.Of("a child")) : Words.Of("Message to the family: {0}", currentName ?? Words.Of("a child")), messageDetails);
        }
        if (entityType == "Announcement")
        {
            // Milestone 1.5, task 2: "Announcement scheduled: Closed Monday", then "sent" or "cancelled".
            var announcementTitle = Value(changes, "Title", "new") ?? currentName ?? Words.Of("an announcement");
            if (action == AuditAction.Added)
            {
                var announcementDetails = new List<string>();
                if (Value(changes, "SendAtLocal", "new") is { } at
                    && DateTime.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var sendAt))
                {
                    announcementDetails.Add(Words.Of("To go: {0}", Alaga.Web.Announcements.AnnouncementService.Describe(sendAt)));
                }
                if (Value(changes, "Text", "new") is { } words)
                {
                    announcementDetails.Add(Words.Of("Announcement: {0}", words));
                }
                return (Words.Of("Announcement written: {0}", announcementTitle), announcementDetails);
            }
            if (Value(changes, "SentAtUtc", "new") is not null)
            {
                var emailCount = Value(changes, "EmailCount", "new");
                return (Words.Of("Announcement sent: {0}", announcementTitle), emailCount is null ? [] : [Words.Of("Emails: {0}", emailCount)]);
            }
            if (Value(changes, "CancelledAtUtc", "new") is not null)
            {
                return (Words.Of("Announcement cancelled: {0}", announcementTitle), []);
            }
            return (Words.Of("Announcement changed: {0}", announcementTitle), []);
        }
        if (entityType == "Inquiry")
        {
            // Milestone 2.5, task 1: "Inquiry received: Noah Tremblay", from the public form.
            var child = $"{Value(changes, "ChildFirstName", "new")} {Value(changes, "ChildLastName", "new")}".Trim();
            var inquiryDetails = new List<string>();
            if (Value(changes, "ParentName", "new") is { } parent)
            {
                inquiryDetails.Add(Words.Of("From: {0}", parent));
            }
            if (Enum.TryParse<Alaga.Data.Entities.CareProgram>(Value(changes, "Program", "new"), out var wantedCare))
            {
                inquiryDetails.Add(Words.Of("Kind of care: {0}", Alaga.Data.Rules.AgeGroupNames.Program(wantedCare)));
            }
            if (action == AuditAction.Added)
            {
                return (Words.Of("Inquiry received: {0}", (child.Length > 0 ? child : currentName ?? Words.Of("a child"))), inquiryDetails);
            }
            // Milestone 2.5, task 2: the waitlist's changes.
            var named = currentName ?? (child.Length > 0 ? child : Words.Of("a child"));
            if (changes.ContainsKey("ClosedAtUtc"))
            {
                return Value(changes, "ClosedAtUtc", "new") is null
                    ? (Words.Of("Back on the waitlist: {0}", named), [])
                    : (Words.Of("Taken off the waitlist: {0}", named), Value(changes, "ClosedReason", "new") is { } why ? [Words.Of("Why: {0}", why)] : []);
            }
            if (changes.ContainsKey("Priority"))
            {
                var priority = Enum.TryParse<Alaga.Data.Entities.WaitlistPriority>(Value(changes, "Priority", "new"), out var given)
                    ? Alaga.Web.Enrollment.WaitlistRules.Describe(given)
                    : Value(changes, "Priority", "new") ?? "None";
                return (Words.Of("Waitlist priority set: {0}", named), [Words.Of("Priority: {0}", priority)]);
            }
            if (changes.ContainsKey("Program"))
            {
                return (Words.Of("Kind of care on the waitlist set: {0}", named), inquiryDetails);
            }
            return (Words.Of("Inquiry changed: {0}", named), inquiryDetails);
        }
        if (entityType == "EnrollmentForm")
        {
            // Milestone 2.5, task 4: the forms' own fields are in the signed PDF, not repeated here.
            var formChild = currentName
                ?? ($"{Value(changes, "ChildFirstName", "new")} {Value(changes, "ChildLastName", "new")}".Trim() is { Length: > 0 } typedChild ? typedChild : Words.Of("a child"));
            if (action == AuditAction.Added)
            {
                return (Words.Of("Enrollment forms started: {0}", formChild), []);
            }
            return Value(changes, "SignedAtUtc", "new") is not null
                ? (Words.Of("Enrollment forms signed: {0}", formChild), Value(changes, "SignedByName", "new") is { } signer ? [Words.Of("Signed by: {0}", signer)] : [])
                : (Words.Of("Enrollment forms saved: {0}", formChild), []);
        }
        if (entityType == "PlaceOffer")
        {
            return DescribeOffer(action, changes, currentName);
        }
        if (entityType == "MenuPublication")
        {
            // Milestone 2.6, task 1: "Menu published to families: January 2027".
            return DateOnly.TryParse(Value(changes, "Month", "new"), System.Globalization.CultureInfo.InvariantCulture, out var month)
                ? (Words.Of("Menu published to families: {0}", Dates.Format(month, "MMMM yyyy")), [])
                : (Words.Of("Menu published to families"), []);
        }
        if (entityType == "AllergyListPosting")
        {
            // Gaps in the plan, task 10: "Allergy list put up", how many children were on it, and by whom.
            var onList = int.TryParse(Value(changes, "Children", "new"), System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : (int?)null;
            List<string> about = [];
            if (onList is > 0)
            {
                about.Add(onList == 1 ? Words.Of("1 child is on it") : Words.Of("{0} children are on it", onList));
            }
            if (Value(changes, "PostedByName", "new") is { } by)
            {
                about.Add(Words.Of("By: {0}", by));
            }
            return (onList == 0 ? Words.Of("Allergy list taken down: no child is on it any more") : Words.Of("Allergy list put up"), about);
        }
        if (entityType == "CentreDocument")
        {
            // Milestone 2.6, task 2: "Document published to families: Parent handbook, version 2".
            var documentKind = Enum.TryParse<Alaga.Data.Entities.DocumentKind>(Value(changes, "Kind", "new"), out var givenKind)
                ? Alaga.Web.Documents.DocumentService.Describe(givenKind)
                : Words.Of("Document");
            var documentVersion = Value(changes, "Version", "new");
            return (Words.Of("Document published to families: {0}{1}", documentKind, (documentVersion is null ? "" : Words.Of(", version {0}", documentVersion))),
                Value(changes, "Title", "new") is { } documentTitle ? [Words.Of("Title: {0}", documentTitle)] : []);
        }
        if (entityType == "DocumentAcknowledgement")
        {
            return (Words.Of("Document signed by a family: {0}", currentName ?? Words.Of("a document")),
                Value(changes, "SignedByName", "new") is { } documentSigner ? [Words.Of("Signed by: {0}", documentSigner)] : []);
        }
        if (entityType == "AnnouncementRecipient")
        {
            return (Words.Of("Announcement reached the family of: {0}", currentName ?? Words.Of("a child")), []);
        }
        if (entityType == "MessageThread")
        {
            return (action == AuditAction.Added
                ? Words.Of("Conversation with the family started: {0}", currentName ?? Words.Of("a child"))
                : Words.Of("Family's messages read by the centre: {0}", currentName ?? Words.Of("a child")), []);
        }
        if (entityType == "PhotoConsent")
        {
            // Milestone 1.4, task 1: "Photo consent given: Maya Santos", with who in the family answered.
            var given = Value(changes, "IsGiven", "new") == "true";
            var givenBy = Value(changes, "GivenBy", "new");
            return (given ? Words.Of("Photo consent given: {0}", currentName ?? Words.Of("a child")) : Words.Of("Photo consent declined: {0}", currentName ?? Words.Of("a child")),
                givenBy is null ? [] : [Words.Of("Answered by: {0}", givenBy)]);
        }
        if (entityType == "Observation")
        {
            // Milestone 3.1, task 1: the children are named in the entries beside it.
            if (action == AuditAction.Added)
            {
                var observationDetails = new List<string>();
                if (int.TryParse(Value(changes, "Foundations", "new"), out var foundations) && foundations > 0)
                {
                    observationDetails.Add(FoundationsOf((LearningFoundation)foundations, province));
                }
                else if (Enum.TryParse<LearningFoundation>(Value(changes, "Foundations", "new"), out var named) && named != LearningFoundation.None)
                {
                    observationDetails.Add(FoundationsOf(named, province));
                }
                if (Value(changes, "SharedWithFamily", "new") == "true")
                {
                    observationDetails.Add(Words.Of("Shared with the family"));
                }
                return (Words.Of("Observation logged"), observationDetails);
            }
            if (changes.ContainsKey("SharedWithFamily") && changes.Count == 1)
            {
                return (Value(changes, "SharedWithFamily", "new") == "true" ? Words.Of("Observation shared with the family") : Words.Of("Observation no longer shared with the family"), []);
            }
            return (Words.Of("Observation changed"), []);
        }
        if (entityType == "PlannedActivity")
        {
            // Milestone 3.2, task 1: "Activity planned: Leaf rubbings", with the day and foundations.
            var side = action == AuditAction.Deleted ? "old" : "new";
            var activityTitle = Value(changes, "Title", side) ?? currentName ?? Words.Of("an activity");
            var activityDetails = new List<string>();
            if (DateOnly.TryParse(Value(changes, "Day", side), System.Globalization.CultureInfo.InvariantCulture, out var plannedDay))
            {
                activityDetails.Add(Words.Of("Day: {0}", Alaga.Web.Planner.PlannerRules.Day(plannedDay)));
            }
            if (int.TryParse(Value(changes, "Foundations", side), out var plannedFoundations) && plannedFoundations > 0)
            {
                activityDetails.Add(FoundationsOf((LearningFoundation)plannedFoundations, province));
            }
            else if (Enum.TryParse<LearningFoundation>(Value(changes, "Foundations", side), out var plannedNamed) && plannedNamed != LearningFoundation.None)
            {
                activityDetails.Add(FoundationsOf(plannedNamed, province));
            }
            if (action == AuditAction.Modified && Value(changes, "DoneAtUtc", "new") is not null)
            {
                // Task 2: the entries it put in the children's reports are logged on their own.
                return (Words.Of("Activity marked done: {0}", activityTitle), []);
            }
            return (action switch
            {
                AuditAction.Added => Words.Of("Activity planned: {0}", activityTitle),
                AuditAction.Deleted => Words.Of("Activity taken off the plan: {0}", activityTitle),
                _ => Words.Of("Planned activity changed: {0}", activityTitle),
            }, action == AuditAction.Modified ? [] : activityDetails);
        }
        if (entityType == "ObservationChild")
        {
            return (Words.Of("Observation of: {0}", currentName ?? Words.Of("a child")), []);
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
                immunizationDetails.Add(Words.Of("Received: {0}", receivedOn));
            }
            if (Value(changes, "NextDueOn", "new") is { } nextDueOn)
            {
                immunizationDetails.Add(Words.Of("Updated record due: {0}", nextDueOn));
            }
            return (Words.Of("Immunization recorded: {0}", currentName ?? Words.Of("a child")), immunizationDetails);
        }
        if (entityType == "LeavingPermission")
        {
            // Alberta plan, task 18: "Leaving without a pickup person: Zainab Osman", with what the
            // parent allowed, or that it ended, and who said so.
            var leavesFor = Enum.TryParse<Alaga.Ratios.LeavingFor>(Value(changes, "LeavesFor", "new"), out var goes) ? goes : Alaga.Ratios.LeavingFor.School;
            var isGiven = Value(changes, "IsGiven", "new") == "true";
            var leavesAt = TimeOnly.TryParse(Value(changes, "LeavesAt", "new"), System.Globalization.CultureInfo.InvariantCulture, out var leaves) ? leaves : (TimeOnly?)null;
            var leavingDetails = new List<string>
            {
                Alaga.Web.Children.LeavingRules.Describe(new Alaga.Web.Children.LeavingRow(
                    Guid.Empty, Guid.Empty, leavesFor, isGiven, leavesAt, null, "", default, "")),
            };
            if (Value(changes, "How", "new") is { } how)
            {
                leavingDetails.Add(Words.Of("What staff should know: {0}", how));
            }
            if (Value(changes, "GivenBy", "new") is { } saidBy)
            {
                leavingDetails.Add(Words.Of("Said by: {0}", saidBy));
            }
            return (isGiven
                ? Words.Of("Leaving without a pickup person allowed: {0}", currentName ?? Words.Of("a child"))
                : Words.Of("Leaving without a pickup person ended: {0}", currentName ?? Words.Of("a child")), leavingDetails);
        }
        if (entityType == "AttendanceNotice")
        {
            // Gaps in the plan, task 2: "Word from the family: Maya Santos", with what was said, by whom and
            // how; that nobody answered; or that it was taken back. The name comes as "Maya Santos|Away on …".
            var (noticeChild, noticeText) = currentName?.Split('|', 2) is [var about, var words] ? (about, words) : (currentName ?? Words.Of("a child"), null);
            var noticeDetails = new List<string>();
            if (noticeText is not null)
            {
                noticeDetails.Add(noticeText);
            }
            if (action != AuditAction.Added)
            {
                if (Value(changes, "TakenBackByName", "new") is { } takenBackBy)
                {
                    noticeDetails.Add(Words.Of("Taken back by: {0}", takenBackBy));
                }
                if (Value(changes, "TakenBackFrom", "new") is { } takenBackFrom)
                {
                    noticeDetails.Add(Words.Of("From: {0}", takenBackFrom));
                }
                return (Words.Of("Word from the family taken back: {0}", noticeChild), noticeDetails);
            }
            if (Value(changes, "Note", "new") is { } noticeNote)
            {
                noticeDetails.Add(Words.Of("Note: {0}", noticeNote));
            }
            if (Value(changes, "Kind", "new") == nameof(Alaga.Ratios.AttendanceNoticeKind.NoAnswer))
            {
                return (Words.Of("The family didn't answer: {0}", noticeChild), noticeDetails);
            }
            if (Enum.TryParse<Alaga.Ratios.AwayReason>(Value(changes, "Reason", "new"), out var awayReason))
            {
                noticeDetails.Insert(noticeText is null ? 0 : 1, Words.Of("Reason: {0}", Alaga.Shared.Classroom.NoticeWords.Reason(awayReason)));
            }
            if (Value(changes, "PersonPhone", "new") is { } noticePhone)
            {
                noticeDetails.Add(Words.Of("Phone: {0}", noticePhone));
            }
            if (Value(changes, "ToldBy", "new") is { } toldBy)
            {
                noticeDetails.Add(Words.Of("Said by: {0}", toldBy));
            }
            if (Enum.TryParse<Alaga.Ratios.HeardBy>(Value(changes, "Heard", "new"), out var heard))
            {
                noticeDetails.Add(Alaga.Shared.Classroom.NoticeWords.How(heard));
            }
            return (Words.Of("Word from the family: {0}", noticeChild), noticeDetails);
        }
        if (entityType == "Outing")
        {
            // Gaps in the plan, task 5: "Outing planned: Calgary Zoo, Tuesday, January 5", with what families
            // were told; then "Families reminded" and "Outing ended".
            var outingTitle = currentName ?? Value(changes, "Place", "new") ?? Words.Of("an outing");
            if (action == AuditAction.Added)
            {
                var outingDetails = new List<string>();
                foreach (var (field, heading) in new[]
                {
                    ("HowOften", Words.Of("How often")), ("Activity", Words.Of("What they do")), ("Transportation", Words.Of("How they get there")),
                    ("Supervision", Words.Of("Who watches them")), ("Contact", Words.Of("How to reach staff")), ("Note", Words.Of("Good to know")),
                })
                {
                    if (Value(changes, field, "new") is { } told)
                    {
                        outingDetails.Add(Words.Of("{0}: {1}", heading, told));
                    }
                }
                return (Words.Of("Outing planned: {0}", outingTitle), outingDetails);
            }
            return Value(changes, "EndedAtUtc", "new") is not null
                ? (Words.Of("Outing ended: {0}", outingTitle), Value(changes, "EndedByName", "new") is { } endedBy ? [Words.Of("By: {0}", endedBy)] : [])
                : (Words.Of("Families reminded about an outing: {0}", outingTitle), []);
        }
        if (entityType == "CalendarDay")
        {
            return DescribeCalendarDay(action, changes, currentName);
        }
        if (entityType == "CalendarDayRoom")
        {
            // The name comes as "Toddlers|Closed on Friday, January 15, 2027: Staff training".
            var (dayRoom, dayLine) = currentName?.Split('|', 2) is [var aboutRoom, var onDay] ? (aboutRoom, onDay) : (Words.Of("[audit thing] room"), currentName);
            return (action == AuditAction.Deleted
                ? Words.Of("Room taken off a day in the calendar: {0}", dayRoom)
                : Words.Of("Room added to a day in the calendar: {0}", dayRoom), dayLine is null ? [] : [Words.Of("Day: {0}", dayLine)]);
        }
        if (entityType is "OutingRoom" or "OutingConsent")
        {
            // The name comes as "Toddlers|Calgary Zoo, Tuesday, January 5", or with a child for the room.
            var (outingWho, outingWhich) = currentName?.Split('|', 2) is [var goes, var which] ? (goes, which) : (currentName, null);
            var consentDetails = new List<string>();
            if (outingWhich is not null)
            {
                consentDetails.Add(Words.Of("Outing: {0}", outingWhich));
            }
            if (entityType == "OutingRoom")
            {
                return (action == AuditAction.Deleted
                    ? Words.Of("Room no longer goes on an outing: {0}", outingWho ?? Words.Of("[audit thing] room"))
                    : Words.Of("Room goes on an outing: {0}", outingWho ?? Words.Of("[audit thing] room")), consentDetails);
            }
            if (Value(changes, "SignedByName", "new") is { } signedBy)
            {
                consentDetails.Add(Words.Of("Signed by: {0}", signedBy));
            }
            if (Value(changes, "SignedOn", "new") is { } signedOn)
            {
                consentDetails.Add(Words.Of("Signed on: {0}", signedOn));
            }
            if (Value(changes, "RecordedByName", "new") is { } typedInBy)
            {
                consentDetails.Add(Words.Of("On paper, typed in by: {0}", typedInBy));
            }
            return (Value(changes, "MayGo", "new") == "true"
                ? Words.Of("May go on an outing: {0}", outingWho ?? Words.Of("a child"))
                : Words.Of("Stays behind on an outing: {0}", outingWho ?? Words.Of("a child")), consentDetails);
        }
        if (entityType is "ParentConcern" or "ParentConcernEntry")
        {
            return DescribeConcern(entityType, changes, currentName);
        }
        if (entityType == "IndividualPlan")
        {
            // Gaps in the plan, task 6: "Individualized plan written: Maya Santos", with all it says; then the
            // medication's new date, "Family reminded" and "Individualized plan ended".
            var planChild = currentName ?? Words.Of("a child");
            string? Said(string field) => Value(changes, field, "new");
            var planExpires = DateOnly.TryParse(Said("MedicationExpiresOn"), System.Globalization.CultureInfo.InvariantCulture, out var planDay) ? planDay : (DateOnly?)null;
            if (action == AuditAction.Added)
            {
                var plan = new Alaga.Ratios.IndividualPlanContent(
                    Said("SevereAllergy") == "true", Said("MedicalNeed") == "true", Said("Condition") ?? "", Said("Signs") ?? "", Said("Steps") ?? "",
                    Said("Medication"), Said("CarriedBy"), Said("Prevention"), Said("Devices"), Said("Supports"), Said("Away"), Said("Consulted"), Said("Note"));
                return (Said("ReplacesId") is null ? Words.Of("Individualized plan written: {0}", planChild) : Words.Of("Individualized plan changed: {0}", planChild),
                [
                    Words.Of("What it is for: {0}", Alaga.Ratios.IndividualPlanWords.For(plan)),
                    .. Alaga.Ratios.IndividualPlanWords.Parts(plan, planExpires).Select(p => Words.Of("{0}: {1}", p.Heading, p.Text)),
                ]);
            }
            if (Said("EndedAtUtc") is not null)
            {
                return (Words.Of("Individualized plan ended: {0}", planChild), Said("EndedByName") is { } planEndedBy ? [Words.Of("By: {0}", planEndedBy)] : []);
            }
            return changes.ContainsKey("MedicationExpiresOn")
                ? (Words.Of("New date for the medication in an individualized plan: {0}", planChild),
                    [planExpires is { } newDay ? Alaga.Ratios.IndividualPlanWords.ExpiresText(newDay) : Words.Of("No date is kept any more.")])
                : (Words.Of("Family reminded about an individualized plan: {0}", planChild), []);
        }
        if (entityType is "IndividualPlanAgreement" or "IndividualPlanReading")
        {
            // The name comes as "Maya Santos", and for a reading as "Maya Santos|Grace Mensah".
            var (agreedFor, readBy) = currentName?.Split('|', 2) is [var forChild, var staffName] ? (forChild, staffName) : (currentName ?? Words.Of("a child"), null);
            var agreedDetails = new List<string>();
            foreach (var (value, words) in new (string?, Func<string, string>)[]
            {
                (readBy, v => Words.Of("By: {0}", v)),
                (Value(changes, "SignedByName", "new"), v => Words.Of("Signed by: {0}", v)),
                (Value(changes, "SignedOn", "new"), v => Words.Of("Signed on: {0}", v)),
                (Value(changes, "RecordedByName", "new"), v => entityType == "IndividualPlanReading" ? Words.Of("Written down by: {0}", v) : Words.Of("On paper, typed in by: {0}", v)),
            })
            {
                if (value is not null)
                {
                    agreedDetails.Add(words(value));
                }
            }
            return (entityType == "IndividualPlanReading"
                ? Words.Of("Individualized plan read: {0}", agreedFor)
                : Words.Of("A parent agreed to an individualized plan: {0}", agreedFor), agreedDetails);
        }
        if (entityType == "ChildSchedule")
        {
            // Milestone 3.4, task 1: "Usual week recorded: Maya Santos", with the days and from when.
            TimeOnly? Recorded(string field) =>
                TimeOnly.TryParse(Value(changes, field, "new"), System.Globalization.CultureInfo.InvariantCulture, out var time) ? time : null;
            var days = Alaga.Web.Children.UsualWeekRules.Week
                .Select(d => Recorded($"{d}Arrives") is { } arrives && Recorded($"{d}Leaves") is { } leaves
                    ? new Alaga.Web.Children.ScheduleDay(d, arrives, leaves, Recorded($"{d}Returns"), Recorded($"{d}LeavesAgain"))
                    : null)
                .OfType<Alaga.Web.Children.ScheduleDay>()
                .ToList();
            var weekDetails = new List<string> { Alaga.Web.Children.UsualWeekRules.Describe(days) };
            if (Value(changes, "StartsOn", "new") is { } startsOn)
            {
                weekDetails.Add(Words.Of("From: {0}", startsOn));
            }
            return (Words.Of("Usual week recorded: {0}", currentName ?? Words.Of("a child")), weekDetails);
        }
        if (entityType == "SupportSession")
        {
            // Milestone 4.5, task 1: "Support session opened by Sam Lee", with the reason, then
            // "Support session ended" when it is ended early (one that runs out changes no row).
            if (action == AuditAction.Added)
            {
                return (Words.Of("Support session opened by {0}", Value(changes, "SupportName", "new") ?? Words.Of("Alaga support")),
                    Value(changes, "Reason", "new") is { } supportReason ? [Words.Of("Reason: {0}", supportReason)] : []);
            }
            return (Words.Of("Support session ended"), []);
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
                    moveDetails.Add(Words.Of("First day at the new centre: {0}", movesOn));
                }
                return (Value(changes, "MovedAtUtc", "new") is not null
                    ? Words.Of("Moved to another centre: {0}", currentName ?? Words.Of("a child"))
                    : Words.Of("Move to another centre planned: {0}", currentName ?? Words.Of("a child")), moveDetails);
            }
            return Value(changes, "CancelledAtUtc", "new") is not null
                ? (Words.Of("Move to another centre cancelled: {0}", currentName ?? Words.Of("a child")), [])
                : (Words.Of("Moved to another centre: {0}", currentName ?? Words.Of("a child")), []);
        }
        if (entityType == "StaffShift")
        {
            // Milestone 3.4, task 2: "Shift planned: Grace Mensah", with the day, room and times.
            var side = action == AuditAction.Deleted ? "old" : "new";
            var shiftDetails = new List<string>();
            if (DateOnly.TryParse(Value(changes, "Day", side), System.Globalization.CultureInfo.InvariantCulture, out var shiftDay))
            {
                shiftDetails.Add(Words.Of("Day: {0}", Alaga.Web.Planner.PlannerRules.Day(shiftDay)));
            }
            if (TimeOnly.TryParse(Value(changes, "StartsAt", side), System.Globalization.CultureInfo.InvariantCulture, out var shiftStarts)
                && TimeOnly.TryParse(Value(changes, "EndsAt", side), System.Globalization.CultureInfo.InvariantCulture, out var shiftEnds))
            {
                shiftDetails.Add(Words.Of("From {0} to {1}", Alaga.Web.Schedule.ScheduleRules.Time(shiftStarts), Alaga.Web.Schedule.ScheduleRules.Time(shiftEnds)));
            }
            if (Value(changes, "BreakMinutes", side) is { } shiftBreak && shiftBreak != "0")
            {
                shiftDetails.Add(Words.Of("Unpaid break: {0} min", shiftBreak));
            }
            return (action switch
            {
                AuditAction.Added => Words.Of("Shift planned: {0}", currentName ?? Words.Of("a staff member")),
                AuditAction.Deleted => Words.Of("Shift removed: {0}", currentName ?? Words.Of("a staff member")),
                _ => Words.Of("Shift changed: {0}", currentName ?? Words.Of("a staff member")),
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
                    requestDetails.Add(Words.Of("Note: {0}", requestNote));
                }
                return (Words.Of("Time off requested: {0}", currentName ?? Words.Of("a staff member")), requestDetails);
            }
            var decided = Value(changes, "State", "new") switch
            {
                nameof(TimeOffState.Approved) => "Time off approved: {0}",
                nameof(TimeOffState.Declined) => "Time off declined: {0}",
                _ => "Time off changed: {0}",
            };
            return (Words.Of(decided, currentName ?? Words.Of("a staff member")), []);
        }
        if (entityType == "EmergencyRollCall")
        {
            // Milestone 3.5, task 3: "Emergency roll call started: Fire alarm", then "Emergency roll call ended".
            return Value(changes, "Reason", "new") is { } rollCallReason
                ? (Words.Of("Emergency roll call started: {0}", rollCallReason), [])
                : (Words.Of("Emergency roll call ended"), Value(changes, "EndedByName", "new") is { } endedBy ? [Words.Of("By: {0}", endedBy)] : []);
        }
        if (entityType == "EmergencyRollCallEntry")
        {
            // Milestone 3.5, task 3: "On the roll call: Maya Santos" when it starts, then "Roll call: accounted for".
            return Value(changes, "Name", "new") is { } rollCallName
                ? (Words.Of("On the roll call: {0}", rollCallName), Value(changes, "RoomName", "new") is { } rollCallRoom ? [Words.Of("Room: {0}", rollCallRoom)] : [])
                : (Words.Of("Roll call: accounted for"), Value(changes, "AccountedByName", "new") is { } accountedBy ? [Words.Of("By: {0}", accountedBy)] : []);
        }
        if (entityType == "SeriousOccurrenceAnalysis")
        {
            // Milestone 3.5, task 6: "Serious occurrence analysis saved: 2026".
            return (Words.Of("Serious occurrence analysis saved: {0}", Value(changes, "Year", "new") ?? Words.Of("a year")), []);
        }
        if (entityType == "Hazard")
        {
            // Milestone 3.5, task 5: "Hazard recorded: Outdoor play space, north gate".
            return (Words.Of("Hazard recorded: {0}", Value(changes, "Location", "new") ?? Words.Of("a hazard")),
                Value(changes, "Description", "new") is { } hazardText ? [hazardText] : []);
        }
        if (entityType == "HazardStep")
        {
            // Milestone 3.5, task 5: "Hazard: Families told", "Hazard: Update", "Hazard: Removed".
            var hazardKind = Value(changes, "Kind", "new");
            var hazardStep = Enum.TryParse<HazardStepKind>(hazardKind, out var parsedHazardStep)
                ? Alaga.Web.Safety.HazardRules.StepText(parsedHazardStep)
                : hazardKind ?? Words.Of("a step");
            return (Words.Of("Hazard: {0}", hazardStep), Value(changes, "Note", "new") is { } hazardNote ? [hazardNote] : []);
        }
        if (entityType == "SafetyDrill")
        {
            // Milestone 3.5, task 4: "Drill recorded: Fire drill".
            var drillKind = Value(changes, "Kind", "new");
            var drillText = Enum.TryParse<SafetyDrillKind>(drillKind, out var parsedDrill)
                ? Alaga.Web.Safety.DrillRules.Describe(parsedDrill)
                : drillKind ?? Words.Of("a drill");
            return (Words.Of("Drill recorded: {0}", drillText), Value(changes, "Notes", "new") is { } drillNotes ? [Words.Of("Notes: {0}", drillNotes)] : []);
        }
        if (entityType == "SeriousOccurrence")
        {
            // Milestone 3.5, task 1: "Serious occurrence started: Category 5: Unplanned disruption of service (Fire)".
            // Never changed or removed.
            var occurrenceDetails = new List<string>();
            if (Value(changes, "WhatHappened", "new") is { } whatHappened)
            {
                occurrenceDetails.Add(Words.Of("What happened: {0}", whatHappened));
            }
            if (Value(changes, "ActionTaken", "new") is { } actionTaken)
            {
                occurrenceDetails.Add(Words.Of("Done straight away: {0}", actionTaken));
            }
            var occurrenceKind = Enum.TryParse<SeriousOccurrenceCategory>(Value(changes, "Category", "new"), out var category)
                ? Alaga.Web.Safety.SeriousOccurrenceRules.Describe(category, Value(changes, "Subcategory", "new"))
                : Words.Of("a serious occurrence");
            return (Words.Of("Serious occurrence started: {0}", occurrenceKind), occurrenceDetails);
        }
        if (entityType == "ReportableIncident")
        {
            // Alberta plan, task 9: "Incident to report started: Missing child". Never changed or removed.
            var incidentDetails = new List<string>();
            if (Value(changes, "WhatHappened", "new") is { } incidentText)
            {
                incidentDetails.Add(Words.Of("What happened: {0}", incidentText));
            }
            if (Value(changes, "ActionTaken", "new") is { } incidentAction)
            {
                incidentDetails.Add(Words.Of("Done straight away: {0}", incidentAction));
            }
            var incidentKind = Value(changes, "Kind", "new");
            return (Words.Of("Incident to report started: {0}", Enum.TryParse<ReportableIncidentKind>(incidentKind, out var parsedIncident)
                ? Alaga.Web.Safety.ReportableIncidentRules.Describe(parsedIncident)
                : incidentKind ?? ""), incidentDetails);
        }
        if (entityType == "ReportableIncidentStep")
        {
            // Alberta plan, task 9: "Incident to report: Reported to Child Care Licensing", with the reference and note.
            var incidentStepDetails = new List<string>();
            if (Value(changes, "Reference", "new") is { } incidentReference)
            {
                incidentStepDetails.Add(Words.Of("Reference: {0}", incidentReference));
            }
            if (Value(changes, "Note", "new") is { } incidentNote)
            {
                incidentStepDetails.Add(Words.Of("Note: {0}", incidentNote));
            }
            var incidentStep = Enum.TryParse<ReportableIncidentStepKind>(Value(changes, "Kind", "new"), out var parsedIncidentStep)
                ? Alaga.Web.Safety.ReportableIncidentRules.StepText(parsedIncidentStep, bool.TryParse(Value(changes, "NotNeeded", "new"), out var notNeeded) && notNeeded)
                : Words.Of("Step recorded");
            return (Words.Of("Incident to report: {0}", incidentStep), incidentStepDetails);
        }
        if (entityType == "SeriousOccurrenceNotice")
        {
            // Milestone 3.5, task 2: "Posting notice prepared", with what it says.
            var noticeDetails = new List<string>();
            if (Value(changes, "Summary", "new") is { } noticeSummary)
            {
                noticeDetails.Add(Words.Of("Summary: {0}", noticeSummary));
            }
            if (Value(changes, "ActionTaken", "new") is { } noticeAction)
            {
                noticeDetails.Add(Words.Of("Action taken: {0}", noticeAction));
            }
            return (Words.Of("Serious occurrence: Posting notice prepared"), noticeDetails);
        }
        if (entityType == "SeriousOccurrenceStep")
        {
            // Milestone 3.5, task 1: "Serious occurrence: Reported to the ministry", with the reference and note.
            var stepDetails = new List<string>();
            if (Value(changes, "Reference", "new") is { } stepReference)
            {
                stepDetails.Add(Words.Of("Reference: {0}", stepReference));
            }
            if (Value(changes, "Note", "new") is { } stepNote)
            {
                stepDetails.Add(Words.Of("Note: {0}", stepNote));
            }
            var stepKind = Enum.TryParse<SeriousOccurrenceStepKind>(Value(changes, "Kind", "new"), out var parsedStep)
                ? Alaga.Web.Safety.SeriousOccurrenceRules.StepText(parsedStep)
                : Words.Of("Step recorded");
            return (Words.Of("Serious occurrence: {0}", stepKind), stepDetails);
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
                correctionDetails.Add(Words.Of("At: {0}", Alaga.Shared.DisplayTime.Format(addedAt, zone)));
            }
            if (Value(changes, "Reason", "new") is { } correctionReason)
            {
                correctionDetails.Add(Words.Of("Reason: {0}", correctionReason));
            }
            var voids = Value(changes, "VoidsPunchId", "new") is not null;
            return (voids ? Words.Of("Punch voided: {0}", currentName ?? Words.Of("a staff member")) : Words.Of("Punch added: {0}", currentName ?? Words.Of("a staff member")), correctionDetails);
        }
        if (entityType == "TimePunch")
        {
            // Milestone 3.4, task 4: "Clocked in: Grace Mensah". A punch is never changed or removed.
            var punchKind = Enum.TryParse<TimePunchKind>(Value(changes, "Kind", "new"), out var parsedPunch) ? parsedPunch : (TimePunchKind?)null;
            var punchDetails = new List<string>();
            if (Value(changes, "TabletId", "new") is not null)
            {
                punchDetails.Add(Words.Of("On a classroom tablet"));
            }
            return (Words.Of("{0}: {1}", punchKind is { } pk ? Alaga.Web.Schedule.TimeClockRules.Describe(pk) : Words.Of("Time clock punch"), currentName ?? Words.Of("a staff member")), punchDetails);
        }
        if (entityType == "StaffCredential")
        {
            // Milestone 3.3, task 1: "Credential recorded: Grace Mensah", with what and its days.
            var credentialDetails = new List<string>();
            if (Enum.TryParse<StaffCredentialKind>(Value(changes, "Kind", "new"), out var credentialKind))
            {
                credentialDetails.Add(Alaga.Web.Staff.CredentialRules.Describe(credentialKind, province));
                if (Value(changes, "IssuedOn", "new") is { } issuedOn)
                {
                    credentialDetails.Add(Words.Of("{0}: {1}", Alaga.Web.Staff.CredentialRules.IssuedLabel(credentialKind), issuedOn));
                }
                if (Value(changes, "ExpiresOn", "new") is { } expiresOn)
                {
                    credentialDetails.Add(Words.Of("{0}: {1}", Alaga.Web.Staff.CredentialRules.ExpiresLabel(credentialKind), expiresOn));
                }
            }
            return (Words.Of("Credential recorded: {0}", currentName ?? Words.Of("a staff member")), credentialDetails);
        }
        if (entityType == "CentrePolicy")
        {
            // Gaps in the plan, task 1: "Policy, for staff training: Sleep supervision", with what the centre said about it.
            var policyName = Value(changes, "Title", "new") ?? Alaga.Web.Staff.TrainingRules.NameOf(Value(changes, "PolicyKey", "new") ?? "");
            var policyDetails = new List<string>();
            if (Value(changes, "IsUsed", "new") != "true")
            {
                policyDetails.Add(Value(changes, "Note", "new") is { } why ? Words.Of("Not kept at this centre: {0}", why) : Words.Of("No longer on the list"));
                return (Words.Of("Policy, for staff training: {0}", policyName), policyDetails);
            }
            if (ClaimDay(changes, "ChangedOn") is { } policyChangedOn)
            {
                policyDetails.Add(Value(changes, "Note", "new") is { } whatChanged
                    ? Words.Of("Last changed {0}: {1}", Alaga.Web.Staff.TrainingRules.Day(policyChangedOn), whatChanged)
                    : Words.Of("Last changed {0}", Alaga.Web.Staff.TrainingRules.Day(policyChangedOn)));
            }
            if (ClaimDay(changes, "TrainedSince") is { } trainedSince)
            {
                policyDetails.Add(Words.Of("Training counts from {0}", Alaga.Web.Staff.TrainingRules.Day(trainedSince)));
            }
            if (int.TryParse(Value(changes, "RepeatMonths", "new"), System.Globalization.CultureInfo.InvariantCulture, out var repeatMonths))
            {
                policyDetails.Add(Words.Of("Training again: {0}", Alaga.Web.Staff.TrainingRules.RepeatText(repeatMonths).ToLowerInvariant()));
            }
            return (Words.Of("Policy, for staff training: {0}", policyName), policyDetails);
        }
        if (entityType == "StaffTraining")
        {
            // Gaps in the plan, task 1: "Training on policies recorded: December 22, 2026", with how it was
            // done and what it was about; or removed, once. Named by its day and its policies.
            var trainingParts = currentName?.Split('|', 2) ?? [];
            var trainingDay = trainingParts.Length > 0 ? trainingParts[0] : Words.Of("a day no longer on file");
            if (action != AuditAction.Added)
            {
                return (Words.Of("Training on policies removed: {0}", trainingDay), []);
            }
            var trainingDetails = new List<string>();
            if (Value(changes, "How", "new") is { } howTrained)
            {
                trainingDetails.Add(Words.Of("How: {0}", howTrained));
            }
            if (trainingParts.Length > 1)
            {
                trainingDetails.Add(Words.Of("About: {0}", trainingParts[1]));
            }
            return (Words.Of("Training on policies recorded: {0}", trainingDay), trainingDetails);
        }
        if (entityType == "StaffTrainingPerson")
        {
            return (Words.Of("Trained on policies: {0}", currentName ?? Words.Of("a staff member")), []);
        }
        if (entityType == "StaffWage")
        {
            // Alberta plan, task 11: "Hourly wage recorded: Grace Mensah", and from when. The amount is
            // left out: only the centre's owner and director see it, on the claim, and more people read this.
            var wageDetails = new List<string>();
            if (ClaimDay(changes, "StartsOn") is { } wageStartsOn)
            {
                wageDetails.Add(Words.Of("From: {0}", Alaga.Web.Claims.ClaimCalendar.Day(wageStartsOn)));
            }
            return (Words.Of("Hourly wage recorded: {0}", currentName ?? Words.Of("a staff member")), wageDetails);
        }
        if (entityType == "ClaimHours")
        {
            // Alberta plan, task 11: "Hours added to the claim by hand: Kofi Asante", with how many, for
            // which month and why; or taken back, once.
            if (action != AuditAction.Added)
            {
                return (Words.Of("Hours added by hand taken off the claim: {0}", currentName ?? Words.Of("someone")), []);
            }
            var hoursDetails = new List<string>();
            if (Enum.TryParse<ClaimHoursKind>(Value(changes, "Kind", "new"), out var hoursKind)
                && int.TryParse(Value(changes, "Minutes", "new"), System.Globalization.CultureInfo.InvariantCulture, out var claimMinutes))
            {
                hoursDetails.Add(Words.Of("{0}: {1}", Alaga.Web.Claims.MonthlyClaimRules.Describe(hoursKind), Alaga.Web.Claims.ClaimCalendar.Hours(claimMinutes)));
            }
            if (ClaimDay(changes, "Month") is { } hoursMonth)
            {
                hoursDetails.Add(Words.Of("For: {0}", Alaga.Web.Claims.ClaimCalendar.Name(hoursMonth)));
            }
            if (Value(changes, "Reason", "new") is { } hoursReason)
            {
                hoursDetails.Add(Words.Of("Reason: {0}", hoursReason));
            }
            return (Words.Of("Hours added to the claim by hand: {0}", currentName ?? Words.Of("someone")), hoursDetails);
        }
        if (entityType == "MonthlyClaim")
        {
            // Alberta plan, task 11: "Monthly claim marked as sent: November 2026", when and its number;
            // or taken back, once.
            var claimMonth = ClaimDay(changes, "Month") is { } sentMonth ? Alaga.Web.Claims.ClaimCalendar.Name(sentMonth) : currentName ?? Words.Of("a month");
            if (action != AuditAction.Added)
            {
                return (Words.Of("Monthly claim no longer marked as sent: {0}", claimMonth), []);
            }
            var claimDetails = new List<string>();
            if (ClaimDay(changes, "SentOn") is { } claimSentOn)
            {
                claimDetails.Add(Words.Of("Sent on: {0}", Alaga.Web.Claims.ClaimCalendar.Day(claimSentOn)));
            }
            if (Value(changes, "Reference", "new") is { } claimReference)
            {
                claimDetails.Add(Words.Of("Confirmation number: {0}", claimReference));
            }
            return (Words.Of("Monthly claim marked as sent: {0}", claimMonth), claimDetails);
        }
        if (entityType is "CentreFee" or "FeePrice")
        {
            return DescribeFee(entityType, action, changes, currentName);
        }
        if (entityType is "ChildBilling" or "ServiceChoice" or "ChildSubsidy" or "ChildCharge")
        {
            return DescribeBilling(entityType, action, changes, currentName);
        }
        if (entityType == "Invoice")
        {
            return DescribeInvoice(action, changes, currentName);
        }
        if (entityType == "FamilyPayment")
        {
            return DescribePayment(action, changes, currentName);
        }
        if (entityType == "PhotoEmailSend")
        {
            // Milestone 1.5, task 3: "Photo update for the family: Maya Santos", with how many and who was emailed.
            var photoDetails = new List<string>();
            if (int.TryParse(Value(changes, "PhotoCount", "new"), out var photoCount))
            {
                photoDetails.Add(photoCount == 1 ? Words.Of("1 new photo") : Words.Of("{0} new photos", photoCount));
            }
            if (EmailedTo(changes) is { } photoEmailed)
            {
                photoDetails.Add(photoEmailed);
            }
            return (Words.Of("Photo update for the family: {0}", currentName ?? Words.Of("a child")), photoDetails);
        }
        if (entityType == "SupplyAlertSend")
        {
            return (Words.Of("Supply alert sent: {0}", currentName ?? Words.Of("a child")), EmailedTo(changes) is { } emailed ? [emailed] : []);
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
        // "Added room Busy Bees": the verb comes first, the thing and its name after.
        var summary = name is null
            ? Words.Of(verb + " {0}", Words.Of(thing))
            : Words.Of(verb + " {0} {1}", Words.Of(thing), Show(name, nameField, province));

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
                        (null, _) => Words.Of("Tablet PIN set"),
                        (_, null) => Words.Of("Tablet PIN removed"),
                        _ => Words.Of("Tablet PIN changed"),
                    });
                    continue;
                }
                if (field == "RevokedAtUtc")
                {
                    details.Add(values.GetValueOrDefault("new") is null ? Words.Of("Revoking undone") : Words.Of("Revoked: it can no longer be used"));
                    continue;
                }
                if (field == "ProfilePhotoId")
                {
                    // Two photo ids side by side would mean nothing to a reader.
                    details.Add((values.GetValueOrDefault("old"), values.GetValueOrDefault("new")) switch
                    {
                        (null, _) => Words.Of("Photo added"),
                        (_, null) => Words.Of("Photo removed"),
                        _ => Words.Of("Photo replaced"),
                    });
                    continue;
                }
                var label = Fields.GetValueOrDefault(field, field);
                details.Add(Words.Of("{0}: {1} → {2}", Words.Of(label), Show(values.GetValueOrDefault("old"), field, province), Show(values.GetValueOrDefault("new"), field, province)));
            }
        }
        else
        {
            foreach (var (field, values) in changes)
            {
                if (Hidden.Contains(field) || field == nameField || IsAsNew(field, values.GetValueOrDefault("new"))
                    || (QuietWhenEmpty.Contains(field) && values.GetValueOrDefault(action == AuditAction.Deleted ? "old" : "new") is null)
                    || ((EmailSettings.Contains(field) || QuietWhenNo.Contains(field)) && values.GetValueOrDefault(action == AuditAction.Deleted ? "old" : "new") is null or "false"))
                {
                    continue;
                }
                var label = Fields.GetValueOrDefault(field, field);
                details.Add(Words.Of("{0}: {1}", Words.Of(label), Show(values.GetValueOrDefault(action == AuditAction.Deleted ? "old" : "new"), field, province)));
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
        Dictionary<string, Dictionary<string, string?>> changes, string? person, TimeZoneInfo zone)
    {
        var kind = Enum.TryParse<Alaga.Ratios.AttendanceKind>(Value(changes, "Kind", "new"), out var k) ? k : (Alaga.Ratios.AttendanceKind?)null;
        var leftFor = Enum.TryParse<Alaga.Ratios.LeavingFor>(Value(changes, "LeftFor", "new"), out var l) ? l : (Alaga.Ratios.LeavingFor?)null;
        var what = kind switch
        {
            Alaga.Ratios.AttendanceKind.ChildCheckedIn => Words.Of("[attendance log] checked in"),
            Alaga.Ratios.AttendanceKind.ChildCheckedOut when leftFor == Alaga.Ratios.LeavingFor.School => Words.Of("[attendance log] left for school"),
            Alaga.Ratios.AttendanceKind.ChildCheckedOut when leftFor == Alaga.Ratios.LeavingFor.Home => Words.Of("[attendance log] left on their own"),
            Alaga.Ratios.AttendanceKind.ChildCheckedOut => Words.Of("[attendance log] checked out"),
            Alaga.Ratios.AttendanceKind.ChildAbsent => Words.Of("[attendance log] marked absent"),
            Alaga.Ratios.AttendanceKind.ChildMoved => Words.Of("[attendance log] moved to another room"),
            Alaga.Ratios.AttendanceKind.StaffSignedIn => Words.Of("[attendance log] signed in to a room"),
            Alaga.Ratios.AttendanceKind.StaffSignedOut => Words.Of("[attendance log] signed out of their room"),
            _ => null,
        };
        // A check-out names the person as "Maya Santos|Ana Santos": the child, and who they went home with.
        var (name, releasedTo) = person?.Split('|') is [var child, var contact] ? (child, contact) : (person, null);
        var summary = kind == Alaga.Ratios.AttendanceKind.Undone || what is null
            ? Words.Of("Attendance: an earlier entry undone")
            : Words.Of("Attendance: {0} {1}", name ?? Words.Of("someone"), what);
        var details = new List<string>();
        if (releasedTo is not null)
        {
            details.Add(Words.Of("Released to: {0}", releasedTo));
        }
        if (DateTimeOffset.TryParse(Value(changes, "OccurredAtUtc", "new"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var occurred))
        {
            details.Add(Words.Of("Happened: {0}", Alaga.Shared.DisplayTime.Format(occurred, zone)));
        }
        if (Value(changes, "RecordedByContactId", "new") is not null)
        {
            // Who it was is the entry's own name: the account that recorded it.
            details.Add(Words.Of("By the parent, on their own phone at the door"));
        }
        if (Value(changes, "Note", "new") is { } note)
        {
            details.Add(Words.Of("Note: {0}", note));
        }
        return (summary, details);
    }

    /// <summary>
    /// A daily report entry (Milestone 1.3, task 1): "Daily report: Maya Santos, meal", with the
    /// entry in words. <paramref name="child"/> is the child's name.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeReportEntry(
        Dictionary<string, Dictionary<string, string?>> changes, string? child, TimeZoneInfo zone)
    {
        var kind = Enum.TryParse<Alaga.Ratios.ReportEntryKind>(Value(changes, "Kind", "new"), out var k) ? k : (Alaga.Ratios.ReportEntryKind?)null;
        var who = child ?? Words.Of("a child");
        var corrects = Value(changes, "ReplacesEntryId", "new") is not null;
        var summary = kind switch
        {
            null => Words.Of("Daily report: an entry for {0}", who),
            Alaga.Ratios.ReportEntryKind.Removed => Words.Of("Daily report: an entry for {0} removed", who),
            { } entryKind when corrects => Words.Of("Daily report: {0}, {1} corrected", who, Alaga.Shared.Reports.ReportWords.Kind(entryKind).ToLowerInvariant()),
            { } entryKind => Words.Of("Daily report: {0}, {1}", who, Alaga.Shared.Reports.ReportWords.Kind(entryKind).ToLowerInvariant()),
        };
        var details = new List<string>();
        if (kind is { } known and not Alaga.Ratios.ReportEntryKind.Removed && ReportEntryFrom(changes, known) is { } entry)
        {
            details.Add(Words.Of("Entry: {0}", Alaga.Shared.Reports.ReportWords.Describe(entry, zone)));
        }
        if (DateTimeOffset.TryParse(Value(changes, "OccurredAtUtc", "new"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var occurred))
        {
            details.Add(Words.Of("Recorded: {0}", Alaga.Shared.DisplayTime.Format(occurred, zone)));
        }
        // QA BUG-008: why a sleep check was corrected or taken out.
        if (kind is Alaga.Ratios.ReportEntryKind.Removed or Alaga.Ratios.ReportEntryKind.SleepCheck && Value(changes, "Text", "new") is { } reason)
        {
            details.Add(Words.Of("Reason: {0}", reason));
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
        AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? child, TimeZoneInfo zone)
    {
        string Part(string field, string? value) =>
            value is null ? Words.Of("[audit value] none")
            : field == "OccurredAtUtc" && DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at)
                ? Alaga.Shared.DisplayTime.Format(at, zone)
                : value;
        var who = child ?? Words.Of("a child");
        var details = new List<string>();
        if (action == AuditAction.Modified && Value(changes, "SignedAtUtc", "new") is not null)
        {
            // Milestone 1.6, task 2: a guardian signed it.
            return (Words.Of("Incident report signed by the family: {0}", who),
                Value(changes, "SignedByName", "new") is { } signer ? [Words.Of("Signed by: {0}", signer)] : []);
        }
        if (action == AuditAction.Modified && int.TryParse(Value(changes, "FamilyEmailCount", "new"), out var emailed))
        {
            return (Words.Of("Incident report sent to the family: {0}", who), [emailed switch
            {
                0 => Words.Of("Not emailed (no guardian email on file): on their page only"),
                1 => Words.Of("Emailed to 1 guardian"),
                _ => Words.Of("Emailed to {0} guardians", emailed),
            }]);
        }
        if (action == AuditAction.Modified)
        {
            foreach (var (field, label) in IncidentParts)
            {
                if (changes.TryGetValue(field, out var values))
                {
                    details.Add(Words.Of("{0}: {1} → {2}", Words.Of(label), Part(field, values.GetValueOrDefault("old")), Part(field, values.GetValueOrDefault("new"))));
                }
            }
            return (Words.Of("Incident report corrected: {0}", who), details);
        }
        var side = action == AuditAction.Deleted ? "old" : "new";
        foreach (var (field, label) in IncidentParts)
        {
            var value = Value(changes, field, side);
            if (value is not null || field == "Injury")
            {
                details.Add(Words.Of("{0}: {1}", Words.Of(label), Part(field, value)));
            }
        }
        return (action == AuditAction.Deleted ? Words.Of("Incident report removed: {0}", who) : Words.Of("Incident report logged: {0}", who), details);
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
        var child = parts is { Length: > 0 } && parts[0].Length > 0 ? parts[0] : Words.Of("a child");
        var medication = Value(changes, "Medication", "new") ?? (parts is { Length: 2 } ? parts[1] : null);
        var what = medication is null ? child : $"{child}, {medication}";
        if (action == AuditAction.Modified && Value(changes, "EndedAtUtc", "new") is not null)
        {
            return (Words.Of("Medication authorization ended: {0}", what),
                Value(changes, "EndedByName", "new") is { } by ? [Words.Of("Ended by: {0}", by)] : []);
        }
        if (action != AuditAction.Added)
        {
            return (Words.Of("Medication authorization changed: {0}", what), []);
        }
        var details = new List<string>();
        var times = Alaga.Ratios.MedicationRules.ParseTimes(Value(changes, "Times", "new"));
        if (Value(changes, "Amount", "new") is { } amount)
        {
            details.Add(Words.Of("How much and when: {0} at {1}", amount, Alaga.Ratios.MedicationRules.TimesText(times)));
        }
        if (DateOnly.TryParse(Value(changes, "StartsOn", "new"), System.Globalization.CultureInfo.InvariantCulture, out var starts)
            && DateOnly.TryParse(Value(changes, "EndsOn", "new"), System.Globalization.CultureInfo.InvariantCulture, out var ends))
        {
            details.Add(Words.Of("Dates: {0}", Alaga.Ratios.MedicationRules.DatesText(starts, ends)));
        }
        if (Value(changes, "Instructions", "new") is { } instructions)
        {
            details.Add(Words.Of("Instructions: {0}", instructions));
        }
        if (Value(changes, "AuthorizedByName", "new") is { } signer)
        {
            details.Add(Value(changes, "AuthorizedByRelationship", "new") is { Length: > 0 } relationship
                ? Words.Of("Authorized by: {0} ({1})", signer, relationship)
                : Words.Of("Authorized by: {0}", signer));
        }
        return (Words.Of("Medication authorized: {0}", what), details);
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
        var child = parts is { Length: > 0 } && parts[0].Length > 0 ? parts[0] : Words.Of("a child");
        var details = new List<string>();
        if (action == AuditAction.Added)
        {
            if (parts is { Length: 2 })
            {
                details.Add(Words.Of("Room: {0}", parts[1]));
            }
            if (DateOnly.TryParse(Value(changes, "StartDate", "new"), System.Globalization.CultureInfo.InvariantCulture, out var start))
            {
                details.Add(Words.Of("First day: {0}", Dates.Format(start, "MMMM d, yyyy")));
            }
            if (DateOnly.TryParse(Value(changes, "AnswerBy", "new"), System.Globalization.CultureInfo.InvariantCulture, out var answerBy))
            {
                details.Add(Words.Of("Answer by: {0}", Dates.Format(answerBy, "MMMM d, yyyy")));
            }
            return (Words.Of("Place offered: {0}", child), details);
        }
        return Value(changes, "Answer", "new") switch
        {
            "Accepted" => (Words.Of("Place accepted: {0}", child), details),
            "Declined" => (Words.Of("Place declined: {0}", child), [Words.Of("Still on the waitlist")]),
            "DeclinedAndLeft" => (Words.Of("Place declined: {0}", child), [Words.Of("Asked to come off the waitlist")]),
            _ when Value(changes, "WithdrawnAtUtc", "new") is not null => (Words.Of("Offer withdrawn: {0}", child), details),
            // Milestone 2.5, task 5: the first day came and the forms were signed.
            _ when Value(changes, "ChildId", "new") is not null => (Words.Of("Child started at the centre: {0}", child), []),
            _ => (Words.Of("Offer changed: {0}", child), details),
        };
    }

    private static (string Summary, IReadOnlyList<string> Details) DescribeDose(
        Dictionary<string, Dictionary<string, string?>> changes, string? current, TimeZoneInfo zone)
    {
        var parts = current?.Split('|', 2);
        var child = parts is { Length: > 0 } && parts[0].Length > 0 ? parts[0] : Words.Of("a child");
        var what = parts is { Length: 2 } ? $"{child}, {parts[1]}" : child;
        var details = new List<string>();
        if (DateTimeOffset.TryParse(Value(changes, "GivenAtUtc", "new"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var given))
        {
            details.Add(Words.Of("Given: {0}", Alaga.Shared.DisplayTime.Format(given, zone)));
        }
        if (Value(changes, "Note", "new") is { } note)
        {
            details.Add(Words.Of("Note: {0}", note));
        }
        return (Words.Of("Medication given: {0}", what), details);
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
            details.Add(Words.Of("Sent by the scheduled send"));
        }
        if (int.TryParse(Value(changes, "EntryCount", "new"), out var entries))
        {
            details.Add(Words.Of("Entries: {0}", entries));
        }
        if (EmailedTo(changes) is { } emailed)
        {
            details.Add(emailed);
        }
        return (Words.Of("Daily report sent: {0}{1}", child ?? Words.Of("a child"), day), details);
    }

    /// <summary>How many guardians something sent to a family was emailed to, in words.</summary>
    private static string? EmailedTo(Dictionary<string, Dictionary<string, string?>> changes) =>
        int.TryParse(Value(changes, "EmailCount", "new"), out var emails)
            ? emails switch
            {
                0 => Words.Of("Not emailed (no guardian email on file, or they turned these emails off): on their page only"),
                1 => Words.Of("Emailed to 1 guardian"),
                _ => Words.Of("Emailed to {0} guardians", emails),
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
        var person = parts?[0] ?? Words.Of("someone");
        var tablet = parts is { Length: 2 } ? parts[1] : Words.Of("a classroom tablet");
        var what = Value(changes, "Outcome", "new") switch
        {
            nameof(TabletUnlockOutcome.Unlocked) => Words.Of("{0} unlocked {1}", person, tablet),
            nameof(TabletUnlockOutcome.WrongPin) => Words.Of("wrong PIN for {0} on {1}", person, tablet),
            nameof(TabletUnlockOutcome.WhileLockedOut) => Words.Of("{0} tried {1} while locked out", person, tablet),
            nameof(TabletUnlockOutcome.Cleared) => Words.Of("lockout cleared for {0} on {1}", person, tablet),
            _ => Words.Of("{0} on {1}", person, tablet),
        };
        // Milestone 1.7, task 5: checked on the tablet with no connection, and sent when it reconnected.
        var offline = Value(changes, "Offline", "new") == "true";
        return (offline ? Words.Of("Tablet: {0} with no connection (sent later)", what) : Words.Of("Tablet: {0}", what), []);
    }

    /// <summary>
    /// A change to a centre's price list (Alberta plan, task 12): "Added to the price list: Hot lunch",
    /// "Price recorded: Hot lunch" with how much from when, and a line ended or offered again.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeFee(
        string entityType, AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? currentName)
    {
        var fee = Value(changes, "Name", "new") ?? currentName ?? Words.Of("a fee");
        if (entityType == "FeePrice")
        {
            var price = decimal.TryParse(Value(changes, "Amount", "new"), System.Globalization.CultureInfo.InvariantCulture, out var amount) && ClaimDay(changes, "StartsOn") is { } startsOn
                ? Words.Of("{0} from {1}", Alaga.Web.Billing.Money.Format(amount), Alaga.Web.Claims.ClaimCalendar.Name(startsOn))
                : null;
            return (Words.Of("Price recorded: {0}", fee), price is null ? [] : [price]);
        }
        if (action != AuditAction.Added)
        {
            return ClaimDay(changes, "LastMonth") is { } last
                ? (Words.Of("Ended on the price list: {0}", fee), [Words.Of("Last month: {0}", Alaga.Web.Claims.ClaimCalendar.Name(last))])
                : (Words.Of("Back on the price list: {0}", fee), []);
        }
        // Daycare's three fees have no name but their kind.
        var details = new List<string>();
        if (Value(changes, "Name", "new") is not null && Enum.TryParse<FeeKind>(Value(changes, "Kind", "new"), out var kind))
        {
            details.Add(Words.Of("Kind: {0}", Alaga.Web.Billing.FeeKinds.Describe(kind)));
        }
        if (Value(changes, "IsEachTime", "new") == "true")
        {
            details.Add(Words.Of("Charged each time"));
        }
        return (Words.Of("Added to the price list: {0}", fee), details);
    }

    /// <summary>
    /// A change to how a child is billed (Alberta plan, tasks 13 and 14). <paramref name="currentName"/> is the
    /// child, then who pays or the service, then the fee, with a bar between: "Maya Santos|Ana Santos|".
    /// What the family pays instead, how much subsidy it gets, and the amount of a one-time charge are left
    /// out, like a wage: only those who open Billing see them, and regional managers read this too.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeBilling(
        string entityType, AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? currentName)
    {
        var names = currentName?.Split('|') ?? [];
        string? NameAt(int index) => names.ElementAtOrDefault(index) is { Length: > 0 } name ? name : null;
        var child = NameAt(0) ?? Words.Of("a child");
        var details = new List<string>();
        void Add(string? detail)
        {
            if (detail is not null)
            {
                details.Add(detail);
            }
        }
        static string Month(DateOnly month) => Alaga.Web.Claims.ClaimCalendar.Name(month);

        switch (entityType)
        {
            case "ServiceChoice":
                Add(NameAt(1));
                if (action != AuditAction.Added)
                {
                    Add(ClaimDay(changes, "LastMonth") is { } last ? Words.Of("Last month: {0}", Month(last)) : null);
                    return (Words.Of("Optional service stopped: {0}", child), details);
                }
                Add(ClaimDay(changes, "FirstMonth") is { } first ? Words.Of("[month] From: {0}", Month(first)) : null);
                Add(Value(changes, "AgreedByName", "new") is { } agreedBy && ClaimDay(changes, "AgreedOn") is { } agreedOn
                    ? Words.Of("Agreed to by {0} on {1}", agreedBy, Alaga.Web.Claims.ClaimCalendar.Day(agreedOn))
                    : null);
                return (Words.Of("Optional service chosen: {0}", child), details);

            case "ChildSubsidy":
                if (action != AuditAction.Added)
                {
                    return (Words.Of("Subsidy taken back: {0}", child), []);
                }
                Add(ClaimDay(changes, "FirstMonth") is { } from && ClaimDay(changes, "LastMonth") is { } to ? Words.Of("For: {0} to {1}", Month(from), Month(to)) : null);
                Add(Value(changes, "Reference", "new") is { } reference ? Words.Of("Number: {0}", reference) : null);
                return (Words.Of("Subsidy recorded: {0}", child), details);

            case "ChildCharge":
                var kind = Enum.TryParse<ChargeKind>(Value(changes, "Kind", "new"), out var charged) ? charged : (ChargeKind?)null;
                Add(NameAt(1));
                if (action != AuditAction.Added)
                {
                    return (Words.Of("One-time charge taken back: {0}", child), details);
                }
                Add(ClaimDay(changes, "ChargedOn") is { } chargedOn ? Words.Of("For: {0}", Alaga.Web.Claims.ClaimCalendar.Day(chargedOn)) : null);
                Add(Value(changes, "Note", "new") is { } note ? Words.Of("Note: {0}", note) : null);
                Add(Value(changes, "AgreedByName", "new") is { } parent && ClaimDay(changes, "AgreedOn") is { } parentAgreedOn
                    ? Words.Of("Agreed to by {0} on {1}", parent, Alaga.Web.Claims.ClaimCalendar.Day(parentAgreedOn))
                    : null);
                return (kind == ChargeKind.Credit ? Words.Of("Credit recorded: {0}", child) : Words.Of("One-time charge recorded: {0}", child), details);

            default:
                Add(ClaimDay(changes, "StartsOn") is { } startsOn ? Words.Of("[month] From: {0}", Month(startsOn)) : null);
                Add(Value(changes, "NoInvoice", "new") == "true" ? Words.Of("No invoice") : null);
                Add(NameAt(1) is { } payer ? Words.Of("Paid by: {0}", payer) : null);
                Add(NameAt(2) is { } fee ? Words.Of("Fee: {0}", fee) : null);
                Add(Value(changes, "OwnAmount", "new") is not null ? Words.Of("Pays another amount than the price list's") : null);
                Add(Value(changes, "Reason", "new") is { } reason ? Words.Of("Reason: {0}", reason) : null);
                Add(ClaimDay(changes, "LastDay") is { } lastDay ? Words.Of("Last day: {0}", Alaga.Web.Claims.ClaimCalendar.Day(lastDay)) : null);
                return (Words.Of("Billing recorded: {0}", child), details);
        }
    }

    /// <summary>
    /// An invoice made, emailed or cancelled (Alberta plan, task 14). <paramref name="currentName"/> is its
    /// number and who pays: "12|Ana Santos". Its total is left out, as in <see cref="DescribeBilling"/>.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeInvoice(
        AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? currentName)
    {
        var names = currentName?.Split('|', 2) ?? [];
        var invoice = names.Length == 2 ? Words.Of("{0}, {1}", names[0], names[1]) : "";
        if (action == AuditAction.Added)
        {
            return (Words.Of("Invoice made: {0}", invoice),
                ClaimDay(changes, "Month") is { } month ? [Words.Of("For: {0}", Alaga.Web.Claims.ClaimCalendar.Name(month))] : []);
        }
        if (Value(changes, "CancelledAtUtc", "new") is not null)
        {
            return (Words.Of("Invoice cancelled: {0}", invoice), Value(changes, "CancelReason", "new") is { } reason ? [Words.Of("Reason: {0}", reason)] : []);
        }
        return (Words.Of("Invoice emailed: {0}", invoice), Value(changes, "EmailedTo", "new") is { } to ? [Words.Of("To: {0}", to)] : []);
    }

    /// <summary>
    /// A payment recorded, money given back, or either taken back (Alberta plan, task 15), with who paid as
    /// <paramref name="currentName"/>. The amount is left out, as in <see cref="DescribeBilling"/>.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribePayment(
        AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? currentName)
    {
        var name = currentName ?? "";
        if (action != AuditAction.Added)
        {
            return (Words.Of("Payment removed: {0}", name), []);
        }
        var details = new List<string>();
        if (ClaimDay(changes, "PaidOn") is { } day)
        {
            details.Add(Words.Of("Day: {0}", Alaga.Web.Claims.ClaimCalendar.Day(day)));
        }
        if (Enum.TryParse<PaymentMethod>(Value(changes, "Method", "new"), out var method))
        {
            details.Add(Words.Of("How: {0}", Alaga.Web.Billing.PaymentMethods.Describe(method)));
        }
        if (Value(changes, "Reference", "new") is { } reference)
        {
            details.Add(Words.Of("Reference: {0}", reference));
        }
        var isGivenBack = Value(changes, "Amount", "new")?.StartsWith('-') == true;
        return (isGivenBack ? Words.Of("Money given back: {0}", name) : Words.Of("Payment recorded: {0}", name), details);
    }

    /// <summary>
    /// A day in a centre's calendar (gaps in the plan, task 7): "Put in the calendar: Closed on Friday, January
    /// 15, 2027: Staff training", what was changed about it, that families know, or that it was taken out.
    /// <paramref name="current"/> is what it says now.
    /// </summary>
    /// <summary>
    /// What a parent raised (gaps in the plan, task 11), "Parent's concern: Ana Santos", and what was added to
    /// it since. Both are only ever added. <paramref name="concern"/> comes as "Ana Santos|Maya Santos", with
    /// the child it is about, if any.
    /// </summary>
    private static (string Summary, IReadOnlyList<string> Details) DescribeConcern(
        string entityType, Dictionary<string, Dictionary<string, string?>> changes, string? concern)
    {
        var (parent, child) = concern?.Split('|', 2) is [var by, var about] ? (by, about) : (concern ?? Value(changes, "RaisedByName", "new") ?? Words.Of("a parent"), null);
        var details = new List<string>();
        var way = Enum.TryParse<Alaga.Ratios.ConcernWay>(Value(changes, "Way", "new"), out var given) ? given : (Alaga.Ratios.ConcernWay?)null;
        if (entityType == "ParentConcern")
        {
            if (child is not null)
            {
                details.Add(Words.Of("About: {0}", child));
            }
            if (way is { } raised)
            {
                details.Add(Words.Of("How they raised it: {0}", Alaga.Ratios.ParentConcernWords.Way(raised)));
            }
            if (Value(changes, "Text", "new") is { } said)
            {
                details.Add(Words.Of("What they said: {0}", said));
            }
            if (Value(changes, "OwnerOnly", "new") == "true")
            {
                details.Add(Words.Of("Only the owner sees it."));
            }
            return (Words.Of("Parent's concern: {0}", parent), details);
        }
        if (Enum.TryParse<Alaga.Ratios.ConcernEntryKind>(Value(changes, "Kind", "new"), out var kind))
        {
            details.Add(Alaga.Ratios.ParentConcernWords.Entry(kind, way));
        }
        if (Value(changes, "Text", "new") is { } text)
        {
            details.Add(text);
        }
        return (Words.Of("Added to a parent's concern: {0}", parent), details);
    }

    private static (string Summary, IReadOnlyList<string> Details) DescribeCalendarDay(
        AuditAction action, Dictionary<string, Dictionary<string, string?>> changes, string? current)
    {
        var what = current ?? Words.Of("a day no longer on file");
        if (action == AuditAction.Added)
        {
            var added = new List<string>();
            if (CalendarEntryIn(changes) is { } entry)
            {
                what = Alaga.Ratios.CalendarWords.Line(entry, DateOnly.MinValue);
                if (entry.Note is { } note)
                {
                    added.Add(Words.Of("{0}: {1}", Words.Of("Good to know"), note));
                }
                if (entry.IsUnplanned)
                {
                    added.Add(Words.Of("Nobody saw it coming."));
                }
            }
            return (Words.Of("Put in the calendar: {0}", what), added);
        }
        if (Value(changes, "RemovedAtUtc", "new") is not null)
        {
            return (Words.Of("Taken out of the calendar: {0}", what), Value(changes, "RemovedByName", "new") is { } removedBy ? [Words.Of("By: {0}", removedBy)] : []);
        }
        if (!changes.ContainsKey("ChangedAtUtc"))
        {
            return (Words.Of("Families know what the calendar says: {0}", what), []);
        }
        var details = new List<string>();
        void Changed(string label, string field, Func<string, string> show)
        {
            if (changes.TryGetValue(field, out var values))
            {
                string Shown(string which) => values.GetValueOrDefault(which) is { Length: > 0 } value ? show(value) : Words.Of("[audit value] none");
                details.Add(Words.Of("{0}: {1} → {2}", label, Shown("old"), Shown("new")));
            }
        }
        static string Day(string value) => DateOnly.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var day) ? Dates.Format(day, "dddd, MMMM d, yyyy") : value;
        static string Time(string value) => TimeOnly.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var time) ? Dates.Format(time, "h:mm tt") : value;
        Changed(Words.Of("Kind"), "Kind", value => Enum.TryParse<Alaga.Ratios.CalendarKind>(value, out var kind) ? Alaga.Ratios.CalendarWords.Kind(kind) : value);
        // One day moved is one change, not two.
        var moved = new[] { "old", "new" }.All(which => Value(changes, "FirstDay", which) is { } first && first == Value(changes, "LastDay", which));
        Changed(moved ? Words.Of("Day") : Words.Of("First day"), "FirstDay", Day);
        if (!moved)
        {
            Changed(Words.Of("Last day"), "LastDay", Day);
        }
        Changed(Words.Of("Starts at"), "StartsAt", Time);
        Changed(Words.Of("Ends at"), "EndsAt", Time);
        Changed(Words.Of("Name"), "Title", value => Words.Of(value));
        Changed(Words.Of("Good to know"), "Note", value => value);
        if (changes.ContainsKey("IsUnplanned"))
        {
            details.Add(Value(changes, "IsUnplanned", "new") == "true" ? Words.Of("Nobody saw it coming.") : Words.Of("It was planned."));
        }
        return (Words.Of("Changed in the calendar: {0}", what), details);
    }

    /// <summary>What a day in the calendar said when it was put in, or null when the entry doesn't say.</summary>
    private static Alaga.Ratios.CalendarEntry? CalendarEntryIn(Dictionary<string, Dictionary<string, string?>> changes)
    {
        DateOnly? Day(string field) => DateOnly.TryParse(Value(changes, field, "new"), System.Globalization.CultureInfo.InvariantCulture, out var day) ? day : null;
        TimeOnly? Time(string field) => TimeOnly.TryParse(Value(changes, field, "new"), System.Globalization.CultureInfo.InvariantCulture, out var time) ? time : null;
        return Enum.TryParse<Alaga.Ratios.CalendarKind>(Value(changes, "Kind", "new"), out var kind) && Day("FirstDay") is { } first && Value(changes, "Title", "new") is { } title
            ? new(Guid.Empty, kind, first, Day("LastDay") ?? first, title, Time("StartsAt"), Time("EndsAt"), Value(changes, "Note", "new"),
                IsUnplanned: Value(changes, "IsUnplanned", "new") == "true")
            : null;
    }

    /// <summary>The centre id a change records, old or new, if it records one.</summary>
    public static Guid? CentreIn(string changesJson) => IdIn(changesJson, "CentreId");

    /// <summary>A day kept with the monthly claim, such as the first of its month.</summary>
    private static DateOnly? ClaimDay(Dictionary<string, Dictionary<string, string?>> changes, string field) =>
        DateOnly.TryParse(Value(changes, field, "new"), System.Globalization.CultureInfo.InvariantCulture, out var day) ? day : null;

    /// <summary>The value of an id field a change records, new or old, if it records one.</summary>
    public static Guid? IdIn(string changesJson, string field)
    {
        var changes = Parse(changesJson);
        var value = Value(changes, field, "new") ?? Value(changes, field, "old");
        return Guid.TryParse(value, out var id) ? id : null;
    }

    /// <summary>"Foundations: Belonging, Expression", or "Flight goals: Play and playfulness".</summary>
    private static string FoundationsOf(LearningFoundation foundations, string province) =>
        province == Provinces.Alberta
            ? Words.Of("Flight goals: {0}", Alaga.Shared.Observations.ObservationRules.List(foundations))
            : Words.Of("Foundations: {0}", Alaga.Shared.Observations.ObservationRules.List(foundations));

    private static string Show(string? value, string field, string province) => value switch
    {
        null => Words.Of("[audit value] none"),
        // The id names a file only staff can open; the log says a photo was set, not which.
        _ when field == "ProfilePhotoId" => Words.Of("[audit value] a photo"),
        _ when field == "TimeZoneId" => OpeningHours.TimeZones.FirstOrDefault(z => z.Id == value) is { } choice ? Words.Of(choice.Name) : value,
        _ when field is "OpensAt" or "ClosesAt" or "RestPeriodStartsAt" or "ReportSendTime" && TimeOnly.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var time) => Dates.Format(time, "h:mm tt"),
        _ when field == "AgeGroup" && Enum.TryParse<AgeGroup>(value, out var ageGroup) => AgeGroupNames.Describe(ageGroup),
        _ when field == "Role" && Enum.TryParse<Role>(value, out var role) => RoleNames.Of(role),
        _ when field == "Province" => Provinces.Name(value),
        _ when field == "Meal" && Enum.TryParse<Alaga.Ratios.MealKind>(value, out var meal) => Alaga.Shared.Reports.ReportWords.Meal(meal),
        _ when field == "Date" && DateOnly.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var date) => Dates.Format(date, "dddd, MMMM d, yyyy"),
        _ when field == "Kind" && Enum.TryParse<HealthAlertKind>(value, out var kind) => Children.ChildrenService.KindText(kind),
        _ when field == "Kind" && Enum.TryParse<StaffKind>(value, out var staffKind) => Staff.StaffService.KindText(staffKind, province),
        _ when field == "Qualification" && Enum.TryParse<StaffQualification>(value, out var qualification) => Staff.StaffService.QualificationText(qualification, province),
        _ when field == "Pickup" && Enum.TryParse<PickupPermission>(value, out var pickup) => Children.ChildrenService.PickupText(pickup),
        "true" when EmailSettings.Contains(field) => Words.Of("[audit value] off"),
        "false" when EmailSettings.Contains(field) => Words.Of("[audit value] on"),
        "true" when field.StartsWith("Is", StringComparison.Ordinal) || QuietWhenNo.Contains(field) => Words.Of("[audit value] yes"),
        "false" when field.StartsWith("Is", StringComparison.Ordinal) || QuietWhenNo.Contains(field) => Words.Of("[audit value] no"),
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

        // Each line's times are in the time zone of the centre it is about, and its words are those
        // of the centre's province. A line about no centre, such as the organisation's name, uses the
        // oldest centre's. Most organisations have one zone and one province, and then no line's
        // centre needs looking up for them.
        var places = await db.Centres.AsNoTracking()
            .OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.TimeZoneId, c.Province })
            .ToListAsync(cancellationToken);
        var usual = places.Count > 0 ? (places[0].TimeZoneId, places[0].Province) : (null, Provinces.Ontario);
        var placeOf = places.ToDictionary(c => c.Id, c => (TimeZoneId: (string?)c.TimeZoneId, c.Province));
        var everyCentre = placeOf.Keys.ToHashSet();
        var severalPlaces = placeOf.Values.Distinct().Count() > 1;

        var lines = new List<AuditLine>();
        var cursor = beforeId;
        while (true)
        {
            // An invoice's lines are in the log for the record; here the invoice says it for all of them.
            var batch = await db.AuditLog.AsNoTracking()
                .Where(e => (cursor == null || e.Id < cursor) && e.EntityType != "InvoiceLine")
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
                var centre = centres is null ? null : await CentreOfAsync(db, entry, centres, cancellationToken);
                if (centres is not null && !(centre is { } theirs && centres.Contains(theirs)))
                {
                    continue;
                }
                if (lines.Count == PageSize)
                {
                    return (lines, true);
                }
                if (centres is null && severalPlaces)
                {
                    centre = await CentreOfAsync(db, entry, everyCentre, cancellationToken);
                }
                var (zoneId, province) = centre is { } about && placeOf.TryGetValue(about, out var place) ? place : usual;
                var zone = zoneId is null ? Alaga.Shared.DisplayTime.DefaultTimeZone : CentreTime.Zone(zoneId);
                var (summary, details) = AuditWords.Describe(
                    entry.EntityType, entry.Action, entry.Changes, names.GetValueOrDefault((entry.EntityType, entry.EntityId)), zone, province);
                lines.Add(new AuditLine(entry.Id, entry.OccurredAtUtc, AuditWords.Who(entry.ActorName), summary, details, zone));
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
        // Hours added to a monthly claim by hand are named by whoever they are for, and a sent claim by
        // its month (Alberta plan, task 11).
        foreach (var h in await db.ClaimHours.Where(h => ids.Contains(h.Id))
            .Select(h => new
            {
                h.Id,
                Child = db.Children.Where(c => c.Id == h.ChildId).Select(c => c.FirstName + " " + c.LastName).FirstOrDefault(),
                Staff = db.Staff.Where(m => m.Id == h.StaffMemberId).Select(m => m.FullName).FirstOrDefault(),
            }).ToListAsync(cancellationToken))
        {
            if ((h.Child ?? h.Staff) is { } hoursFor)
            {
                names[("ClaimHours", h.Id.ToString())] = hoursFor;
            }
        }
        foreach (var c in await db.MonthlyClaims.Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.Month }).ToListAsync(cancellationToken))
        {
            names[("MonthlyClaim", c.Id.ToString())] = Alaga.Web.Claims.ClaimCalendar.Name(c.Month);
        }
        await NameBillingAsync(db, batch, names, cancellationToken);
        // A credential (Milestone 3.3, task 1), a shift (3.4, task 2), a time clock punch (3.4, task 4),
        // a wage (Alberta plan, task 11) and a person in a training (gaps in the plan, task 1) are named by
        // their staff member.
        var credentialStaff = batch.Where(e => e.EntityType is "StaffCredential" or "StaffShift" or "TimePunch" or "TimePunchCorrection" or "StaffWage" or "StaffTrainingPerson")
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
        // A training is named by its day and what it was about: "December 22, 2026|Sleep supervision, Fire safety".
        var trainings = await db.StaffTrainings.Where(t => ids.Contains(t.Id)).Select(t => new { t.Id, t.HeldOn, t.Policies }).ToListAsync(cancellationToken);
        if (trainings.Count > 0)
        {
            var policyKeys = trainings.SelectMany(t => StaffTraining.KeysIn(t.Policies)).Distinct().ToList();
            var ownPolicies = (await db.CentrePolicies.Where(p => p.Title != null && policyKeys.Contains(p.PolicyKey))
                    .Select(p => new { p.PolicyKey, p.Title }).Distinct().ToListAsync(cancellationToken))
                .ToLookup(p => p.PolicyKey, p => p.Title!);
            foreach (var t in trainings)
            {
                var about = StaffTraining.KeysIn(t.Policies).Select(k => ownPolicies[k].FirstOrDefault() ?? Alaga.Web.Staff.TrainingRules.NameOf(k));
                names[("StaffTraining", t.Id.ToString())] = $"{Alaga.Web.Staff.TrainingRules.Day(t.HeldOn)}|{string.Join(", ", about)}";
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

        foreach (var d in await db.NotificationDevices.Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.Name }).ToListAsync(cancellationToken))
        {
            names[("NotificationDevice", d.Id.ToString())] = d.Name;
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
                PickedUpBy: AuditWords.IdIn(e.Changes, "PickedUpByContactId") ?? AuditWords.IdIn(e.Changes, "PickedUpByNoticeId")))
            .ToList();
        var pickupIds = attendance.Select(a => a.PickedUpBy).OfType<Guid>().Distinct().ToList();
        var pickupNames = pickupIds.Count == 0
            ? []
            : await db.Contacts.Where(c => pickupIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, cancellationToken);
        // Someone a parent named for that day, who isn't on the pickup list (gaps in the plan, task 2).
        foreach (var named in pickupIds.Count == 0
            ? []
            : await db.AttendanceNotices.Where(n => pickupIds.Contains(n.Id) && n.PersonName != null).Select(n => new { n.Id, n.PersonName }).ToListAsync(cancellationToken))
        {
            pickupNames[named.Id] = named.PersonName!;
        }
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
        // What a family said is named by its child and by what was said, from the row: taking it back changes neither.
        var noticeIds = batch.Where(e => e.EntityType == "AttendanceNotice").Select(e => Guid.TryParse(e.EntityId, out var id) ? id : (Guid?)null).OfType<Guid>().Distinct().ToList();
        if (noticeIds.Count > 0)
        {
            foreach (var notice in await db.AttendanceNotices.Where(n => noticeIds.Contains(n.Id))
                .Join(db.Children, n => n.ChildId, c => c.Id, (n, c) => new { Notice = n, Name = c.FirstName + " " + c.LastName }).ToListAsync(cancellationToken))
            {
                names[("AttendanceNotice", notice.Notice.Id.ToString())] = $"{notice.Name}|{Alaga.Shared.Classroom.NoticeWords.WithDay(notice.Notice.ToRecord())}";
            }
        }
        // An outing is named by where and when; its rooms and answers by the room or child, and by the outing.
        var outingEntries = batch.Where(e => e.EntityType is "Outing" or "OutingRoom" or "OutingConsent")
            .Select(e => (e.EntityType, e.EntityId, About: AuditWords.IdIn(e.Changes, e.EntityType == "OutingRoom" ? "RoomId" : "ChildId"),
                Outing: e.EntityType != "Outing" ? AuditWords.IdIn(e.Changes, "OutingId") : Guid.TryParse(e.EntityId, out var id) ? id : (Guid?)null))
            .ToList();
        var outingIds = outingEntries.Select(e => e.Outing).OfType<Guid>().Distinct().ToList();
        if (outingIds.Count > 0)
        {
            var outings = (await db.Outings.Where(o => outingIds.Contains(o.Id)).ToListAsync(cancellationToken))
                .ToDictionary(o => o.Id, o => Alaga.Ratios.OutingWords.Title(o.ToPlan()));
            var goIds = outingEntries.Select(e => e.About).OfType<Guid>().Distinct().ToList();
            var whoGoes = await db.Children.Where(c => goIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FirstName + " " + c.LastName, cancellationToken);
            foreach (var room in await db.Rooms.Where(r => goIds.Contains(r.Id)).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken))
            {
                whoGoes[room.Id] = room.Name;
            }
            foreach (var (entityType, entityId, about, outing) in outingEntries)
            {
                if (outing is { } key && outings.TryGetValue(key, out var title))
                {
                    names[(entityType, entityId)] = about is { } one && whoGoes.TryGetValue(one, out var goes) ? $"{goes}|{title}" : title;
                }
            }
        }
        // A day in the calendar is named by what it says now; its rooms by the room, and by the day.
        var calendarEntries = batch.Where(e => e.EntityType is "CalendarDay" or "CalendarDayRoom")
            .Select(e => (e.EntityType, e.EntityId, Room: AuditWords.IdIn(e.Changes, "RoomId"),
                Day: e.EntityType != "CalendarDay" ? AuditWords.IdIn(e.Changes, "CalendarDayId") : Guid.TryParse(e.EntityId, out var id) ? id : (Guid?)null))
            .ToList();
        var calendarDayIds = calendarEntries.Select(e => e.Day).OfType<Guid>().Distinct().ToList();
        if (calendarDayIds.Count > 0)
        {
            var calendarLines = (await db.CalendarDays.Where(d => calendarDayIds.Contains(d.Id)).ToListAsync(cancellationToken))
                .ToDictionary(d => d.Id, d => Alaga.Ratios.CalendarWords.Line(d.ToEntry(), DateOnly.MinValue));
            var calendarRoomIds = calendarEntries.Select(e => e.Room).OfType<Guid>().Distinct().ToList();
            var calendarRooms = await db.Rooms.Where(r => calendarRoomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);
            foreach (var (entityType, entityId, room, day) in calendarEntries)
            {
                if (day is { } key && calendarLines.TryGetValue(key, out var line))
                {
                    names[(entityType, entityId)] = room is { } one && calendarRooms.TryGetValue(one, out var roomName) ? $"{roomName}|{line}" : line;
                }
            }
        }
        // What a parent raised, and what was added to it, are named by the parent and by the child it is about.
        var concernEntries = batch.Where(e => e.EntityType is "ParentConcern" or "ParentConcernEntry")
            .Select(e => (e.EntityType, e.EntityId,
                Concern: e.EntityType != "ParentConcern" ? AuditWords.IdIn(e.Changes, "ConcernId") : Guid.TryParse(e.EntityId, out var id) ? id : (Guid?)null))
            .ToList();
        var concernIds = concernEntries.Select(e => e.Concern).OfType<Guid>().Distinct().ToList();
        if (concernIds.Count > 0)
        {
            var concerns = await db.ParentConcerns.Where(c => concernIds.Contains(c.Id))
                .Select(c => new { c.Id, c.RaisedByName, Child = c.Child == null ? null : c.Child.FirstName + " " + c.Child.LastName })
                .ToDictionaryAsync(c => c.Id, c => c.Child is null ? c.RaisedByName : $"{c.RaisedByName}|{c.Child}", cancellationToken);
            foreach (var (entityType, entityId, concern) in concernEntries)
            {
                if (concern is { } key && concerns.TryGetValue(key, out var raisedBy))
                {
                    names[(entityType, entityId)] = raisedBy;
                }
            }
        }
        // A plan, what a parent agreed to and who read it are named by the plan's child, from the row.
        var planEntries = batch.Where(e => e.EntityType is "IndividualPlan" or "IndividualPlanAgreement" or "IndividualPlanReading")
            .Select(e => (e.EntityType, e.EntityId, Staff: AuditWords.IdIn(e.Changes, "StaffMemberId"),
                Plan: e.EntityType != "IndividualPlan" ? AuditWords.IdIn(e.Changes, "PlanId") : Guid.TryParse(e.EntityId, out var id) ? id : (Guid?)null))
            .ToList();
        var planIds = planEntries.Select(e => e.Plan).OfType<Guid>().Distinct().ToList();
        if (planIds.Count > 0)
        {
            var planChildren = await db.IndividualPlans.Where(p => planIds.Contains(p.Id))
                .Select(p => new { p.Id, Name = p.Child.FirstName + " " + p.Child.LastName })
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
            var readerIds = planEntries.Select(e => e.Staff).OfType<Guid>().Distinct().ToList();
            var readers = await db.Staff.Where(s => readerIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.FullName, cancellationToken);
            foreach (var (entityType, entityId, staff, plan) in planEntries)
            {
                if (plan is { } key && planChildren.TryGetValue(key, out var child))
                {
                    names[(entityType, entityId)] = staff is { } reader && readers.TryGetValue(reader, out var readBy) ? $"{child}|{readBy}" : child;
                }
            }
        }
        // A daily report entry, a report sent, a supply alert sent or a photo consent answer is named by its child.
        var reportChildren = batch.Where(e => e.EntityType is "Incident" or "ReportEntry" or "ReportSend" or "SupplyAlertSend" or "PhotoConsent" or "PhotoTag" or "PhotoLike" or "PhotoComment" or "MessageThread" or "AnnouncementRecipient" or "PhotoEmailSend" or "ImmunizationRecord" or "ObservationChild" or "ChildSchedule" or "LeavingPermission")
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

    /// <summary>
    /// The fee a price list's change is about, the child of how one is billed with who pays, the service or
    /// the fee, an invoice's number with who pays, and who made a payment (Alberta plan, tasks 12 to 15), as
    /// <see cref="AuditWords"/> reads them. The rows are never deleted, so each is looked up as it is.
    /// </summary>
    private static async Task NameBillingAsync(
        AlagaDbContext db, IReadOnlyList<AuditEntry> batch, Dictionary<(string, string), string> names, CancellationToken cancellationToken)
    {
        List<Guid> Rows(string entityType) =>
            [.. batch.Where(e => e.EntityType == entityType).Select(e => Guid.TryParse(e.EntityId, out var id) ? id : (Guid?)null).OfType<Guid>().Distinct()];

        var (prices, billings, services, subsidies, charges, invoices) =
            (Rows("FeePrice"), Rows("ChildBilling"), Rows("ServiceChoice"), Rows("ChildSubsidy"), Rows("ChildCharge"), Rows("Invoice"));
        var feeOf = prices.Count == 0
            ? []
            : await db.FeePrices.Where(p => prices.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.FeeId, cancellationToken);
        var billed = billings.Count == 0
            ? []
            : await db.ChildBillings.Where(b => billings.Contains(b.Id)).Select(b => new { b.Id, b.ChildId, b.PayerContactId, b.FeeId }).ToListAsync(cancellationToken);
        var chosen = services.Count == 0
            ? []
            : await db.ServiceChoices.Where(s => services.Contains(s.Id)).Select(s => new { s.Id, s.ChildId, s.FeeId }).ToListAsync(cancellationToken);
        var subsidised = subsidies.Count == 0
            ? []
            : await db.ChildSubsidies.Where(s => subsidies.Contains(s.Id)).Select(s => new { s.Id, s.ChildId }).ToListAsync(cancellationToken);
        var charged = charges.Count == 0
            ? []
            : await db.ChildCharges.Where(c => charges.Contains(c.Id)).Select(c => new { c.Id, c.ChildId, c.FeeId, c.Kind }).ToListAsync(cancellationToken);

        List<Guid> feeIds =
            [.. Rows("CentreFee"), .. feeOf.Values, .. billed.Select(b => b.FeeId).OfType<Guid>(), .. chosen.Select(s => s.FeeId), .. charged.Select(c => c.FeeId).OfType<Guid>()];
        List<Guid> childIds = [.. billed.Select(b => b.ChildId), .. chosen.Select(s => s.ChildId), .. subsidised.Select(s => s.ChildId), .. charged.Select(c => c.ChildId)];
        var payerIds = billed.Select(b => b.PayerContactId).OfType<Guid>().ToList();
        var fees = feeIds.Count == 0
            ? []
            : (await db.CentreFees.Where(f => feeIds.Contains(f.Id)).Select(f => new { f.Id, f.Kind, f.Name }).ToListAsync(cancellationToken))
                .ToDictionary(f => f.Id, f => f.Name ?? Alaga.Web.Billing.FeeKinds.Describe(f.Kind));
        var children = childIds.Count == 0
            ? []
            : await db.Children.Where(c => childIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FirstName + " " + c.LastName, cancellationToken);
        var payers = payerIds.Count == 0
            ? []
            : await db.Contacts.Where(c => payerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, cancellationToken);

        foreach (var (id, title) in fees)
        {
            names[("CentreFee", id.ToString())] = title;
        }
        foreach (var (id, fee) in feeOf)
        {
            names[("FeePrice", id.ToString())] = fees.GetValueOrDefault(fee, "");
        }
        foreach (var b in billed)
        {
            names[("ChildBilling", b.Id.ToString())] =
                $"{children.GetValueOrDefault(b.ChildId)}|{(b.PayerContactId is { } payer ? payers.GetValueOrDefault(payer) : null)}|{(b.FeeId is { } fee ? fees.GetValueOrDefault(fee) : null)}";
        }
        foreach (var s in chosen)
        {
            names[("ServiceChoice", s.Id.ToString())] = $"{children.GetValueOrDefault(s.ChildId)}|{fees.GetValueOrDefault(s.FeeId)}";
        }
        foreach (var s in subsidised)
        {
            names[("ChildSubsidy", s.Id.ToString())] = children.GetValueOrDefault(s.ChildId, "");
        }
        foreach (var c in charged)
        {
            names[("ChildCharge", c.Id.ToString())] =
                $"{children.GetValueOrDefault(c.ChildId)}|{(c.FeeId is { } fee ? fees.GetValueOrDefault(fee) : Alaga.Web.Billing.ChargeKinds.Describe(c.Kind))}";
        }
        if (invoices.Count > 0)
        {
            foreach (var i in await db.Invoices.Where(i => invoices.Contains(i.Id)).Select(i => new { i.Id, i.Number, i.PayerName }).ToListAsync(cancellationToken))
            {
                names[("Invoice", i.Id.ToString())] = $"{i.Number}|{i.PayerName}";
            }
        }
        if (Rows("FamilyPayment") is { Count: > 0 } payments)
        {
            foreach (var p in await db.FamilyPayments.Where(p => payments.Contains(p.Id))
                .Join(db.Contacts, p => p.PayerContactId, c => c.Id, (p, c) => new { p.Id, c.FullName }).ToListAsync(cancellationToken))
            {
                names[("FamilyPayment", p.Id.ToString())] = p.FullName;
            }
        }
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
            "LeavingPermission" => AuditWords.CentreIn(entry.Changes),
            "AttendanceNotice" => AuditWords.CentreIn(entry.Changes)
                ?? await db.AttendanceNotices.Where(n => n.Id == id).Select(n => (Guid?)n.CentreId).SingleOrDefaultAsync(cancellationToken),
            "Outing" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Outings.Where(o => o.Id == id).Select(o => (Guid?)o.CentreId).SingleOrDefaultAsync(cancellationToken),
            "OutingRoom" => AuditWords.CentreIn(entry.Changes),
            "CalendarDay" => AuditWords.CentreIn(entry.Changes)
                ?? await db.CalendarDays.Where(d => d.Id == id).Select(d => (Guid?)d.CentreId).SingleOrDefaultAsync(cancellationToken),
            "CalendarDayRoom" => AuditWords.CentreIn(entry.Changes),
            "OutingConsent" => await db.Outings.Where(o => o.Id == AuditWords.IdIn(entry.Changes, "OutingId"))
                .Select(o => (Guid?)o.CentreId).SingleOrDefaultAsync(cancellationToken),
            "IndividualPlan" => await db.IndividualPlans.Where(p => p.Id == id).Select(p => (Guid?)p.Child.CentreId).SingleOrDefaultAsync(cancellationToken),
            "IndividualPlanAgreement" or "IndividualPlanReading" => await db.IndividualPlans.Where(p => p.Id == AuditWords.IdIn(entry.Changes, "PlanId"))
                .Select(p => (Guid?)p.Child.CentreId).SingleOrDefaultAsync(cancellationToken),
            // One that is only for the owner is about no centre here, so only the owner's log has it.
            "ParentConcern" => await db.ParentConcerns.Where(c => c.Id == id && !c.OwnerOnly).Select(c => (Guid?)c.CentreId).SingleOrDefaultAsync(cancellationToken),
            "ParentConcernEntry" => await db.ParentConcerns.Where(c => c.Id == AuditWords.IdIn(entry.Changes, "ConcernId") && !c.OwnerOnly)
                .Select(c => (Guid?)c.CentreId).SingleOrDefaultAsync(cancellationToken),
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
            "AllergyListPosting" => AuditWords.CentreIn(entry.Changes),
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
            "CentrePolicy" or "StaffTrainingPerson" => AuditWords.CentreIn(entry.Changes),
            "StaffTraining" => AuditWords.CentreIn(entry.Changes)
                ?? await db.StaffTrainings.Where(t => t.Id == id).Select(t => (Guid?)t.CentreId).SingleOrDefaultAsync(cancellationToken),
            "SeriousOccurrence" or "SeriousOccurrenceStep" or "SeriousOccurrenceNotice" => AuditWords.CentreIn(entry.Changes),
            "ReportableIncident" or "ReportableIncidentStep" => AuditWords.CentreIn(entry.Changes),
            "EmergencyRollCall" => AuditWords.CentreIn(entry.Changes)
                ?? await db.EmergencyRollCalls.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "EmergencyRollCallEntry" => AuditWords.CentreIn(entry.Changes)
                ?? await db.EmergencyRollCallEntries.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "Hazard" or "HazardStep" or "SeriousOccurrenceAnalysis" => AuditWords.CentreIn(entry.Changes),
            "SupportSession" => AuditWords.CentreIn(entry.Changes)
                ?? await db.SupportSessions.Where(s => s.Id == id).Select(s => (Guid?)s.CentreId).SingleOrDefaultAsync(cancellationToken),
            "SafetyDrill" => AuditWords.CentreIn(entry.Changes)
                ?? await db.SafetyDrills.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "TimeOffRequest" => await db.TimeOffRequests.Where(r => r.Id == id).Select(r => (Guid?)r.CentreId).SingleOrDefaultAsync(cancellationToken),
            "StaffMember" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Staff.Where(m => m.Id == id).Select(m => (Guid?)m.CentreId).SingleOrDefaultAsync(cancellationToken),
            "ClaimHours" => AuditWords.CentreIn(entry.Changes)
                ?? await db.ClaimHours.Where(h => h.Id == id).Select(h => (Guid?)h.CentreId).SingleOrDefaultAsync(cancellationToken),
            "MonthlyClaim" => AuditWords.CentreIn(entry.Changes)
                ?? await db.MonthlyClaims.Where(c => c.Id == id).Select(c => (Guid?)c.CentreId).SingleOrDefaultAsync(cancellationToken),
            "CentreFee" => AuditWords.CentreIn(entry.Changes)
                ?? await db.CentreFees.Where(f => f.Id == id).Select(f => (Guid?)f.CentreId).SingleOrDefaultAsync(cancellationToken),
            "FeePrice" => await db.CentreFees.Where(f => f.Id == AuditWords.IdIn(entry.Changes, "FeeId")).Select(f => (Guid?)f.CentreId).SingleOrDefaultAsync(cancellationToken),
            "ChildBilling" => AuditWords.CentreIn(entry.Changes),
            "ChildCharge" => AuditWords.CentreIn(entry.Changes)
                ?? await db.ChildCharges.Where(c => c.Id == id).Select(c => (Guid?)c.CentreId).SingleOrDefaultAsync(cancellationToken),
            "FamilyPayment" => AuditWords.CentreIn(entry.Changes)
                ?? await db.FamilyPayments.Where(p => p.Id == id).Select(p => (Guid?)p.CentreId).SingleOrDefaultAsync(cancellationToken),
            "Invoice" => AuditWords.CentreIn(entry.Changes)
                ?? await db.Invoices.Where(i => i.Id == id).Select(i => (Guid?)i.CentreId).SingleOrDefaultAsync(cancellationToken),
            "ServiceChoice" => await db.ServiceChoices.Where(s => s.Id == id)
                .Join(db.CentreFees, s => s.FeeId, f => f.Id, (s, f) => (Guid?)f.CentreId).SingleOrDefaultAsync(cancellationToken),
            "ChildSubsidy" => await CentreOfChildAsync(db, await db.ChildSubsidies.Where(s => s.Id == id)
                .Select(s => (Guid?)s.ChildId).SingleOrDefaultAsync(cancellationToken), cancellationToken),
            "StaffCredential" or "StaffWage" => await db.Staff.Where(m => m.Id == AuditWords.IdIn(entry.Changes, "StaffMemberId"))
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
            // A parent's own phone or browser, with the centres of their children.
            "NotificationDevice" => await CentreOfParentAsync(db, AuditWords.IdIn(entry.Changes, "UserId")
                ?? await db.NotificationDevices.Where(d => d.Id == id).Select(d => (Guid?)d.UserId).SingleOrDefaultAsync(cancellationToken), centres, cancellationToken),
            // A contact can be linked to children at several centres; a director sees the changes
            // to a contact of any child at one of their centres.
            "Contact" => (await db.ChildContacts.Where(l => l.ContactId == id).Select(l => l.Child.CentreId).Distinct().ToListAsync(cancellationToken))
                .Select(c => (Guid?)c).FirstOrDefault(c => centres.Contains(c!.Value)),
            _ => null,
        };
    }

    private static async Task<Guid?> CentreOfParentAsync(AlagaDbContext db, Guid? userId, IReadOnlySet<Guid> centres, CancellationToken cancellationToken) =>
        userId is null
            ? null
            : (await db.ChildContacts.Where(l => l.Contact.UserId == userId).Select(l => l.Child.CentreId).Distinct().ToListAsync(cancellationToken))
                .Select(c => (Guid?)c).FirstOrDefault(c => centres.Contains(c!.Value));

    private static async Task<Guid?> CentreOfChildAsync(AlagaDbContext db, Guid? childId, CancellationToken cancellationToken) =>
        childId is null
            ? null
            : await db.Children.Where(c => c.Id == childId).Select(c => (Guid?)c.CentreId).SingleOrDefaultAsync(cancellationToken);
}
