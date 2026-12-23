namespace Alaga.Data.Tenancy;

/// <summary>
/// SQL Server row-level security: the second lock behind the EF Core query filters. Even a raw
/// SQL query, or one that skips the filters, sees and changes only the rows of the scope that
/// <see cref="TenantSessionInterceptor"/> set on the connection. The TenantIsolation migration
/// creates the policy; a later table joins it with ALTER SECURITY POLICY in its own migration,
/// and a database test fails until it does.
/// </summary>
/// <remarks>
/// A connection with no scope set, such as SSMS, sees no rows in these tables. To look at all
/// the data in SSMS, run <c>EXEC sp_set_session_context N'Alaga.System', 1;</c> first.
/// </remarks>
public static class RowLevelSecurity
{
    public const string OrganisationKey = "Alaga.OrganisationId";

    public const string SystemKey = "Alaga.System";

    public const string Schema = "security";

    public const string PredicateFunction = "fn_TenantAccess";

    public const string Policy = "TenantPolicy";

    /// <summary>The tables the policy covers, with the column that holds each row's organisation.</summary>
    public static IReadOnlyList<(string Table, string Column)> Tables { get; } =
    [
        ("Organisations", "Id"),
        ("Centres", "OrganisationId"),
        ("Rooms", "OrganisationId"),
        ("RoleAssignments", "OrganisationId"),
        ("AuditLog", "OrganisationId"),
        ("Children", "OrganisationId"),
        ("Contacts", "OrganisationId"),
        ("ChildContacts", "OrganisationId"),
        ("HealthAlerts", "OrganisationId"),
        ("Staff", "OrganisationId"),
        ("AttendanceEvents", "OrganisationId"),
        ("ClassroomTablets", "OrganisationId"),
        ("TabletUnlocks", "OrganisationId"),
        ("ReportEntries", "OrganisationId"),
        ("MenuItems", "OrganisationId"),
        ("ReportSends", "OrganisationId"),
        ("SupplyAlertSends", "OrganisationId"),
        ("PhotoConsents", "OrganisationId"),
        ("Photos", "OrganisationId"),
        ("PhotoTags", "OrganisationId"),
        ("PhotoLikes", "OrganisationId"),
        ("PhotoComments", "OrganisationId"),
        ("MessageThreads", "OrganisationId"),
        ("Messages", "OrganisationId"),
        ("Announcements", "OrganisationId"),
        ("AnnouncementRecipients", "OrganisationId"),
        ("PhotoEmailSends", "OrganisationId"),
        ("Incidents", "OrganisationId"),
        ("IncidentPdfs", "OrganisationId"),
        ("MedicationAuthorizations", "OrganisationId"),
        ("MedicationDoses", "OrganisationId"),
        ("Inquiries", "OrganisationId"),
        ("PlaceOffers", "OrganisationId"),
        ("EnrollmentForms", "OrganisationId"),
        ("MenuPublications", "OrganisationId"),
        ("CentreDocuments", "OrganisationId"),
        ("DocumentAcknowledgements", "OrganisationId"),
        ("ImmunizationRecords", "OrganisationId"),
        ("StaffCredentials", "OrganisationId"),
        ("ChildSchedules", "OrganisationId"),
        ("StaffShifts", "OrganisationId"),
        ("TimePunches", "OrganisationId"),
        ("TimeOffRequests", "OrganisationId"),
        ("TimePunchCorrections", "OrganisationId"),
        ("SeriousOccurrences", "OrganisationId"),
        ("SeriousOccurrenceSteps", "OrganisationId"),
        ("SeriousOccurrenceNotices", "OrganisationId"),
        ("EmergencyRollCalls", "OrganisationId"),
        ("EmergencyRollCallEntries", "OrganisationId"),
        ("SafetyDrills", "OrganisationId"),
        ("Hazards", "OrganisationId"),
        ("HazardSteps", "OrganisationId"),
        ("SeriousOccurrenceAnalyses", "OrganisationId"),
        ("Observations", "OrganisationId"),
        ("ObservationChildren", "OrganisationId"),
        ("PlannedActivities", "OrganisationId"),
        ("ChildMoves", "OrganisationId"),
        ("SupportSessions", "OrganisationId"),
        ("ReportableIncidents", "OrganisationId"),
        ("ReportableIncidentSteps", "OrganisationId"),
        ("StaffWages", "OrganisationId"),
        ("ClaimHours", "OrganisationId"),
        ("MonthlyClaims", "OrganisationId"),
        ("CentreFees", "OrganisationId"),
        ("FeePrices", "OrganisationId"),
        ("ChildBillings", "OrganisationId"),
        ("ServiceChoices", "OrganisationId"),
        ("ChildSubsidies", "OrganisationId"),
        ("ChildCharges", "OrganisationId"),
        ("Invoices", "OrganisationId"),
        ("InvoiceLines", "OrganisationId"),
        ("FamilyPayments", "OrganisationId"),
        ("LeavingPermissions", "OrganisationId"),
        ("CentrePolicies", "OrganisationId"),
        ("StaffTrainings", "OrganisationId"),
        ("StaffTrainingPeople", "OrganisationId"),
        ("AttendanceNotices", "OrganisationId"),
        ("NotificationDevices", "OrganisationId"),
        ("Outings", "OrganisationId"),
        ("OutingRooms", "OrganisationId"),
        ("OutingConsents", "OrganisationId"),
        ("IndividualPlans", "OrganisationId"),
        ("IndividualPlanAgreements", "OrganisationId"),
        ("IndividualPlanReadings", "OrganisationId"),
        ("CalendarDays", "OrganisationId"),
        ("CalendarDayRooms", "OrganisationId"),
        ("AllergyListPostings", "OrganisationId"),
        ("ParentConcerns", "OrganisationId"),
        ("ParentConcernEntries", "OrganisationId"),
    ];
}
