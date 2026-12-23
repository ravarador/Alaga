using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data;

/// <summary>
/// The Alaga database. Sign-in accounts come from ASP.NET Core Identity (users, logins, tokens
/// and passkeys); roles are not Identity roles but <see cref="RoleAssignment"/> rows, because
/// every role applies to an organisation or a centre.
/// </summary>
/// <remarks>
/// Each context has a <see cref="Tenancy.TenantScope"/>, from the app's <see cref="ITenantContext"/>.
/// Three locks keep organisations apart: a query filter on every tenant-owned table, a check
/// on save that refuses changes to another organisation's rows, and SQL Server row-level
/// security behind both (see <see cref="RowLevelSecurity"/>). With no tenant context the scope
/// is <see cref="TenantScope.None"/>, which sees no tenant data.
/// <para>
/// Every save also writes the audit log (see <see cref="AuditEntry"/>) in the same transaction,
/// naming the app's <see cref="IAuditActor"/> and the time from its <see cref="TimeProvider"/>.
/// </para>
/// </remarks>
public class AlagaDbContext(
    DbContextOptions<AlagaDbContext> options,
    ITenantContext? tenantContext = null,
    IAuditActor? auditActor = null,
    TimeProvider? timeProvider = null)
    : IdentityUserContext<
        AlagaUser,
        Guid,
        IdentityUserClaim<Guid>,
        IdentityUserLogin<Guid>,
        IdentityUserToken<Guid>,
        IdentityUserPasskey<Guid>>(options)
{
    /// <summary>The name of the database resource in the Aspire host and its connection string.</summary>
    public const string ConnectionName = "alagadb";

    /// <summary>The name of the tenant query filter, for <c>IgnoreQueryFilters([TenantFilter])</c> in system jobs.</summary>
    public const string TenantFilter = "Tenant";

    /// <summary>Which organisation's data this context may see and change. Fixed for the context's lifetime.</summary>
    public TenantScope TenantScope { get; } = tenantContext?.Scope ?? TenantScope.None;

    // Read by the query filters each time a query runs; EF Core turns them into parameters.
    private bool IsSystemScope => TenantScope.IsSystem;

    private Guid? ScopeOrganisationId => TenantScope.OrganisationId;

    public DbSet<PlatformStart> PlatformStarts => Set<PlatformStart>();

    public DbSet<UptimeBeat> UptimeBeats => Set<UptimeBeat>();

    public DbSet<DemoClockSetting> DemoClock => Set<DemoClockSetting>();

    public DbSet<WebPushKey> WebPushKeys => Set<WebPushKey>();

    public DbSet<SignUpRequest> SignUpRequests => Set<SignUpRequest>();

    public DbSet<Organisation> Organisations => Set<Organisation>();

    public DbSet<Centre> Centres => Set<Centre>();

    public DbSet<RoleAssignment> RoleAssignments => Set<RoleAssignment>();

    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<RulePack> RulePacks => Set<RulePack>();

    public DbSet<RatioRule> RatioRules => Set<RatioRule>();

    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();

    public DbSet<Child> Children => Set<Child>();

    public DbSet<Contact> Contacts => Set<Contact>();

    public DbSet<ChildContact> ChildContacts => Set<ChildContact>();

    public DbSet<HealthAlert> HealthAlerts => Set<HealthAlert>();

    public DbSet<StaffMember> Staff => Set<StaffMember>();

    public DbSet<AttendanceEvent> AttendanceEvents => Set<AttendanceEvent>();

    public DbSet<ReportEntry> ReportEntries => Set<ReportEntry>();

    public DbSet<MenuItem> MenuItems => Set<MenuItem>();

    public DbSet<ReportSend> ReportSends => Set<ReportSend>();

    public DbSet<SupplyAlertSend> SupplyAlertSends => Set<SupplyAlertSend>();

    public DbSet<PhotoConsent> PhotoConsents => Set<PhotoConsent>();

    public DbSet<LeavingPermission> LeavingPermissions => Set<LeavingPermission>();

    /// <summary>What families said about a day: away, late, or who picks up (gaps in the plan, task 2).</summary>
    public DbSet<AttendanceNotice> AttendanceNotices => Set<AttendanceNotice>();

    public DbSet<ImmunizationRecord> ImmunizationRecords => Set<ImmunizationRecord>();

    public DbSet<Observation> Observations => Set<Observation>();

    public DbSet<ObservationChild> ObservationChildren => Set<ObservationChild>();

    public DbSet<PlannedActivity> PlannedActivities => Set<PlannedActivity>();

    /// <summary>Staff members' credentials (Milestone 3.3, task 1).</summary>
    public DbSet<StaffCredential> StaffCredentials => Set<StaffCredential>();

    /// <summary>What centres say about the policies their staff are trained on (gaps in the plan, task 1).</summary>
    public DbSet<CentrePolicy> CentrePolicies => Set<CentrePolicy>();

    public DbSet<StaffTraining> StaffTrainings => Set<StaffTraining>();

    public DbSet<StaffTrainingPerson> StaffTrainingPeople => Set<StaffTrainingPerson>();

    public DbSet<ChildSchedule> ChildSchedules => Set<ChildSchedule>();

    public DbSet<ChildMove> ChildMoves => Set<ChildMove>();

    public DbSet<SupportStaffMember> SupportStaff => Set<SupportStaffMember>();

    public DbSet<SupportSession> SupportSessions => Set<SupportSession>();

    public DbSet<StaffShift> StaffShifts => Set<StaffShift>();

    public DbSet<TimePunch> TimePunches => Set<TimePunch>();

    public DbSet<TimeOffRequest> TimeOffRequests => Set<TimeOffRequest>();

    public DbSet<TimePunchCorrection> TimePunchCorrections => Set<TimePunchCorrection>();

    public DbSet<SeriousOccurrence> SeriousOccurrences => Set<SeriousOccurrence>();

    public DbSet<SeriousOccurrenceStep> SeriousOccurrenceSteps => Set<SeriousOccurrenceStep>();

    public DbSet<SeriousOccurrenceNotice> SeriousOccurrenceNotices => Set<SeriousOccurrenceNotice>();

    public DbSet<EmergencyRollCall> EmergencyRollCalls => Set<EmergencyRollCall>();

    public DbSet<EmergencyRollCallEntry> EmergencyRollCallEntries => Set<EmergencyRollCallEntry>();

    public DbSet<SafetyDrill> SafetyDrills => Set<SafetyDrill>();

    public DbSet<Hazard> Hazards => Set<Hazard>();

    public DbSet<HazardStep> HazardSteps => Set<HazardStep>();

    public DbSet<SeriousOccurrenceAnalysis> SeriousOccurrenceAnalyses => Set<SeriousOccurrenceAnalysis>();

    public DbSet<ReportableIncident> ReportableIncidents => Set<ReportableIncident>();

    public DbSet<ReportableIncidentStep> ReportableIncidentSteps => Set<ReportableIncidentStep>();

    public DbSet<StaffWage> StaffWages => Set<StaffWage>();

    public DbSet<ClaimHours> ClaimHours => Set<ClaimHours>();

    public DbSet<MonthlyClaim> MonthlyClaims => Set<MonthlyClaim>();

    /// <summary>What each province lets a centre charge parents (Alberta plan, task 12).</summary>
    public DbSet<ParentFeeRule> ParentFeeRules => Set<ParentFeeRule>();

    /// <summary>Centres' price lists (Alberta plan, task 12).</summary>
    public DbSet<CentreFee> CentreFees => Set<CentreFee>();

    public DbSet<FeePrice> FeePrices => Set<FeePrice>();

    /// <summary>How each child is billed (Alberta plan, task 13).</summary>
    public DbSet<ChildBilling> ChildBillings => Set<ChildBilling>();

    public DbSet<ServiceChoice> ServiceChoices => Set<ServiceChoice>();

    public DbSet<ChildSubsidy> ChildSubsidies => Set<ChildSubsidy>();

    /// <summary>One-time charges and credits (Alberta plan, task 14).</summary>
    public DbSet<ChildCharge> ChildCharges => Set<ChildCharge>();

    /// <summary>The invoices sent to families (Alberta plan, task 14).</summary>
    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();

    /// <summary>What families paid, and what they were given back (Alberta plan, task 15).</summary>
    public DbSet<FamilyPayment> FamilyPayments => Set<FamilyPayment>();

    public DbSet<Photo> Photos => Set<Photo>();

    public DbSet<PhotoTag> PhotoTags => Set<PhotoTag>();

    public DbSet<PhotoLike> PhotoLikes => Set<PhotoLike>();

    public DbSet<PhotoComment> PhotoComments => Set<PhotoComment>();

    public DbSet<MessageThread> MessageThreads => Set<MessageThread>();

    public DbSet<Message> Messages => Set<Message>();

    public DbSet<Announcement> Announcements => Set<Announcement>();

    /// <summary>Families asking about a place, from the public form (Milestone 2.5, task 1).</summary>
    public DbSet<Inquiry> Inquiries => Set<Inquiry>();

    public DbSet<PlaceOffer> PlaceOffers => Set<PlaceOffer>();

    public DbSet<MenuPublication> MenuPublications => Set<MenuPublication>();

    public DbSet<AllergyListPosting> AllergyListPostings => Set<AllergyListPosting>();

    /// <summary>What parents raised with a centre (gaps in the plan, task 11).</summary>
    public DbSet<ParentConcern> ParentConcerns => Set<ParentConcern>();

    /// <summary>What the centre did and answered since, and what the parent wrote back.</summary>
    public DbSet<ParentConcernEntry> ParentConcernEntries => Set<ParentConcernEntry>();

    public DbSet<CentreDocument> CentreDocuments => Set<CentreDocument>();

    public DbSet<DocumentAcknowledgement> DocumentAcknowledgements => Set<DocumentAcknowledgement>();

    public DbSet<EnrollmentForm> EnrollmentForms => Set<EnrollmentForm>();

    public DbSet<PhotoEmailSend> PhotoEmailSends => Set<PhotoEmailSend>();

    public DbSet<AnnouncementRecipient> AnnouncementRecipients => Set<AnnouncementRecipient>();

    public DbSet<Incident> Incidents => Set<Incident>();

    public DbSet<IncidentPdf> IncidentPdfs => Set<IncidentPdf>();

    public DbSet<MedicationAuthorization> MedicationAuthorizations => Set<MedicationAuthorization>();

    public DbSet<MedicationDose> MedicationDoses => Set<MedicationDose>();

    public DbSet<ClassroomTablet> ClassroomTablets => Set<ClassroomTablet>();

    public DbSet<TabletUnlock> TabletUnlocks => Set<TabletUnlock>();

    public DbSet<NotificationDevice> NotificationDevices => Set<NotificationDevice>();

    public DbSet<Outing> Outings => Set<Outing>();

    public DbSet<OutingRoom> OutingRooms => Set<OutingRoom>();

    public DbSet<OutingConsent> OutingConsents => Set<OutingConsent>();

    public DbSet<IndividualPlan> IndividualPlans => Set<IndividualPlan>();

    public DbSet<IndividualPlanAgreement> IndividualPlanAgreements => Set<IndividualPlanAgreement>();

    public DbSet<IndividualPlanReading> IndividualPlanReadings => Set<IndividualPlanReading>();

    /// <summary>A centre's closed days, early closings, days without school and events (gaps in the plan, task 7).</summary>
    public DbSet<CalendarDay> CalendarDays => Set<CalendarDay>();

    /// <summary>The rooms a day in the calendar is about, when it isn't about the whole centre.</summary>
    public DbSet<CalendarDayRoom> CalendarDayRooms => Set<CalendarDayRoom>();

    /// <summary>Who this context's saves are recorded as in the audit log.</summary>
    public IAuditActor AuditActor { get; } = auditActor ?? FixedAuditActor.Unknown;

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.AddInterceptors(TenantSessionInterceptor.Instance);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var audit = PrepareSave();
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch
        {
            ForgetAudit(audit);
            throw;
        }
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var audit = PrepareSave();
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch
        {
            ForgetAudit(audit);
            throw;
        }
    }

    /// <summary>Checks the changes, then adds their audit entries so they save in the same transaction.</summary>
    private List<AuditEntry> PrepareSave()
    {
        CheckChangesStayInScope();
        CheckAuditLogIsOnlyAddedTo();

        var audit = AuditRecorder.Record(this, AuditActor, _timeProvider.GetUtcNow());
        AuditLog.AddRange(audit);
        return audit;
    }

    /// <summary>After a failed save, drops its audit entries so a retry doesn't record the changes twice.</summary>
    private void ForgetAudit(List<AuditEntry> audit)
    {
        foreach (var entry in audit)
        {
            Entry(entry).State = EntityState.Detached;
        }
    }

    private void CheckAuditLogIsOnlyAddedTo()
    {
        if (ChangeTracker.Entries<AuditEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("The audit log is append-only: entries can't be changed or deleted.");
        }
    }

    /// <summary>Refuses to save a new, changed or deleted row that belongs to another organisation.</summary>
    /// <summary>
    /// The SQL check that each report entry kind carries what it needs and nothing else
    /// (Milestone 1.3, task 1), the same rules as <see cref="ReportEntryRules.Check"/>.
    /// </summary>
    internal static string ReportEntryShape()
    {
        string[] columns = ["Meal", "Eaten", "Text", "AmountMl", "StartedAtUtc", "EndedAtUtc", "Bathroom", "Mood", "TemperatureC", "Supply", "Position"];
        static string In(IEnumerable<BathroomResult> results) => string.Join(", ", results.Select(r => $"'{r}'"));
        string Shape(ReportEntryKind kind, string required, params string[] allowed) =>
            $"([Kind] = '{kind}' AND {required}" +
            string.Concat(columns.Except(allowed).Select(c => $" AND [{c}] IS NULL")) + ")";
        return string.Join(" OR ",
            Shape(ReportEntryKind.Meal, "[Meal] IS NOT NULL AND [Eaten] IS NOT NULL", "Meal", "Eaten", "Text"),
            Shape(ReportEntryKind.Drink, $"[AmountMl] IS NOT NULL AND [AmountMl] BETWEEN 1 AND {ReportEntryRules.MaxDrinkMl}", "AmountMl", "Text"),
            Shape(ReportEntryKind.Nap, "[StartedAtUtc] IS NOT NULL AND ([EndedAtUtc] IS NULL OR [EndedAtUtc] > [StartedAtUtc])", "StartedAtUtc", "EndedAtUtc"),
            Shape(ReportEntryKind.Diaper, $"[Bathroom] IS NOT NULL AND [Bathroom] IN ({In(ReportEntryRules.DiaperResults)})", "Bathroom"),
            Shape(ReportEntryKind.Toilet, $"[Bathroom] IS NOT NULL AND [Bathroom] IN ({In(ReportEntryRules.ToiletResults)})", "Bathroom"),
            Shape(ReportEntryKind.Mood, "[Mood] IS NOT NULL", "Mood"),
            Shape(ReportEntryKind.Activity, "[Text] IS NOT NULL", "Text"),
            Shape(ReportEntryKind.Health, "([TemperatureC] IS NOT NULL OR [Text] IS NOT NULL)", "TemperatureC", "Text"),
            Shape(ReportEntryKind.Note, "[Text] IS NOT NULL", "Text"),
            Shape(ReportEntryKind.SupplyAlert, "[Supply] IS NOT NULL", "Supply", "Text"),
            Shape(ReportEntryKind.Removed, "[ReplacesEntryId] IS NOT NULL", "Text"),
            // A sleep check's correction says why (QA BUG-008); the check itself carries no text.
            Shape(ReportEntryKind.SleepCheck, "([Text] IS NULL OR [ReplacesEntryId] IS NOT NULL)", "Position", "Text"));
    }

    private void CheckChangesStayInScope()
    {
        if (TenantScope.IsSystem)
        {
            return;
        }

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var property = entry.Entity switch
            {
                ITenantOwned => entry.Property(nameof(ITenantOwned.OrganisationId)),
                Organisation => entry.Property(nameof(Organisation.Id)),
                _ => null,
            };
            if (property is null)
            {
                continue;
            }

            // A change must stay in scope before and after: no moving a row into or out of the scope.
            var organisations = entry.State == EntityState.Modified
                ? new[] { (Guid)property.CurrentValue!, (Guid)property.OriginalValue! }
                : [(Guid)property.CurrentValue!];
            foreach (var organisationId in organisations)
            {
                if (!TenantScope.Allows(organisationId))
                {
                    throw new TenantViolationException(
                        $"Can't save {entry.Metadata.ClrType.Name} for organisation {organisationId}: " +
                        $"this database context is scoped to {TenantScope}.");
                }
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // See IdentitySchema: without it Identity silently builds its oldest tables, with no passkeys.
        if (modelBuilder.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)) is null)
        {
            throw new InvalidOperationException(
                $"The Identity tables need schema version {IdentitySchema.Version}. " +
                $"Call services.{nameof(IdentitySchema.AddAlagaIdentitySchema)}() in the app that opens {nameof(AlagaDbContext)}.");
        }

        modelBuilder.Entity<PlatformStart>(entity =>
        {
            entity.ToTable("PlatformStarts");
            entity.Property(e => e.BuildVersion).HasMaxLength(200);
            entity.HasIndex(e => e.StartedAtUtc);
        });

        modelBuilder.Entity<UptimeBeat>(entity =>
        {
            // Milestone 4.5, task 2: one row per minute the website was up. Not tenant data.
            entity.ToTable("UptimeBeats");
            entity.HasKey(e => e.MinuteUtc);
            entity.Property(e => e.MinuteUtc).ValueGeneratedNever();
        });

        modelBuilder.Entity<DemoClockSetting>(entity =>
        {
            entity.ToTable("DemoClock", table => table.HasCheckConstraint(
                "CK_DemoClock_SingleRow", $"[Id] = {DemoClockSetting.SingleId}"));
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.SetBy).HasMaxLength(200);
            entity.Ignore(e => e.Offset);
        });

        modelBuilder.Entity<WebPushKey>(entity =>
        {
            entity.ToTable("WebPushKeys", table => table.HasCheckConstraint(
                "CK_WebPushKeys_SingleRow", $"[Id] = {WebPushKey.SingleId}"));
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.ProtectedPrivateKey).HasMaxLength(2000);
        });

        modelBuilder.Entity<AlagaUser>(entity =>
        {
            entity.Property(e => e.DisplayName).HasMaxLength(200);
            // Milestone 4.4: English (null) or French.
            entity.Property(e => e.Language).HasMaxLength(2);
            entity.ToTable(t => t.HasCheckConstraint("CK_AspNetUsers_Language", "[Language] IN ('en', 'fr')"));
        });

        // Milestone 4.1, task 1. Belongs to no organisation, so it has no tenant filter.
        modelBuilder.Entity<SignUpRequest>(entity =>
        {
            entity.ToTable("SignUpRequests");
            entity.Property(e => e.OrganisationName).HasMaxLength(SignUpRequest.MaxOrganisationNameLength);
            entity.Property(e => e.OwnerName).HasMaxLength(SignUpRequest.MaxOwnerNameLength);
            entity.Property(e => e.Email).HasMaxLength(SignUpRequest.MaxEmailLength);
            entity.Property(e => e.LinkHash).HasMaxLength(32);
            entity.HasIndex(e => e.LinkHash).IsUnique();
            entity.HasIndex(e => e.Email);
            entity.HasIndex(e => e.RequestedAtUtc);
        });

        modelBuilder.Entity<Organisation>(entity =>
        {
            entity.ToTable("Organisations");
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.Id == ScopeOrganisationId);
        });

        modelBuilder.Entity<Centre>(entity =>
        {
            entity.ToTable("Centres", t =>
                t.HasCheckConstraint("CK_Centres_ConcernAnswerDays", $"[ConcernAnswerDays] >= 1 AND [ConcernAnswerDays] <= {ParentConcernRules.MaxAnswerDays}"));
            entity.Property(e => e.ConcernAnswerDays).HasDefaultValue(ParentConcernRules.DefaultAnswerDays);
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.Province).HasMaxLength(2).IsFixedLength().HasDefaultValue(Provinces.Ontario);
            entity.Property(e => e.TimeZoneId).HasMaxLength(64).HasDefaultValue(OpeningHours.DefaultTimeZoneId);
            entity.Property(e => e.WaitlistPolicy).HasMaxLength(Centre.MaxWaitlistPolicyLength);
            entity.Property(e => e.HowToPay).HasMaxLength(Centre.MaxHowToPayLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);
            entity.HasOne(e => e.Organisation)
                .WithMany(o => o.Centres)
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // Lets a role assignment point at "this centre in this organisation" (see below).
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
        });

        modelBuilder.Entity<RoleAssignment>(entity =>
        {
            entity.ToTable("RoleAssignments");
            entity.Property(e => e.Role).HasConversion<string>().HasMaxLength(50);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne(e => e.User)
                .WithMany(u => u.RoleAssignments)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Organisation)
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // The centre must belong to the assignment's organisation: the foreign key covers both columns.
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A user holds a given role once per scope: once organisation-wide, and once per centre.
            entity.HasIndex(e => new { e.UserId, e.Role, e.OrganisationId })
                .IsUnique()
                .HasFilter("[CentreId] IS NULL")
                .HasDatabaseName("IX_RoleAssignments_OrganisationWide");
            entity.HasIndex(e => new { e.UserId, e.Role, e.CentreId })
                .IsUnique()
                .HasFilter("[CentreId] IS NOT NULL")
                .HasDatabaseName("IX_RoleAssignments_PerCentre");
        });

        modelBuilder.Entity<Room>(entity =>
        {
            entity.ToTable("Rooms", t =>
            {
                t.HasCheckConstraint("CK_Rooms_LicensedCapacity", "[LicensedCapacity] > 0");
                t.HasCheckConstraint("CK_Rooms_SleepCheckMinutes",
                    $"[SleepCheckMinutes] IS NULL OR [SleepCheckMinutes] BETWEEN {SleepChecks.MinIntervalMinutes} AND {SleepChecks.MaxIntervalMinutes}");
            });
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.AgeGroup).HasConversion<string>().HasMaxLength(50);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne(e => e.Organisation)
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // The centre must belong to the room's organisation: the foreign key covers both columns.
            entity.HasOne(e => e.Centre)
                .WithMany(c => c.Rooms)
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // Two rooms in one centre can't share a name.
            entity.HasIndex(e => new { e.CentreId, e.Name }).IsUnique();

            // Lets a child point at "this room in this centre" (see below). The centre already
            // belongs to the room's organisation, so the organisation needn't be part of this key,
            // which keeps OrganisationId out of the room's keys.
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
        });

        modelBuilder.Entity<Child>(entity =>
        {
            entity.ToTable("Children");
            entity.Property(e => e.FirstName).HasMaxLength(Child.MaxNameLength);
            entity.Property(e => e.LastName).HasMaxLength(Child.MaxNameLength);
            entity.Property(e => e.PreferredName).HasMaxLength(Child.MaxNameLength);
            entity.Ignore(e => e.DisplayName);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // The centre must belong to the child's organisation, and the room to that centre.
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Room)
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // Lets contacts and health alerts point at "this child in this organisation".
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasIndex(e => new { e.CentreId, e.LastName, e.FirstName });
        });

        modelBuilder.Entity<Contact>(entity =>
        {
            entity.ToTable("Contacts");
            entity.Property(e => e.FullName).HasMaxLength(Contact.MaxNameLength);
            entity.Property(e => e.Phone).HasMaxLength(Contact.MaxPhoneLength);
            entity.Property(e => e.Email).HasMaxLength(Contact.MaxEmailLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // Removing an account keeps the contact; it just isn't linked to a sign-in any more.
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });

            // A parent's contacts, to find their children. An account can be several contacts in
            // one organisation: a director may add the same parent by hand to two siblings (QA BUG-004).
            entity.HasIndex(e => new { e.OrganisationId, e.UserId })
                .HasFilter("[UserId] IS NOT NULL");
        });

        modelBuilder.Entity<ChildContact>(entity =>
        {
            entity.ToTable("ChildContacts");
            entity.Property(e => e.Relationship).HasMaxLength(ChildContact.MaxRelationshipLength);
            entity.Property(e => e.PickupNote).HasMaxLength(ChildContact.MaxNoteLength);
            entity.Property(e => e.Pickup).HasConversion<string>().HasMaxLength(30);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            // Child and contact must both belong to the link's organisation.
            entity.HasOne(e => e.Child)
                .WithMany(c => c.Contacts)
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Contact)
                .WithMany(c => c.Children)
                .HasForeignKey(e => new { e.OrganisationId, e.ContactId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.ChildId, e.ContactId }).IsUnique();
        });

        modelBuilder.Entity<HealthAlert>(entity =>
        {
            entity.ToTable("HealthAlerts");
            entity.Property(e => e.Name).HasMaxLength(HealthAlert.MaxNameLength);
            entity.Property(e => e.Instructions).HasMaxLength(HealthAlert.MaxInstructionsLength);
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne(e => e.Child)
                .WithMany(c => c.HealthAlerts)
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ChildId);
        });

        modelBuilder.Entity<StaffMember>(entity =>
        {
            entity.ToTable("Staff");
            entity.Property(e => e.FullName).HasMaxLength(StaffMember.MaxNameLength);
            entity.Property(e => e.Phone).HasMaxLength(StaffMember.MaxPhoneLength);
            entity.Property(e => e.Email).HasMaxLength(StaffMember.MaxEmailLength);
            entity.Property(e => e.QualificationReference).HasMaxLength(StaffMember.MaxReferenceLength);
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Qualification).HasConversion<string>().HasMaxLength(50);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // The centre must belong to the staff member's organisation.
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => new { e.CentreId, e.FullName });

            // Lets an attendance event point at "this staff member in this organisation".
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
        });

        modelBuilder.Entity<ClassroomTablet>(entity =>
        {
            entity.ToTable("ClassroomTablets");
            entity.Property(e => e.Name).HasMaxLength(ClassroomTablet.MaxNameLength);
            entity.Property(e => e.SecretHash).HasMaxLength(32).IsFixedLength();
            entity.Property(e => e.PushId).HasMaxLength(ClassroomTablet.MaxPushIdLength);
            entity.Ignore(e => e.IsRevoked);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // Lets unlocks and attendance point at "this tablet at this centre".
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
            entity.HasIndex(e => new { e.CentreId, e.Name });
        });

        modelBuilder.Entity<NotificationDevice>(entity =>
        {
            entity.ToTable("NotificationDevices", t => t.HasCheckConstraint(
                "CK_NotificationDevices_Name", "LEN([Name]) > 0"));
            entity.Property(e => e.Name).HasMaxLength(NotificationDevice.MaxNameLength);
            entity.Property(e => e.Site).HasMaxLength(NotificationDevice.MaxSiteLength);
            entity.Property(e => e.Address).HasMaxLength(1000);
            entity.Property(e => e.PublicKey).HasMaxLength(65).IsFixedLength();
            entity.Property(e => e.Secret).HasMaxLength(16).IsFixedLength();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // Nothing is sent to somebody whose account is gone.
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.OrganisationId, e.Address }).IsUnique();
            entity.HasIndex(e => new { e.OrganisationId, e.UserId });
        });

        modelBuilder.Entity<TabletUnlock>(entity =>
        {
            // Append-only, like the audit log; the trigger stops EF Core using OUTPUT on insert.
            entity.ToTable("TabletUnlocks", t =>
            {
                t.HasTrigger("TR_TabletUnlocks_AppendOnly");
                t.HasCheckConstraint("CK_TabletUnlocks_ClearedBy", "([Outcome] = 'Cleared') OR [ClearedByUserId] IS NULL");
            });
            entity.Property(e => e.Outcome).HasConversion<string>().HasMaxLength(20);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The tablet is at the same centre, and the staff member in the same organisation.
            entity.HasOne<ClassroomTablet>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.TabletId })
                .HasPrincipalKey(t => new { t.CentreId, t.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // One person's tries on one tablet, in order, to work out a lockout.
            entity.HasIndex(e => new { e.TabletId, e.StaffMemberId, e.OccurredAtUtc });
        });

        modelBuilder.Entity<AttendanceEvent>(entity =>
        {
            // The trigger makes the table append-only, like the audit log. Declaring it stops EF
            // Core using OUTPUT on insert, which SQL Server refuses on a table with triggers.
            entity.ToTable("AttendanceEvents", t =>
            {
                t.HasTrigger("TR_AttendanceEvents_AppendOnly");
                // Each kind carries what it needs and nothing it doesn't.
                t.HasCheckConstraint(
                    "CK_AttendanceEvents_Shape",
                    "([Kind] IN ('ChildCheckedIn', 'ChildMoved') AND [ChildId] IS NOT NULL AND [StaffMemberId] IS NULL AND [RoomId] IS NOT NULL AND [UndoesEventId] IS NULL)" +
                    " OR ([Kind] IN ('ChildCheckedOut', 'ChildAbsent') AND [ChildId] IS NOT NULL AND [StaffMemberId] IS NULL AND [RoomId] IS NULL AND [UndoesEventId] IS NULL)" +
                    " OR ([Kind] = 'StaffSignedIn' AND [ChildId] IS NULL AND [StaffMemberId] IS NOT NULL AND [RoomId] IS NOT NULL AND [UndoesEventId] IS NULL)" +
                    " OR ([Kind] = 'StaffSignedOut' AND [ChildId] IS NULL AND [StaffMemberId] IS NOT NULL AND [RoomId] IS NULL AND [UndoesEventId] IS NULL)" +
                    " OR ([Kind] = 'Undone' AND [ChildId] IS NULL AND [StaffMemberId] IS NULL AND [RoomId] IS NULL AND [UndoesEventId] IS NOT NULL)");
                t.HasCheckConstraint("CK_AttendanceEvents_Note", "[Note] IS NULL OR [Kind] = 'ChildAbsent'");
                t.HasCheckConstraint("CK_AttendanceEvents_PickedUpBy", "[PickedUpByContactId] IS NULL OR [Kind] = 'ChildCheckedOut'");
                // A child leaves with someone, or without (Alberta plan, task 18): never both.
                t.HasCheckConstraint("CK_AttendanceEvents_LeftFor", "[LeftFor] IS NULL OR ([Kind] = 'ChildCheckedOut' AND [PickedUpByContactId] IS NULL)");
                // Someone a parent named for the day isn't on the pickup list (gaps in the plan, task 2).
                t.HasCheckConstraint("CK_AttendanceEvents_PickedUpByNotice",
                    "[PickedUpByNoticeId] IS NULL OR ([Kind] = 'ChildCheckedOut' AND [PickedUpByContactId] IS NULL AND [LeftFor] IS NULL)");
                // A guardian on their own phone only brings their child, or takes them home themselves (gaps in the plan, task 3).
                t.HasCheckConstraint("CK_AttendanceEvents_RecordedByContact",
                    "[RecordedByContactId] IS NULL OR ([RecordedByStaffMemberId] IS NULL AND ([Kind] = 'ChildCheckedIn'" +
                    " OR ([Kind] = 'ChildCheckedOut' AND [PickedUpByContactId] IS NOT NULL AND [PickedUpByContactId] = [RecordedByContactId])))");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.LeftFor).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Note).HasMaxLength(AttendanceEvent.MaxNoteLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // Every foreign key includes the organisation or the centre, so an event can't point
            // at another organisation's child, staff member or room.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AttendanceEvent>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.UndoesEventId })
                .HasPrincipalKey(e => new { e.CentreId, e.Id })
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<ClassroomTablet>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.TabletId })
                .HasPrincipalKey(t => new { t.CentreId, t.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.RecordedByStaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Contact>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.PickedUpByContactId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Contact>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.RecordedByContactId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The word must be about this same child.
            entity.HasOne<AttendanceNotice>()
                .WithMany()
                .HasForeignKey(e => new { e.ChildId, e.PickedUpByNoticeId })
                .HasPrincipalKey(n => new { n.ChildId, n.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A day's events for a centre, read in the order they happened.
            entity.HasIndex(e => new { e.CentreId, e.OccurredAtUtc });
            entity.HasIndex(e => new { e.OrganisationId, e.ChildId });
            entity.HasIndex(e => new { e.OrganisationId, e.StaffMemberId });
        });

        modelBuilder.Entity<ReportEntry>(entity =>
        {
            // Append-only, like attendance events; declaring the trigger stops EF Core using OUTPUT
            // on insert, which SQL Server refuses on a table with triggers.
            entity.ToTable("ReportEntries", t =>
            {
                t.HasTrigger("TR_ReportEntries_AppendOnly");
                // Each kind carries what it needs and nothing else, as ReportEntryRules checks
                // before saving. Each required value is tested IS NOT NULL as well: a comparison
                // with NULL is unknown, and a CHECK constraint lets unknown through.
                t.HasCheckConstraint("CK_ReportEntries_Shape", ReportEntryShape());
                // Milestone 3.2, task 2: only an activity comes from the weekly planner.
                t.HasCheckConstraint("CK_ReportEntries_PlannedActivity", "[PlannedActivityId] IS NULL OR [Kind] = 'Activity'");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Meal).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Eaten).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Bathroom).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Mood).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Supply).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Position).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Text).HasMaxLength(ReportEntryRules.MaxTextLength);
            entity.Property(e => e.TemperatureC).HasPrecision(4, 1);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // Every foreign key includes the organisation, the centre or the child, so an entry
            // can't point at another organisation's child or correct another child's entry.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ReportEntry>()
                .WithMany()
                .HasForeignKey(e => new { e.ChildId, e.ReplacesEntryId })
                .HasPrincipalKey(e => new { e.ChildId, e.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ClassroomTablet>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.TabletId })
                .HasPrincipalKey(t => new { t.CentreId, t.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.RecordedByStaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The planned activity must be at the entry's centre.
            entity.HasOne<PlannedActivity>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.PlannedActivityId })
                .HasPrincipalKey(a => new { a.CentreId, a.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A centre's day, and one child's entries, read in the order they happened.
            entity.HasIndex(e => new { e.CentreId, e.OccurredAtUtc });
            entity.HasIndex(e => new { e.ChildId, e.OccurredAtUtc });
        });

        modelBuilder.Entity<ReportSend>(entity =>
        {
            entity.ToTable("ReportSends", t => t.HasCheckConstraint(
                "CK_ReportSends_Who", "([IsScheduled] = 1 AND [SentByUserId] IS NULL) OR [IsScheduled] = 0"));
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the child must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A centre's sends on a day, and a child's sent days.
            entity.HasIndex(e => new { e.CentreId, e.Date });
            entity.HasIndex(e => new { e.ChildId, e.Date });
        });

        modelBuilder.Entity<SupplyAlertSend>(entity =>
        {
            entity.ToTable("SupplyAlertSends");
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the child must belong to the row's organisation, and the alert to the child.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ReportEntry>()
                .WithMany()
                .HasForeignKey(e => new { e.ChildId, e.ReportEntryId })
                .HasPrincipalKey(e => new { e.ChildId, e.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // An alert is sent once.
            entity.HasIndex(e => e.ReportEntryId).IsUnique();
            // A child's alerts, latest first.
            entity.HasIndex(e => new { e.ChildId, e.SentAtUtc });
        });

        modelBuilder.Entity<Observation>(entity =>
        {
            // Milestone 3.1, task 1.
            entity.ToTable("Observations", t =>
            {
                t.HasCheckConstraint("CK_Observations_Text", "LEN([Text]) > 0");
                t.HasCheckConstraint("CK_Observations_Foundations", "[Foundations] BETWEEN 0 AND 127");
                t.HasCheckConstraint("CK_Observations_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Text).HasMaxLength(Observation.MaxTextLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(Observation.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A removed photo leaves the observation without one. The service checks that the
            // photo is of the observation's children, at its centre.
            entity.HasOne<Photo>()
                .WithMany()
                .HasForeignKey(e => e.PhotoId)
                .OnDelete(DeleteBehavior.SetNull);
            // A centre's observations by day, for the room report.
            entity.HasIndex(e => new { e.CentreId, e.ObservedOn });
        });

        modelBuilder.Entity<ObservationChild>(entity =>
        {
            entity.ToTable("ObservationChildren");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            // The observation and the child must both belong to the row's organisation.
            entity.HasOne(e => e.Observation)
                .WithMany(o => o.Children)
                .HasForeignKey(e => new { e.OrganisationId, e.ObservationId })
                .HasPrincipalKey(o => new { o.OrganisationId, o.Id })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A child is in an observation once; a child's portfolio.
            entity.HasIndex(e => new { e.ObservationId, e.ChildId }).IsUnique();
            entity.HasIndex(e => e.ChildId);
        });

        modelBuilder.Entity<PlannedActivity>(entity =>
        {
            // Milestone 3.2, task 1: the weekly planner.
            entity.ToTable("PlannedActivities", t =>
            {
                t.HasCheckConstraint("CK_PlannedActivities_Title", "LEN([Title]) > 0");
                t.HasCheckConstraint("CK_PlannedActivities_Foundations", "[Foundations] BETWEEN 0 AND 127");
                t.HasCheckConstraint("CK_PlannedActivities_PlannedByName", "LEN([PlannedByName]) > 0");
                // Task 2: done means when and by whom.
                t.HasCheckConstraint("CK_PlannedActivities_Done", "([DoneAtUtc] IS NULL AND [DoneByName] IS NULL) OR ([DoneAtUtc] IS NOT NULL AND LEN([DoneByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Title).HasMaxLength(PlannedActivity.MaxTitleLength);
            entity.Property(e => e.Description).HasMaxLength(PlannedActivity.MaxDescriptionLength);
            entity.Property(e => e.PlannedByName).HasMaxLength(PlannedActivity.MaxNameLength);
            entity.Property(e => e.DoneByName).HasMaxLength(PlannedActivity.MaxNameLength);
            // Marking done checks it wasn't done in the meantime (task 2).
            entity.Property(e => e.DoneAtUtc).IsConcurrencyToken();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the row's organisation, and the room to the centre.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A room's week.
            entity.HasIndex(e => new { e.RoomId, e.Day });
        });

        modelBuilder.Entity<ImmunizationRecord>(entity =>
        {
            // Append-only: a new record is a new row, so the history is kept (Milestone 2.6, task 3).
            entity.ToTable("ImmunizationRecords", t =>
            {
                t.HasTrigger("TR_ImmunizationRecords_Stays");
                t.HasCheckConstraint("CK_ImmunizationRecords_RecordedByName", "LEN([RecordedByName]) > 0");
                // Only a record has a next due day, and it comes after the day received.
                t.HasCheckConstraint("CK_ImmunizationRecords_NextDueOn",
                    "[NextDueOn] IS NULL OR ([Status] = 'Record' AND [NextDueOn] > [ReceivedOn])");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Note).HasMaxLength(ImmunizationRecord.MaxNoteLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(ImmunizationRecord.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The child must belong to the row's organisation.
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A child's records, latest first.
            entity.HasIndex(e => new { e.ChildId, e.RecordedAtUtc });
        });

        modelBuilder.Entity<StaffCredential>(entity =>
        {
            // Append-only: a renewal is a new row, so the history is kept (Milestone 3.3, task 1).
            entity.ToTable("StaffCredentials", t =>
            {
                t.HasTrigger("TR_StaffCredentials_Stays");
                t.HasCheckConstraint("CK_StaffCredentials_RecordedByName", "LEN([RecordedByName]) > 0");
                // A registration and a first aid certificate have an expiry after their day; a check
                // and a declaration don't (their due days follow from the rules). An Alberta educator's
                // certificate may have one.
                t.HasCheckConstraint("CK_StaffCredentials_ExpiresOn",
                    "([Kind] IN ('EceRegistration', 'FirstAid') AND [ExpiresOn] IS NOT NULL AND [ExpiresOn] > [IssuedOn])"
                    + " OR ([Kind] IN ('VulnerableSectorCheck', 'OffenceDeclaration') AND [ExpiresOn] IS NULL)"
                    + " OR ([Kind] = 'EceCertificate' AND ([ExpiresOn] IS NULL OR [ExpiresOn] > [IssuedOn]))");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Reference).HasMaxLength(StaffCredential.MaxReferenceLength);
            entity.Property(e => e.Note).HasMaxLength(StaffCredential.MaxNoteLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(StaffCredential.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The staff member must belong to the row's organisation.
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A staff member's credentials, latest first.
            entity.HasIndex(e => new { e.StaffMemberId, e.RecordedAtUtc });
        });

        modelBuilder.Entity<ChildSchedule>(entity =>
        {
            // Append-only: a new usual week is a new row, so the history is kept (Milestone 3.4, task 1).
            entity.ToTable("ChildSchedules", t =>
            {
                t.HasTrigger("TR_ChildSchedules_Stays");
                t.HasCheckConstraint("CK_ChildSchedules_RecordedByName", "LEN([RecordedByName]) > 0");
                // Each day: not at all, or arriving before leaving.
                t.HasCheckConstraint("CK_ChildSchedules_Monday",
                    "([MondayArrives] IS NULL AND [MondayLeaves] IS NULL) OR ([MondayArrives] IS NOT NULL AND [MondayLeaves] IS NOT NULL AND [MondayArrives] < [MondayLeaves])");
                t.HasCheckConstraint("CK_ChildSchedules_Tuesday",
                    "([TuesdayArrives] IS NULL AND [TuesdayLeaves] IS NULL) OR ([TuesdayArrives] IS NOT NULL AND [TuesdayLeaves] IS NOT NULL AND [TuesdayArrives] < [TuesdayLeaves])");
                t.HasCheckConstraint("CK_ChildSchedules_Wednesday",
                    "([WednesdayArrives] IS NULL AND [WednesdayLeaves] IS NULL) OR ([WednesdayArrives] IS NOT NULL AND [WednesdayLeaves] IS NOT NULL AND [WednesdayArrives] < [WednesdayLeaves])");
                t.HasCheckConstraint("CK_ChildSchedules_Thursday",
                    "([ThursdayArrives] IS NULL AND [ThursdayLeaves] IS NULL) OR ([ThursdayArrives] IS NOT NULL AND [ThursdayLeaves] IS NOT NULL AND [ThursdayArrives] < [ThursdayLeaves])");
                t.HasCheckConstraint("CK_ChildSchedules_Friday",
                    "([FridayArrives] IS NULL AND [FridayLeaves] IS NULL) OR ([FridayArrives] IS NOT NULL AND [FridayLeaves] IS NOT NULL AND [FridayArrives] < [FridayLeaves])");
                t.HasCheckConstraint("CK_ChildSchedules_Saturday",
                    "([SaturdayArrives] IS NULL AND [SaturdayLeaves] IS NULL) OR ([SaturdayArrives] IS NOT NULL AND [SaturdayLeaves] IS NOT NULL AND [SaturdayArrives] < [SaturdayLeaves])");
                t.HasCheckConstraint("CK_ChildSchedules_Sunday",
                    "([SundayArrives] IS NULL AND [SundayLeaves] IS NULL) OR ([SundayArrives] IS NOT NULL AND [SundayLeaves] IS NOT NULL AND [SundayArrives] < [SundayLeaves])");
                // The second visit of a day, for a child who also comes after school: not at all, or after the first.
                foreach (var day in Enum.GetNames<DayOfWeek>())
                {
                    t.HasCheckConstraint($"CK_ChildSchedules_{day}Again",
                        $"([{day}Returns] IS NULL AND [{day}LeavesAgain] IS NULL)"
                        + $" OR ([{day}Leaves] IS NOT NULL AND [{day}Returns] IS NOT NULL AND [{day}LeavesAgain] IS NOT NULL"
                        + $" AND [{day}Leaves] < [{day}Returns] AND [{day}Returns] < [{day}LeavesAgain])");
                }
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.RecordedByName).HasMaxLength(ChildSchedule.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The child must belong to the row's organisation.
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A child's weeks, by the day they start.
            entity.HasIndex(e => new { e.ChildId, e.StartsOn });
        });

        modelBuilder.Entity<ChildMove>(entity =>
        {
            // Milestone 4.3, task 3: a move to another centre on a chosen day. Never deleted; made or
            // cancelled once (the trigger refuses anything else), so where a child has been is kept.
            entity.ToTable("ChildMoves", t =>
            {
                t.HasTrigger("TR_ChildMoves_Stays");
                t.HasCheckConstraint("CK_ChildMoves_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_ChildMoves_AnotherCentre", "[FromCentreId] <> [ToCentreId]");
                t.HasCheckConstraint("CK_ChildMoves_MadeOrCancelled",
                    "([MovedAtUtc] IS NULL OR [CancelledAtUtc] IS NULL) AND (([CancelledAtUtc] IS NULL AND [CancelledByName] IS NULL) OR ([CancelledAtUtc] IS NOT NULL AND LEN([CancelledByName]) > 0))");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.RecordedByName).HasMaxLength(ChildMove.MaxNameLength);
            entity.Property(e => e.CancelledByName).HasMaxLength(ChildMove.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The child and both centres must belong to the row's organisation, and the room to the new centre.
            entity.HasOne(e => e.Child)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.FromCentre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.FromCentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.ToCentre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ToCentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.ToRoom)
                .WithMany()
                .HasForeignKey(e => new { e.ToCentreId, e.ToRoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // One move waiting for its day per child.
            entity.HasIndex(e => e.ChildId)
                .IsUnique()
                .HasFilter("[MovedAtUtc] IS NULL AND [CancelledAtUtc] IS NULL")
                .HasDatabaseName("IX_ChildMoves_OnePending");
            // The moves due, for the mover.
            entity.HasIndex(e => e.MovesOn).HasFilter("[MovedAtUtc] IS NULL AND [CancelledAtUtc] IS NULL");
        });

        modelBuilder.Entity<SupportStaffMember>(entity =>
        {
            // Milestone 4.5, task 1: Alaga's own support staff. Not tenant data: no organisation.
            entity.ToTable("SupportStaff");
            entity.HasKey(e => e.UserId);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SupportSession>(entity =>
        {
            // Milestone 4.5, task 1: a support session into one centre. Never deleted; ended once
            // (the trigger refuses anything else), so who went into a centre, and why, is kept.
            entity.ToTable("SupportSessions", t =>
            {
                t.HasTrigger("TR_SupportSessions_Stays");
                t.HasCheckConstraint("CK_SupportSessions_SupportName", "LEN([SupportName]) > 0");
                t.HasCheckConstraint("CK_SupportSessions_Reason", "LEN([Reason]) > 0");
                t.HasCheckConstraint("CK_SupportSessions_EndsAfterOpening", "[EndsAtUtc] > [OpenedAtUtc]");
                t.HasCheckConstraint("CK_SupportSessions_Ended",
                    "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND LEN([EndedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.SupportName).HasMaxLength(SupportSession.MaxNameLength);
            entity.Property(e => e.Reason).HasMaxLength(SupportSession.MaxReasonLength);
            entity.Property(e => e.EndedByName).HasMaxLength(SupportSession.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the session's organisation.
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AlagaUser>()
                .WithMany()
                .HasForeignKey(e => e.SupportUserId)
                .OnDelete(DeleteBehavior.Restrict);
            // A support person's sessions not yet ended, for their sign-in; a centre's, for its banner.
            entity.HasIndex(e => new { e.SupportUserId, e.EndsAtUtc }).HasFilter("[EndedAtUtc] IS NULL");
            entity.HasIndex(e => new { e.OrganisationId, e.EndsAtUtc }).HasFilter("[EndedAtUtc] IS NULL");
            entity.HasIndex(e => e.OpenedAtUtc);
        });

        modelBuilder.Entity<StaffShift>(entity =>
        {
            // Milestone 3.4, task 2: a planned shift, which may change until its day.
            entity.ToTable("StaffShifts", t =>
            {
                t.HasCheckConstraint("CK_StaffShifts_PlannedByName", "LEN([PlannedByName]) > 0");
                // Starting before it ends, on one day, with a break shorter than the shift.
                t.HasCheckConstraint("CK_StaffShifts_Times",
                    "[StartsAt] < [EndsAt] AND [BreakMinutes] >= 0 AND [BreakMinutes] < DATEDIFF(MINUTE, [StartsAt], [EndsAt])");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.PlannedByName).HasMaxLength(StaffShift.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the staff member must belong to the row's organisation, and the room to
            // its centre. The staff member's centre is checked by the service, so that a staff member
            // can still move centres.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A centre's week, and a staff member's.
            entity.HasIndex(e => new { e.CentreId, e.Day });
            entity.HasIndex(e => new { e.StaffMemberId, e.Day });
        });

        modelBuilder.Entity<SeriousOccurrence>(entity =>
        {
            // Never changed or deleted: what follows is kept as steps beside it (Milestone 3.5, task 1).
            entity.ToTable("SeriousOccurrences", t =>
            {
                t.HasTrigger("TR_SeriousOccurrences_Stays");
                t.HasCheckConstraint("CK_SeriousOccurrences_Aware", "[AwareAtUtc] >= [OccurredAtUtc]");
                t.HasCheckConstraint("CK_SeriousOccurrences_WhatHappened", "LEN([WhatHappened]) > 0");
                t.HasCheckConstraint("CK_SeriousOccurrences_StartedByName", "LEN([StartedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Category).HasConversion<string>().HasMaxLength(40);
            entity.Property(e => e.Subcategory).HasMaxLength(SeriousOccurrence.MaxSubcategoryLength);
            entity.Property(e => e.WhatHappened).HasMaxLength(SeriousOccurrence.MaxWhatHappenedLength);
            entity.Property(e => e.ActionTaken).HasMaxLength(SeriousOccurrence.MaxActionTakenLength);
            entity.Property(e => e.StartedByName).HasMaxLength(SeriousOccurrence.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The steps point at the occurrence with its centre, so they stay at the same centre.
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
            // A centre's occurrences, newest first.
            entity.HasIndex(e => new { e.CentreId, e.AwareAtUtc });
        });

        modelBuilder.Entity<SeriousOccurrenceStep>(entity =>
        {
            // Never changed or deleted; each kind but an update is recorded once (Milestone 3.5, task 1).
            entity.ToTable("SeriousOccurrenceSteps", t =>
            {
                t.HasTrigger("TR_SeriousOccurrenceSteps_Stays");
                t.HasCheckConstraint("CK_SeriousOccurrenceSteps_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Reference).HasMaxLength(SeriousOccurrenceStep.MaxReferenceLength);
            entity.Property(e => e.Note).HasMaxLength(SeriousOccurrenceStep.MaxNoteLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(SeriousOccurrence.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SeriousOccurrence>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.SeriousOccurrenceId })
                .HasPrincipalKey(o => new { o.CentreId, o.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // Once each, but updates: two people recording the ministry report at once store one.
            entity.HasIndex(e => new { e.SeriousOccurrenceId, e.Kind })
                .IsUnique()
                .HasFilter("[Kind] <> 'Update'");
        });

        modelBuilder.Entity<SeriousOccurrenceNotice>(entity =>
        {
            // Never changed or deleted: a new notice replaces it, and the earlier is kept (Milestone 3.5, task 2).
            entity.ToTable("SeriousOccurrenceNotices", t =>
            {
                t.HasTrigger("TR_SeriousOccurrenceNotices_Stays");
                t.HasCheckConstraint("CK_SeriousOccurrenceNotices_Summary", "LEN([Summary]) > 0");
                t.HasCheckConstraint("CK_SeriousOccurrenceNotices_ActionTaken", "LEN([ActionTaken]) > 0");
                t.HasCheckConstraint("CK_SeriousOccurrenceNotices_PreparedByName", "LEN([PreparedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Summary).HasMaxLength(SeriousOccurrenceNotice.MaxSummaryLength);
            entity.Property(e => e.ActionTaken).HasMaxLength(SeriousOccurrenceNotice.MaxActionTakenLength);
            entity.Property(e => e.PreparedByName).HasMaxLength(SeriousOccurrence.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SeriousOccurrence>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.SeriousOccurrenceId })
                .HasPrincipalKey(o => new { o.CentreId, o.Id })
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReportableIncident>(entity =>
        {
            // Never changed or deleted: what follows is kept as steps beside it (Alberta plan, task 9).
            entity.ToTable("ReportableIncidents", t =>
            {
                t.HasTrigger("TR_ReportableIncidents_Stays");
                t.HasCheckConstraint("CK_ReportableIncidents_Aware", "[AwareAtUtc] >= [OccurredAtUtc]");
                t.HasCheckConstraint("CK_ReportableIncidents_WhatHappened", "LEN([WhatHappened]) > 0");
                t.HasCheckConstraint("CK_ReportableIncidents_ActionTaken", "LEN([ActionTaken]) > 0");
                t.HasCheckConstraint("CK_ReportableIncidents_StartedByName", "LEN([StartedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(40);
            entity.Property(e => e.WhatHappened).HasMaxLength(ReportableIncident.MaxWhatHappenedLength);
            entity.Property(e => e.ActionTaken).HasMaxLength(ReportableIncident.MaxActionTakenLength);
            entity.Property(e => e.StartedByName).HasMaxLength(ReportableIncident.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The steps point at the incident with its centre, so they stay at the same centre.
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
            // A centre's incidents, newest first.
            entity.HasIndex(e => new { e.CentreId, e.AwareAtUtc });
        });

        modelBuilder.Entity<ReportableIncidentStep>(entity =>
        {
            // Never changed or deleted (Alberta plan, task 9).
            entity.ToTable("ReportableIncidentSteps", t =>
            {
                t.HasTrigger("TR_ReportableIncidentSteps_Stays");
                t.HasCheckConstraint("CK_ReportableIncidentSteps_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(40);
            entity.Property(e => e.Reference).HasMaxLength(ReportableIncidentStep.MaxReferenceLength);
            entity.Property(e => e.Note).HasMaxLength(ReportableIncidentStep.MaxNoteLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(ReportableIncident.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ReportableIncident>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.ReportableIncidentId })
                .HasPrincipalKey(i => new { i.CentreId, i.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // Once each, but updates; a step first recorded as not needed can still be recorded as done.
            entity.HasIndex(e => new { e.ReportableIncidentId, e.Kind, e.NotNeeded })
                .IsUnique()
                .HasFilter("[Kind] <> 'Update'");
        });

        modelBuilder.Entity<StaffWage>(entity =>
        {
            // Append-only: a raise is a new row, so an older claim keeps its wage (Alberta plan, task 11).
            entity.ToTable("StaffWages", t =>
            {
                t.HasTrigger("TR_StaffWages_Stays");
                t.HasCheckConstraint("CK_StaffWages_HourlyRate", "[HourlyRate] > 0 AND [HourlyRate] <= 200");
                t.HasCheckConstraint("CK_StaffWages_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.HourlyRate).HasPrecision(6, 2);
            entity.Property(e => e.RecordedByName).HasMaxLength(StaffWage.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The staff member must belong to the row's organisation.
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A staff member's wages, by the day they start.
            entity.HasIndex(e => new { e.StaffMemberId, e.StartsOn });
        });

        modelBuilder.Entity<ClaimHours>(entity =>
        {
            // Never changed or deleted, only taken back once (Alberta plan, task 11).
            entity.ToTable("ClaimHours", t =>
            {
                t.HasTrigger("TR_ClaimHours_TakenBackOnce");
                t.HasCheckConstraint("CK_ClaimHours_Month", "DAY([Month]) = 1");
                // A child's attendance, or an educator's hours: never both.
                t.HasCheckConstraint("CK_ClaimHours_Whose",
                    "([Kind] = 'Attendance' AND [ChildId] IS NOT NULL AND [StaffMemberId] IS NULL) OR "
                    + "([Kind] IN ('Childcare', 'Administrative', 'Vacation') AND [ChildId] IS NULL AND [StaffMemberId] IS NOT NULL)");
                t.HasCheckConstraint("CK_ClaimHours_Minutes", "[Minutes] <> 0 AND [Minutes] BETWEEN -44640 AND 44640");
                t.HasCheckConstraint("CK_ClaimHours_Reason", "LEN([Reason]) > 0");
                t.HasCheckConstraint("CK_ClaimHours_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_ClaimHours_TakenBack",
                    "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Reason).HasMaxLength(Entities.ClaimHours.MaxReasonLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(Entities.ClaimHours.MaxNameLength);
            entity.Property(e => e.TakenBackByName).HasMaxLength(Entities.ClaimHours.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre, and the child or staff member, must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A centre's month, and an educator's vacation hours in a year.
            entity.HasIndex(e => new { e.CentreId, e.Month });
            entity.HasIndex(e => new { e.StaffMemberId, e.Month });
        });

        modelBuilder.Entity<MonthlyClaim>(entity =>
        {
            // Never changed or deleted, only taken back once (Alberta plan, task 11).
            entity.ToTable("MonthlyClaims", t =>
            {
                t.HasTrigger("TR_MonthlyClaims_TakenBackOnce");
                t.HasCheckConstraint("CK_MonthlyClaims_Month", "DAY([Month]) = 1");
                t.HasCheckConstraint("CK_MonthlyClaims_RecordedByName", "LEN([RecordedByName]) > 0");
                // The portal takes a claim once its month is over.
                t.HasCheckConstraint("CK_MonthlyClaims_SentOn", "[SentOn] > EOMONTH([Month])");
                t.HasCheckConstraint("CK_MonthlyClaims_TakenBack",
                    "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Reference).HasMaxLength(MonthlyClaim.MaxReferenceLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(MonthlyClaim.MaxNameLength);
            entity.Property(e => e.TakenBackByName).HasMaxLength(MonthlyClaim.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A centre's claims by month.
            entity.HasIndex(e => new { e.CentreId, e.Month });
        });

        modelBuilder.Entity<ParentFeeRule>(entity =>
        {
            entity.ToTable("ParentFeeRules", t =>
            {
                t.HasCheckConstraint("CK_ParentFeeRules_EffectiveDates", "DAY([EffectiveFrom]) = 1 AND ([EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom])");
                t.HasCheckConstraint("CK_ParentFeeRules_Amounts", "[PartTimeLimit] > 0 AND [FullTimeLimit] >= [PartTimeLimit] AND [PreschoolReduction] >= 0");
            });
            entity.Property(e => e.Province).HasMaxLength(2).IsFixedLength();
            entity.Property(e => e.FullTimeLimit).HasPrecision(8, 2);
            entity.Property(e => e.PartTimeLimit).HasPrecision(8, 2);
            entity.Property(e => e.PreschoolReduction).HasPrecision(8, 2);
            entity.Property(e => e.Source).HasMaxLength(500);
            entity.HasIndex(e => new { e.Province, e.EffectiveFrom }).IsUnique();
            entity.HasData(AlbertaFeeRules.Agreement2026);
        });

        modelBuilder.Entity<CentreFee>(entity =>
        {
            entity.ToTable("CentreFees", t =>
            {
                t.HasTrigger("TR_CentreFees_OnlyEnds");
                // Daycare's three fees go by their hours; every other line has the centre's name for it.
                t.HasCheckConstraint("CK_CentreFees_Name",
                    "([Kind] IN ('FullTime', 'PartTime', 'UnderFiftyHours') AND [Name] IS NULL)"
                    + " OR ([Kind] NOT IN ('FullTime', 'PartTime', 'UnderFiftyHours') AND [Name] IS NOT NULL AND LEN([Name]) > 0)");
                // Care is by the month.
                t.HasCheckConstraint("CK_CentreFees_IsEachTime", "[IsEachTime] = 0 OR [Kind] NOT IN ('FullTime', 'PartTime', 'UnderFiftyHours', 'OutOfSchool', 'Preschool')");
                t.HasCheckConstraint("CK_CentreFees_LastMonth", "[LastMonth] IS NULL OR DAY([LastMonth]) = 1");
                t.HasCheckConstraint("CK_CentreFees_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Name).HasMaxLength(CentreFee.MaxNameLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(CentreFee.MaxRecordedByLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.CentreId, e.Kind }).IsUnique().HasFilter("[Name] IS NULL");
        });

        modelBuilder.Entity<FeePrice>(entity =>
        {
            // Append-only: a new price is a new row, so an earlier month keeps its own (Alberta plan, task 12).
            entity.ToTable("FeePrices", t =>
            {
                t.HasTrigger("TR_FeePrices_Stays");
                t.HasCheckConstraint("CK_FeePrices_StartsOn", "DAY([StartsOn]) = 1");
                t.HasCheckConstraint("CK_FeePrices_Amount", "[Amount] BETWEEN 0 AND 5000");
                t.HasCheckConstraint("CK_FeePrices_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Amount).HasPrecision(8, 2);
            entity.Property(e => e.RecordedByName).HasMaxLength(FeePrice.MaxRecordedByLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The fee must belong to the row's organisation.
            entity.HasOne<CentreFee>()
                .WithMany(f => f.Prices)
                .HasForeignKey(e => new { e.OrganisationId, e.FeeId })
                .HasPrincipalKey(f => new { f.OrganisationId, f.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.FeeId, e.StartsOn });
        });

        modelBuilder.Entity<ChildBilling>(entity =>
        {
            // Append-only: a change is a new row from a month (Alberta plan, task 13).
            entity.ToTable("ChildBillings", t =>
            {
                t.HasTrigger("TR_ChildBillings_Stays");
                t.HasCheckConstraint("CK_ChildBillings_StartsOn", "DAY([StartsOn]) = 1");
                t.HasCheckConstraint("CK_ChildBillings_OwnAmount", "[OwnAmount] IS NULL OR [OwnAmount] BETWEEN 0 AND 5000");
                // The province asks for a record of a lower fee; no invoice at all needs a reason too.
                t.HasCheckConstraint("CK_ChildBillings_Reason", "([OwnAmount] IS NULL AND [NoInvoice] = 0) OR ([Reason] IS NOT NULL AND LEN([Reason]) > 0)");
                t.HasCheckConstraint("CK_ChildBillings_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.OwnAmount).HasPrecision(8, 2);
            entity.Property(e => e.Reason).HasMaxLength(ChildBilling.MaxReasonLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(ChildBilling.MaxRecordedByLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre, the child, the payer and the fee must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Contact>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.PayerContactId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CentreFee>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.FeeId })
                .HasPrincipalKey(f => new { f.OrganisationId, f.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.ChildId, e.StartsOn });
        });

        modelBuilder.Entity<ServiceChoice>(entity =>
        {
            // Never changed or deleted, only stopped once (Alberta plan, task 13).
            entity.ToTable("ServiceChoices", t =>
            {
                t.HasTrigger("TR_ServiceChoices_StoppedOnce");
                t.HasCheckConstraint("CK_ServiceChoices_Months", "DAY([FirstMonth]) = 1 AND ([LastMonth] IS NULL OR DAY([LastMonth]) = 1)");
                t.HasCheckConstraint("CK_ServiceChoices_Names", "LEN([AgreedByName]) > 0 AND LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_ServiceChoices_Stopped",
                    "([StoppedAtUtc] IS NULL AND [StoppedByName] IS NULL AND [LastMonth] IS NULL)"
                    + " OR ([StoppedAtUtc] IS NOT NULL AND [LastMonth] IS NOT NULL AND LEN([StoppedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.AgreedByName).HasMaxLength(ServiceChoice.MaxNameLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(ServiceChoice.MaxNameLength);
            entity.Property(e => e.StoppedByName).HasMaxLength(ServiceChoice.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The child and the service must belong to the row's organisation.
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CentreFee>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.FeeId })
                .HasPrincipalKey(f => new { f.OrganisationId, f.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A child has a service once at a time.
            entity.HasIndex(e => new { e.ChildId, e.FeeId }).IsUnique().HasFilter("[StoppedAtUtc] IS NULL");
        });

        modelBuilder.Entity<ChildSubsidy>(entity =>
        {
            // Never changed or deleted, only taken back once (Alberta plan, task 13).
            entity.ToTable("ChildSubsidies", t =>
            {
                t.HasTrigger("TR_ChildSubsidies_TakenBackOnce");
                t.HasCheckConstraint("CK_ChildSubsidies_Months", "DAY([FirstMonth]) = 1 AND DAY([LastMonth]) = 1 AND [LastMonth] >= [FirstMonth]");
                t.HasCheckConstraint("CK_ChildSubsidies_Amount", "[Amount] > 0 AND [Amount] <= 5000");
                t.HasCheckConstraint("CK_ChildSubsidies_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_ChildSubsidies_TakenBack",
                    "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Amount).HasPrecision(8, 2);
            entity.Property(e => e.Reference).HasMaxLength(ChildSubsidy.MaxReferenceLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(ChildSubsidy.MaxNameLength);
            entity.Property(e => e.TakenBackByName).HasMaxLength(ChildSubsidy.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The child must belong to the row's organisation.
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.ChildId);
        });

        modelBuilder.Entity<ChildCharge>(entity =>
        {
            // Never changed or deleted, only taken back once, and not while an invoice has it (Alberta plan, task 14).
            entity.ToTable("ChildCharges", t =>
            {
                t.HasTrigger("TR_ChildCharges_TakenBackOnce");
                t.HasCheckConstraint("CK_ChildCharges_Amount",
                    "([Kind] = 'Credit' AND [Amount] BETWEEN -5000 AND -0.01) OR ([Kind] <> 'Credit' AND [Amount] BETWEEN 0.01 AND 5000)");
                // A service is one from the price list that a parent agreed to; nothing else is.
                t.HasCheckConstraint("CK_ChildCharges_Service",
                    "([Kind] = 'Service' AND [FeeId] IS NOT NULL AND [AgreedOn] IS NOT NULL AND [AgreedByName] IS NOT NULL AND LEN([AgreedByName]) > 0)"
                    + " OR ([Kind] <> 'Service' AND [FeeId] IS NULL AND [AgreedOn] IS NULL AND [AgreedByName] IS NULL)");
                t.HasCheckConstraint("CK_ChildCharges_Note", "([Note] IS NULL AND [Kind] <> 'Credit') OR ([Note] IS NOT NULL AND LEN([Note]) > 0)");
                t.HasCheckConstraint("CK_ChildCharges_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_ChildCharges_TakenBack",
                    "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND [TakenBackByName] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Note).HasMaxLength(ChildCharge.MaxNoteLength);
            entity.Property(e => e.Amount).HasPrecision(8, 2);
            entity.Property(e => e.AgreedByName).HasMaxLength(ChildCharge.MaxRecordedByLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(ChildCharge.MaxRecordedByLength);
            entity.Property(e => e.TakenBackByName).HasMaxLength(ChildCharge.MaxRecordedByLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre, the child and the service must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CentreFee>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.FeeId })
                .HasPrincipalKey(f => new { f.OrganisationId, f.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.CentreId, e.ChargedOn });
        });

        modelBuilder.Entity<Invoice>(entity =>
        {
            // Never changed or deleted, only emailed and cancelled once (Alberta plan, task 14).
            entity.ToTable("Invoices", t =>
            {
                t.HasTrigger("TR_Invoices_CancelledOnce");
                t.HasCheckConstraint("CK_Invoices_Number", "[Number] > 0");
                t.HasCheckConstraint("CK_Invoices_Month", "DAY([Month]) = 1");
                t.HasCheckConstraint("CK_Invoices_DueOn", "[DueOn] >= [IssuedOn]");
                t.HasCheckConstraint("CK_Invoices_Names", "LEN([PayerName]) > 0 AND LEN([CentreName]) > 0 AND LEN([IssuedByName]) > 0");
                t.HasCheckConstraint("CK_Invoices_Emailed",
                    "([EmailedAtUtc] IS NULL AND [EmailedTo] IS NULL) OR ([EmailedAtUtc] IS NOT NULL AND [EmailedTo] IS NOT NULL AND LEN([EmailedTo]) > 0)");
                t.HasCheckConstraint("CK_Invoices_Cancelled",
                    "([CancelledAtUtc] IS NULL AND [CancelledByName] IS NULL AND [CancelReason] IS NULL)"
                    + " OR ([CancelledAtUtc] IS NOT NULL AND [CancelledByName] IS NOT NULL AND LEN([CancelledByName]) > 0 AND [CancelReason] IS NOT NULL AND LEN([CancelReason]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.PayerName).HasMaxLength(Invoice.MaxNameLength);
            entity.Property(e => e.CentreName).HasMaxLength(Invoice.MaxNameLength);
            entity.Property(e => e.HowToPay).HasMaxLength(Centre.MaxHowToPayLength);
            entity.Property(e => e.Total).HasPrecision(10, 2);
            entity.Property(e => e.IssuedByName).HasMaxLength(Invoice.MaxNameLength);
            entity.Property(e => e.EmailedTo).HasMaxLength(Invoice.MaxEmailLength);
            entity.Property(e => e.CancelledByName).HasMaxLength(Invoice.MaxNameLength);
            entity.Property(e => e.CancelReason).HasMaxLength(Invoice.MaxReasonLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and who pays must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Contact>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.PayerContactId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.CentreId, e.Number }).IsUnique();
            entity.HasIndex(e => new { e.CentreId, e.Month });
        });

        modelBuilder.Entity<InvoiceLine>(entity =>
        {
            // Never changed or deleted; what it bills is cleared when its invoice is cancelled (Alberta plan, task 14).
            entity.ToTable("InvoiceLines", t =>
            {
                t.HasTrigger("TR_InvoiceLines_Stays");
                t.HasCheckConstraint("CK_InvoiceLines_Position", "[Position] > 0");
                t.HasCheckConstraint("CK_InvoiceLines_ChildName", "LEN([ChildName]) > 0");
                t.HasCheckConstraint("CK_InvoiceLines_Charge",
                    "([Kind] = 'Charge' AND [ChargeId] IS NOT NULL AND [Charge] IS NOT NULL AND [ChargedOn] IS NOT NULL)"
                    + " OR ([Kind] <> 'Charge' AND [ChargeId] IS NULL AND [Charge] IS NULL AND [ChargedOn] IS NULL)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.ChildName).HasMaxLength(InvoiceLine.MaxChildNameLength);
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Fee).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Charge).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Name).HasMaxLength(CentreFee.MaxNameLength);
            entity.Property(e => e.Note).HasMaxLength(ChildCharge.MaxNoteLength);
            entity.Property(e => e.Amount).HasPrecision(8, 2);
            entity.Property(e => e.BilledFor).HasMaxLength(InvoiceLine.MaxBilledForLength).IsUnicode(false);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The invoice, the child and the charge must belong to the row's organisation.
            entity.HasOne<Invoice>()
                .WithMany(i => i.Lines)
                .HasForeignKey(e => new { e.OrganisationId, e.InvoiceId })
                .HasPrincipalKey(i => new { i.OrganisationId, i.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ChildCharge>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChargeId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The same thing is never on two invoices that stand.
            entity.HasIndex(e => e.BilledFor).IsUnique().HasFilter("[BilledFor] IS NOT NULL");
            entity.HasIndex(e => new { e.InvoiceId, e.Position }).IsUnique();
        });

        modelBuilder.Entity<FamilyPayment>(entity =>
        {
            // Never changed or deleted, only taken back once (Alberta plan, task 15).
            entity.ToTable("FamilyPayments", t =>
            {
                t.HasTrigger("TR_FamilyPayments_TakenBackOnce");
                t.HasCheckConstraint("CK_FamilyPayments_Amount", "[Amount] <> 0 AND [Amount] BETWEEN -50000 AND 50000");
                t.HasCheckConstraint("CK_FamilyPayments_Reference", "[Reference] IS NULL OR LEN([Reference]) > 0");
                t.HasCheckConstraint("CK_FamilyPayments_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_FamilyPayments_TakenBack",
                    "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND [TakenBackByName] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Method).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Amount).HasPrecision(8, 2);
            entity.Property(e => e.Reference).HasMaxLength(FamilyPayment.MaxReferenceLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(FamilyPayment.MaxRecordedByLength);
            entity.Property(e => e.TakenBackByName).HasMaxLength(FamilyPayment.MaxRecordedByLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and who pays must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Contact>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.PayerContactId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // Two people with the same bank statement can't both record a payment: a second one that is really
            // another payment has a reference of its own.
            entity.HasIndex(e => new { e.CentreId, e.PayerContactId, e.PaidOn, e.Method, e.Amount, e.Reference })
                .IsUnique()
                .HasFilter("[TakenBackAtUtc] IS NULL")
                .HasDatabaseName("IX_FamilyPayments_Once");
        });

        modelBuilder.Entity<EmergencyRollCall>(entity =>
        {
            // Ended once, never deleted (Milestone 3.5, task 3).
            entity.ToTable("EmergencyRollCalls", t =>
            {
                t.HasTrigger("TR_EmergencyRollCalls_EndedOnce");
                t.HasCheckConstraint("CK_EmergencyRollCalls_Reason", "LEN([Reason]) > 0");
                t.HasCheckConstraint("CK_EmergencyRollCalls_StartedByName", "LEN([StartedByName]) > 0");
                t.HasCheckConstraint("CK_EmergencyRollCalls_Ended",
                    "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND LEN([EndedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Reason).HasMaxLength(EmergencyRollCall.MaxReasonLength);
            entity.Property(e => e.StartedByName).HasMaxLength(EmergencyRollCall.MaxNameLength);
            entity.Property(e => e.EndedByName).HasMaxLength(EmergencyRollCall.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The entries point at the roll call with its centre, so they stay at the same centre.
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
            // A centre's roll calls, newest first.
            entity.HasIndex(e => new { e.CentreId, e.StartedAtUtc });
        });

        modelBuilder.Entity<EmergencyRollCallEntry>(entity =>
        {
            // Accounted for once, never deleted (Milestone 3.5, task 3).
            entity.ToTable("EmergencyRollCallEntries", t =>
            {
                t.HasTrigger("TR_EmergencyRollCallEntries_AccountedOnce");
                t.HasCheckConstraint("CK_EmergencyRollCallEntries_Name", "LEN([Name]) > 0");
                t.HasCheckConstraint("CK_EmergencyRollCallEntries_Accounted",
                    "([AccountedAtUtc] IS NULL AND [AccountedByName] IS NULL) OR ([AccountedAtUtc] IS NOT NULL AND LEN([AccountedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(10);
            entity.Property(e => e.Name).HasMaxLength(EmergencyRollCallEntry.MaxPersonNameLength);
            entity.Property(e => e.RoomName).HasMaxLength(EmergencyRollCall.MaxNameLength);
            entity.Property(e => e.AccountedByName).HasMaxLength(EmergencyRollCall.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<EmergencyRollCall>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RollCallId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // Each person once in a roll call.
            entity.HasIndex(e => new { e.RollCallId, e.Kind, e.PersonId }).IsUnique();
        });

        modelBuilder.Entity<SafetyDrill>(entity =>
        {
            // Never changed or deleted: kept past the 12 months O. Reg. 137/15, s. 68(1)(e) asks (Milestone 3.5, task 4).
            entity.ToTable("SafetyDrills", t =>
            {
                t.HasTrigger("TR_SafetyDrills_Stays");
                t.HasCheckConstraint("CK_SafetyDrills_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_SafetyDrills_Counts",
                    "([DurationSeconds] IS NULL OR [DurationSeconds] >= 0) AND ([ChildrenCount] IS NULL OR [ChildrenCount] >= 0) AND ([StaffCount] IS NULL OR [StaffCount] >= 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(40);
            entity.Property(e => e.Notes).HasMaxLength(SafetyDrill.MaxNotesLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(SafetyDrill.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.CentreId, e.HeldAtUtc });
        });

        modelBuilder.Entity<Hazard>(entity =>
        {
            // Never changed or deleted: what happens next is a step (Milestone 3.5, task 5).
            entity.ToTable("Hazards", t =>
            {
                t.HasTrigger("TR_Hazards_Stays");
                t.HasCheckConstraint("CK_Hazards_Location", "LEN([Location]) > 0");
                t.HasCheckConstraint("CK_Hazards_Description", "LEN([Description]) > 0");
                t.HasCheckConstraint("CK_Hazards_Steps", "LEN([Steps]) > 0");
                t.HasCheckConstraint("CK_Hazards_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Location).HasMaxLength(Hazard.MaxLocationLength);
            entity.Property(e => e.Description).HasMaxLength(Hazard.MaxDescriptionLength);
            entity.Property(e => e.Steps).HasMaxLength(Hazard.MaxStepsLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(Hazard.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A step names its centre and hazard together, so it can't point at another centre's hazard.
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
        });

        modelBuilder.Entity<HazardStep>(entity =>
        {
            // Never changed or deleted (Milestone 3.5, task 5).
            entity.ToTable("HazardSteps", t =>
            {
                t.HasTrigger("TR_HazardSteps_Stays");
                t.HasCheckConstraint("CK_HazardSteps_Note", "LEN([Note]) > 0");
                t.HasCheckConstraint("CK_HazardSteps_RecordedByName", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Note).HasMaxLength(HazardStep.MaxNoteLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(Hazard.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Hazard>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.HazardId })
                .HasPrincipalKey(h => new { h.CentreId, h.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The families are told once and a hazard is removed once; updates, any number.
            entity.HasIndex(e => new { e.HazardId, e.Kind })
                .IsUnique()
                .HasFilter("[Kind] <> 'Update'");
        });

        modelBuilder.Entity<SeriousOccurrenceAnalysis>(entity =>
        {
            // Never changed or deleted: a new one replaces it, and the earlier is kept (Milestone 3.5, task 6).
            entity.ToTable("SeriousOccurrenceAnalyses", t =>
            {
                t.HasTrigger("TR_SeriousOccurrenceAnalyses_Stays");
                t.HasCheckConstraint("CK_SeriousOccurrenceAnalyses_Patterns", "LEN([Patterns]) > 0");
                t.HasCheckConstraint("CK_SeriousOccurrenceAnalyses_Actions", "LEN([Actions]) > 0");
                t.HasCheckConstraint("CK_SeriousOccurrenceAnalyses_PreparedByName", "LEN([PreparedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Patterns).HasMaxLength(SeriousOccurrenceAnalysis.MaxTextLength);
            entity.Property(e => e.Actions).HasMaxLength(SeriousOccurrenceAnalysis.MaxTextLength);
            entity.Property(e => e.PreparedByName).HasMaxLength(SeriousOccurrenceAnalysis.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.CentreId, e.Year, e.PreparedAtUtc });
        });

        modelBuilder.Entity<TimePunch>(entity =>
        {
            // Append-only: a punch is what happened; corrections are kept beside it (Milestone 3.4, tasks 4 and 6).
            entity.ToTable("TimePunches", t =>
            {
                t.HasTrigger("TR_TimePunches_Stays");
                t.HasCheckConstraint("CK_TimePunches_RecordedByName", "LEN([RecordedByName]) > 0");
            });

        modelBuilder.Entity<TimeOffRequest>(entity =>
        {
            // Decided once: the trigger refuses deletes, and changes to a request already decided
            // (Milestone 3.4, task 5).
            entity.ToTable("TimeOffRequests", t =>
            {
                t.HasTrigger("TR_TimeOffRequests_Decided");
                t.HasCheckConstraint("CK_TimeOffRequests_Days", "[FirstDay] <= [LastDay]");
                t.HasCheckConstraint("CK_TimeOffRequests_RequestedByName", "LEN([RequestedByName]) > 0");
                t.HasCheckConstraint("CK_TimeOffRequests_Decision",
                    "([State] = 'Requested' AND [DecidedAtUtc] IS NULL AND [DecidedByName] IS NULL) OR "
                    + "([State] IN ('Approved', 'Declined') AND [DecidedAtUtc] IS NOT NULL AND LEN([DecidedByName]) > 0)");
            });

        modelBuilder.Entity<TimePunchCorrection>(entity =>
        {
            // Append-only, as the punches it sits beside (Milestone 3.4, task 6).
            entity.ToTable("TimePunchCorrections", t =>
            {
                t.HasTrigger("TR_TimePunchCorrections_Stays");
                t.HasCheckConstraint("CK_TimePunchCorrections_What",
                    "([VoidsPunchId] IS NOT NULL AND [Kind] IS NULL AND [AtUtc] IS NULL) OR "
                    + "([VoidsPunchId] IS NULL AND [Kind] IS NOT NULL AND [AtUtc] IS NOT NULL)");
                t.HasCheckConstraint("CK_TimePunchCorrections_Reason", "LEN([Reason]) > 0");
                t.HasCheckConstraint("CK_TimePunchCorrections_CorrectedByName", "LEN([CorrectedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Reason).HasMaxLength(TimePunchCorrection.MaxReasonLength);
            entity.Property(e => e.CorrectedByName).HasMaxLength(TimePunchCorrection.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the staff member must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A staff member's corrections, read with their punches.
            entity.HasIndex(e => e.StaffMemberId);
        });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.State).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Note).HasMaxLength(TimeOffRequest.MaxNoteLength);
            entity.Property(e => e.RequestedByName).HasMaxLength(TimeOffRequest.MaxNameLength);
            entity.Property(e => e.DecidedByName).HasMaxLength(TimeOffRequest.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the staff member must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A centre's requests by day, and a staff member's.
            entity.HasIndex(e => new { e.CentreId, e.LastDay });
            entity.HasIndex(e => new { e.StaffMemberId, e.LastDay });
        });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.RecordedByName).HasMaxLength(TimePunch.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the staff member must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A staff member's punches in order, and a centre's.
            entity.HasIndex(e => new { e.StaffMemberId, e.AtUtc });
            entity.HasIndex(e => new { e.CentreId, e.AtUtc });
        });

        modelBuilder.Entity<PhotoConsent>(entity =>
        {
            // Append-only: a new answer is a new row, so the history is kept.
            entity.ToTable("PhotoConsents", t =>
            {
                t.HasTrigger("TR_PhotoConsents_AppendOnly");
                t.HasCheckConstraint("CK_PhotoConsents_GivenBy", "LEN([GivenBy]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.GivenBy).HasMaxLength(PhotoConsent.MaxGivenByLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The child must belong to the row's organisation.
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A child's answers, latest last.
            entity.HasIndex(e => new { e.ChildId, e.RecordedAtUtc });
        });

        modelBuilder.Entity<CentrePolicy>(entity =>
        {
            // Append-only: what the centre says next about a policy is a new row (gaps in the plan, task 1).
            entity.ToTable("CentrePolicies", t =>
            {
                t.HasTrigger("TR_CentrePolicies_Stays");
                t.HasCheckConstraint("CK_CentrePolicies_PolicyKey", "LEN([PolicyKey]) > 0 AND CHARINDEX(' ', [PolicyKey]) = 0");
                t.HasCheckConstraint("CK_CentrePolicies_Title", "[Title] IS NULL OR LEN([Title]) > 0");
                t.HasCheckConstraint("CK_CentrePolicies_Note", "[Note] IS NULL OR LEN([Note]) > 0");
                t.HasCheckConstraint("CK_CentrePolicies_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_CentrePolicies_RepeatMonths", "[RepeatMonths] IS NULL OR [RepeatMonths] BETWEEN 1 AND 60");
                // A policy the centre doesn't have says nothing about training.
                t.HasCheckConstraint("CK_CentrePolicies_Unused", "[IsUsed] = 1 OR ([ChangedOn] IS NULL AND [TrainedSince] IS NULL AND [RepeatMonths] IS NULL)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.PolicyKey).HasMaxLength(CentrePolicy.MaxKeyLength);
            entity.Property(e => e.Title).HasMaxLength(CentrePolicy.MaxTitleLength);
            entity.Property(e => e.Note).HasMaxLength(CentrePolicy.MaxNoteLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(CentrePolicy.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // What was said about a centre's policies, latest last.
            entity.HasIndex(e => new { e.CentreId, e.PolicyKey, e.RecordedAtUtc });
        });

        modelBuilder.Entity<StaffTraining>(entity =>
        {
            // Never changed or deleted, only taken back once (gaps in the plan, task 1).
            entity.ToTable("StaffTrainings", t =>
            {
                t.HasTrigger("TR_StaffTrainings_TakenBackOnce");
                t.HasCheckConstraint("CK_StaffTrainings_Policies", "LEN([Policies]) > 0");
                t.HasCheckConstraint("CK_StaffTrainings_How", "[How] IS NULL OR LEN([How]) > 0");
                t.HasCheckConstraint("CK_StaffTrainings_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_StaffTrainings_TakenBack",
                    "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL) OR ([TakenBackAtUtc] IS NOT NULL AND [TakenBackByName] IS NOT NULL AND LEN([TakenBackByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.How).HasMaxLength(StaffTraining.MaxHowLength);
            entity.Property(e => e.Policies).HasMaxLength(StaffTraining.MaxPoliciesLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(StaffTraining.MaxNameLength);
            entity.Property(e => e.TakenBackByName).HasMaxLength(StaffTraining.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The people in it point at the training with its centre, so they stay at the same one.
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
            entity.HasIndex(e => new { e.CentreId, e.HeldOn });
        });

        modelBuilder.Entity<StaffTrainingPerson>(entity =>
        {
            entity.ToTable("StaffTrainingPeople", t => t.HasTrigger("TR_StaffTrainingPeople_Stays"));
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffTraining>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.TrainingId })
                .HasPrincipalKey(t => new { t.CentreId, t.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // Each person once in a training.
            entity.HasIndex(e => new { e.TrainingId, e.StaffMemberId }).IsUnique();
        });

        modelBuilder.Entity<AttendanceNotice>(entity =>
        {
            // Never changed or deleted, only taken back once (gaps in the plan, task 2).
            entity.ToTable("AttendanceNotices", t =>
            {
                t.HasTrigger("TR_AttendanceNotices_TakenBackOnce");
                // Each kind carries what it needs and nothing it doesn't.
                t.HasCheckConstraint("CK_AttendanceNotices_Shape",
                    "([Kind] = 'Away' AND [Reason] IS NOT NULL AND [At] IS NULL AND [PersonName] IS NULL)" +
                    " OR ([Kind] = 'Late' AND [Reason] IS NULL AND [At] IS NOT NULL AND [PersonName] IS NULL)" +
                    " OR ([Kind] = 'Pickup' AND [Reason] IS NULL AND ([At] IS NOT NULL OR [PersonName] IS NOT NULL))" +
                    " OR ([Kind] = 'NoAnswer' AND [Reason] IS NULL AND [At] IS NOT NULL AND [PersonName] IS NULL)");
                t.HasCheckConstraint("CK_AttendanceNotices_Days", "[LastDay] = [FirstDay] OR ([Kind] = 'Away' AND [LastDay] > [FirstDay])");
                t.HasCheckConstraint("CK_AttendanceNotices_Person",
                    "([PersonName] IS NULL AND [PersonRelationship] IS NULL AND [PersonPhone] IS NULL)" +
                    " OR ([PersonName] IS NOT NULL AND LEN([PersonName]) > 0 AND [PersonRelationship] IS NOT NULL AND LEN([PersonRelationship]) > 0 AND ([PersonPhone] IS NULL OR LEN([PersonPhone]) > 0))");
                // Somebody said it, or nobody answered.
                t.HasCheckConstraint("CK_AttendanceNotices_ToldBy",
                    "([Kind] = 'NoAnswer' AND [ToldBy] IS NULL AND [Heard] IS NULL) OR ([Kind] <> 'NoAnswer' AND [ToldBy] IS NOT NULL AND LEN([ToldBy]) > 0 AND [Heard] IS NOT NULL)");
                t.HasCheckConstraint("CK_AttendanceNotices_Note", "[Note] IS NULL OR LEN([Note]) > 0");
                t.HasCheckConstraint("CK_AttendanceNotices_RecordedByName", "LEN([RecordedByName]) > 0");
                t.HasCheckConstraint("CK_AttendanceNotices_TakenBack",
                    "([TakenBackAtUtc] IS NULL AND [TakenBackByName] IS NULL AND [TakenBackFrom] IS NULL)" +
                    " OR ([TakenBackAtUtc] IS NOT NULL AND [TakenBackByName] IS NOT NULL AND LEN([TakenBackByName]) > 0" +
                    " AND [TakenBackFrom] IS NOT NULL AND [TakenBackFrom] >= [FirstDay] AND [TakenBackFrom] <= [LastDay])");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Reason).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Heard).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.PersonName).HasMaxLength(AttendanceNoticeRules.MaxNameLength);
            entity.Property(e => e.PersonRelationship).HasMaxLength(AttendanceNoticeRules.MaxRelationshipLength);
            entity.Property(e => e.PersonPhone).HasMaxLength(AttendanceNoticeRules.MaxPhoneLength);
            entity.Property(e => e.Note).HasMaxLength(AttendanceNoticeRules.MaxNoteLength);
            entity.Property(e => e.ToldBy).HasMaxLength(AttendanceNoticeRules.MaxNameLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(AttendanceNoticeRules.MaxNameLength);
            entity.Property(e => e.TakenBackByName).HasMaxLength(AttendanceNoticeRules.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the child must belong to the row's organisation, and the tablet to its centre.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ClassroomTablet>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.TabletId })
                .HasPrincipalKey(t => new { t.CentreId, t.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.RecordedByStaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // What stands at a centre on a day.
            entity.HasIndex(e => new { e.CentreId, e.LastDay, e.FirstDay });
        });

        modelBuilder.Entity<Outing>(entity =>
        {
            // What parents signed never changes: an outing is ended, and another takes its place (gaps in the plan, task 5).
            entity.ToTable("Outings", t =>
            {
                t.HasTrigger("TR_Outings_Stays");
                // One on a day has its day and times; a regular one says how often.
                t.HasCheckConstraint("CK_Outings_Shape",
                    "([Kind] = 'OneDay' AND [Day] IS NOT NULL AND [LeavesAt] IS NOT NULL AND [BackAt] IS NOT NULL AND [BackAt] > [LeavesAt] AND [HowOften] IS NULL)" +
                    " OR ([Kind] = 'Regular' AND [Day] IS NULL AND [LeavesAt] IS NULL AND [BackAt] IS NULL AND [HowOften] IS NOT NULL AND LEN([HowOften]) > 0)");
                t.HasCheckConstraint("CK_Outings_Words",
                    "LEN([Place]) > 0 AND LEN([Activity]) > 0 AND LEN([Transportation]) > 0 AND LEN([Supervision]) > 0 AND LEN([Contact]) > 0 AND ([Note] IS NULL OR LEN([Note]) > 0)");
                t.HasCheckConstraint("CK_Outings_CreatedByName", "LEN([CreatedByName]) > 0");
                t.HasCheckConstraint("CK_Outings_Ended",
                    "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedByName] IS NOT NULL AND LEN([EndedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Place).HasMaxLength(OutingRules.MaxPlaceLength);
            entity.Property(e => e.Activity).HasMaxLength(OutingRules.MaxActivityLength);
            entity.Property(e => e.HowOften).HasMaxLength(OutingRules.MaxHowOftenLength);
            entity.Property(e => e.Transportation).HasMaxLength(OutingRules.MaxTransportationLength);
            entity.Property(e => e.Supervision).HasMaxLength(OutingRules.MaxSupervisionLength);
            entity.Property(e => e.Contact).HasMaxLength(OutingRules.MaxContactLength);
            entity.Property(e => e.Note).HasMaxLength(OutingRules.MaxNoteLength);
            entity.Property(e => e.CreatedByName).HasMaxLength(OutingRules.MaxNameLength);
            entity.Property(e => e.EndedByName).HasMaxLength(OutingRules.MaxNameLength);
            // Two directors at once: only one of them ends it, or puts another in its place.
            entity.Property(e => e.EndedAtUtc).IsConcurrencyToken();
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // Only another of the same centre's, and each is replaced once.
            entity.HasOne<Outing>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.ReplacesId })
                .HasPrincipalKey(e => new { e.CentreId, e.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.ReplacesId).IsUnique();
            entity.HasIndex(e => new { e.CentreId, e.Day });
        });

        modelBuilder.Entity<OutingRoom>(entity =>
        {
            entity.ToTable("OutingRooms");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The outing and the room must be the same centre's, and the centre the organisation's.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Outing>()
                .WithMany(o => o.Rooms)
                .HasForeignKey(e => new { e.CentreId, e.OutingId })
                .HasPrincipalKey(o => new { o.CentreId, o.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.OutingId, e.RoomId }).IsUnique();
        });

        modelBuilder.Entity<OutingConsent>(entity =>
        {
            // Append-only: what a parent signs next is a new row, so the history is kept.
            entity.ToTable("OutingConsents", t =>
            {
                t.HasTrigger("TR_OutingConsents_Stays");
                t.HasCheckConstraint("CK_OutingConsents_Signed",
                    "LEN([SignedByName]) > 0 AND ([SignedByRelationship] IS NULL OR LEN([SignedByRelationship]) > 0)");
                // Signed in the app by the parent, or on paper and typed in by a director.
                t.HasCheckConstraint("CK_OutingConsents_RecordedBy",
                    "([SignedByUserId] IS NOT NULL AND [RecordedByName] IS NULL AND [RecordedByUserId] IS NULL)" +
                    " OR ([SignedByUserId] IS NULL AND [RecordedByName] IS NOT NULL AND LEN([RecordedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.SignedByName).HasMaxLength(OutingRules.MaxNameLength);
            entity.Property(e => e.SignedByRelationship).HasMaxLength(OutingConsent.MaxRelationshipLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(OutingRules.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The outing and the child must belong to the row's organisation.
            entity.HasOne<Outing>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.OutingId })
                .HasPrincipalKey(o => new { o.OrganisationId, o.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // A child's answers about an outing.
            entity.HasIndex(e => new { e.OutingId, e.ChildId });
        });

        modelBuilder.Entity<IndividualPlan>(entity =>
        {
            // What a parent agreed to and staff read never changes: a plan is ended, and another takes its
            // place (gaps in the plan, task 6). Only the medication's date and the reminder's time can.
            entity.ToTable("IndividualPlans", t =>
            {
                t.HasTrigger("TR_IndividualPlans_Stays");
                t.HasCheckConstraint("CK_IndividualPlans_For", "[SevereAllergy] = 1 OR [MedicalNeed] = 1");
                t.HasCheckConstraint("CK_IndividualPlans_Words",
                    "LEN([Condition]) > 0 AND LEN([Signs]) > 0 AND LEN([Steps]) > 0" +
                    string.Concat(new[] { "Medication", "CarriedBy", "Prevention", "Devices", "Supports", "Away", "Consulted", "Note" }
                        .Select(part => $" AND ([{part}] IS NULL OR LEN([{part}]) > 0)")));
                t.HasCheckConstraint("CK_IndividualPlans_Expires", "[MedicationExpiresOn] IS NULL OR [Medication] IS NOT NULL");
                t.HasCheckConstraint("CK_IndividualPlans_CreatedByName", "LEN([CreatedByName]) > 0");
                t.HasCheckConstraint("CK_IndividualPlans_Ended",
                    "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedByName] IS NOT NULL AND LEN([EndedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Condition).HasMaxLength(IndividualPlanRules.MaxConditionLength);
            entity.Property(e => e.Signs).HasMaxLength(IndividualPlanRules.MaxTextLength);
            entity.Property(e => e.Steps).HasMaxLength(IndividualPlanRules.MaxTextLength);
            entity.Property(e => e.Medication).HasMaxLength(IndividualPlanRules.MaxTextLength);
            entity.Property(e => e.CarriedBy).HasMaxLength(IndividualPlanRules.MaxCarriedByLength);
            entity.Property(e => e.Prevention).HasMaxLength(IndividualPlanRules.MaxTextLength);
            entity.Property(e => e.Devices).HasMaxLength(IndividualPlanRules.MaxTextLength);
            entity.Property(e => e.Supports).HasMaxLength(IndividualPlanRules.MaxTextLength);
            entity.Property(e => e.Away).HasMaxLength(IndividualPlanRules.MaxTextLength);
            entity.Property(e => e.Consulted).HasMaxLength(IndividualPlanRules.MaxConsultedLength);
            entity.Property(e => e.Note).HasMaxLength(IndividualPlanRules.MaxTextLength);
            entity.Property(e => e.CreatedByName).HasMaxLength(IndividualPlanRules.MaxNameLength);
            entity.Property(e => e.EndedByName).HasMaxLength(IndividualPlanRules.MaxNameLength);
            // Two directors at once: only one of them ends it, or puts another in its place.
            entity.Property(e => e.EndedAtUtc).IsConcurrencyToken();
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasAlternateKey(e => new { e.ChildId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Child)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // Only another of the same child's, and each is replaced once.
            entity.HasOne<IndividualPlan>()
                .WithMany()
                .HasForeignKey(e => new { e.ChildId, e.ReplacesId })
                .HasPrincipalKey(e => new { e.ChildId, e.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.ReplacesId).IsUnique();
            // A child has one plan at a time.
            entity.HasIndex(e => e.ChildId)
                .IsUnique()
                .HasFilter("[EndedAtUtc] IS NULL")
                .HasDatabaseName("IX_IndividualPlans_OneAtATime");
        });

        modelBuilder.Entity<IndividualPlanAgreement>(entity =>
        {
            // Append-only: agreeing again is a new row, so the history is kept.
            entity.ToTable("IndividualPlanAgreements", t =>
            {
                t.HasTrigger("TR_IndividualPlanAgreements_Stays");
                t.HasCheckConstraint("CK_IndividualPlanAgreements_Signed",
                    "LEN([SignedByName]) > 0 AND ([SignedByRelationship] IS NULL OR LEN([SignedByRelationship]) > 0)");
                // Signed in the app by the parent, or on paper and typed in by a director.
                t.HasCheckConstraint("CK_IndividualPlanAgreements_RecordedBy",
                    "([SignedByUserId] IS NOT NULL AND [RecordedByName] IS NULL AND [RecordedByUserId] IS NULL)" +
                    " OR ([SignedByUserId] IS NULL AND [RecordedByName] IS NOT NULL AND LEN([RecordedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.SignedByName).HasMaxLength(IndividualPlanRules.MaxNameLength);
            entity.Property(e => e.SignedByRelationship).HasMaxLength(IndividualPlanAgreement.MaxRelationshipLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(IndividualPlanRules.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The plan must belong to the row's organisation.
            entity.HasOne<IndividualPlan>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.PlanId })
                .HasPrincipalKey(p => new { p.OrganisationId, p.Id })
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<IndividualPlanReading>(entity =>
        {
            // Append-only, and once for each person and plan.
            entity.ToTable("IndividualPlanReadings", t =>
            {
                t.HasTrigger("TR_IndividualPlanReadings_Stays");
                t.HasCheckConstraint("CK_IndividualPlanReadings_RecordedByName", "[RecordedByName] IS NULL OR LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.RecordedByName).HasMaxLength(IndividualPlanRules.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The plan and the staff member must belong to the row's organisation.
            entity.HasOne<IndividualPlan>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.PlanId })
                .HasPrincipalKey(p => new { p.OrganisationId, p.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.StaffMember)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.StaffMemberId })
                .HasPrincipalKey(s => new { s.OrganisationId, s.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.PlanId, e.StaffMemberId }).IsUnique();
        });

        modelBuilder.Entity<CalendarDay>(entity =>
        {
            entity.ToTable("CalendarDays", t =>
            {
                t.HasCheckConstraint("CK_CalendarDays_Days", "[LastDay] >= [FirstDay]");
                // Only an early closing and an event have times, and only a closing can be one nobody saw coming.
                t.HasCheckConstraint("CK_CalendarDays_Shape",
                    "([Kind] = 'Closed' AND [StartsAt] IS NULL AND [EndsAt] IS NULL)" +
                    " OR ([Kind] = 'ClosesEarly' AND [StartsAt] IS NULL AND [EndsAt] IS NOT NULL)" +
                    " OR ([Kind] = 'NoSchool' AND [StartsAt] IS NULL AND [EndsAt] IS NULL AND [IsUnplanned] = 0)" +
                    " OR ([Kind] = 'Event' AND ([EndsAt] IS NULL OR ([StartsAt] IS NOT NULL AND [EndsAt] > [StartsAt])) AND [IsUnplanned] = 0)");
                t.HasCheckConstraint("CK_CalendarDays_Words", "LEN([Title]) > 0 AND ([Note] IS NULL OR LEN([Note]) > 0)");
                t.HasCheckConstraint("CK_CalendarDays_CreatedByName", "LEN([CreatedByName]) > 0");
                t.HasCheckConstraint("CK_CalendarDays_Changed",
                    "([ChangedAtUtc] IS NULL AND [ChangedByName] IS NULL) OR ([ChangedAtUtc] IS NOT NULL AND [ChangedByName] IS NOT NULL AND LEN([ChangedByName]) > 0)");
                t.HasCheckConstraint("CK_CalendarDays_Removed",
                    "([RemovedAtUtc] IS NULL AND [RemovedByName] IS NULL) OR ([RemovedAtUtc] IS NOT NULL AND [RemovedByName] IS NOT NULL AND LEN([RemovedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Title).HasMaxLength(CalendarRules.MaxTitleLength);
            entity.Property(e => e.Note).HasMaxLength(CalendarRules.MaxNoteLength);
            entity.Property(e => e.CreatedByName).HasMaxLength(CalendarRules.MaxNameLength);
            entity.Property(e => e.ChangedByName).HasMaxLength(CalendarRules.MaxNameLength);
            entity.Property(e => e.RemovedByName).HasMaxLength(CalendarRules.MaxNameLength);
            // Two directors at once: only one of them changes it, takes it out or tells the families.
            entity.Property(e => e.ChangedAtUtc).IsConcurrencyToken();
            entity.Property(e => e.ToldAtUtc).IsConcurrencyToken();
            entity.Property(e => e.RemovedAtUtc).IsConcurrencyToken();
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // What a centre has from a day on.
            entity.HasIndex(e => new { e.CentreId, e.LastDay });
        });

        modelBuilder.Entity<CalendarDayRoom>(entity =>
        {
            entity.ToTable("CalendarDayRooms");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The day and the room must be the same centre's, and the centre the organisation's.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CalendarDay>()
                .WithMany(d => d.Rooms)
                .HasForeignKey(e => new { e.CentreId, e.CalendarDayId })
                .HasPrincipalKey(d => new { d.CentreId, d.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.CalendarDayId, e.RoomId }).IsUnique();
        });

        modelBuilder.Entity<LeavingPermission>(entity =>
        {
            // Append-only: what a parent says next is a new row, so the history is kept (Alberta plan, task 18).
            entity.ToTable("LeavingPermissions", t =>
            {
                t.HasTrigger("TR_LeavingPermissions_Stays");
                t.HasCheckConstraint("CK_LeavingPermissions_GivenBy", "LEN([GivenBy]) > 0");
                t.HasCheckConstraint("CK_LeavingPermissions_RecordedByName", "LEN([RecordedByName]) > 0");
                // A permission has its time, and one that has ended says nothing else.
                t.HasCheckConstraint("CK_LeavingPermissions_Shape",
                    "([IsGiven] = 1 AND [LeavesAt] IS NOT NULL AND ([How] IS NULL OR LEN([How]) > 0)) OR ([IsGiven] = 0 AND [LeavesAt] IS NULL AND [How] IS NULL)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.LeavesFor).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.How).HasMaxLength(LeavingPermission.MaxHowLength);
            entity.Property(e => e.GivenBy).HasMaxLength(LeavingPermission.MaxNameLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(LeavingPermission.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the child must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // What was said about a child at a centre, latest last.
            entity.HasIndex(e => new { e.CentreId, e.ChildId, e.RecordedAtUtc });
        });

        modelBuilder.Entity<Photo>(entity =>
        {
            entity.ToTable("Photos");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Caption).HasMaxLength(Photo.MaxCaptionLength);
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre, the room, the tablet and the staff member must be the photo's own.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ClassroomTablet>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.TabletId })
                .HasPrincipalKey(t => new { t.CentreId, t.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.RecordedByStaffMemberId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A centre's photos on a day, in the order they were taken.
            entity.HasIndex(e => new { e.CentreId, e.TakenAtUtc });
        });

        modelBuilder.Entity<PhotoTag>(entity =>
        {
            entity.ToTable("PhotoTags");
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            // The photo and the child must both belong to the tag's organisation.
            entity.HasOne(e => e.Photo)
                .WithMany(p => p.Tags)
                .HasForeignKey(e => new { e.OrganisationId, e.PhotoId })
                .HasPrincipalKey(p => new { p.OrganisationId, p.Id })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A child is in a photo once; a child's photos.
            entity.HasIndex(e => new { e.PhotoId, e.ChildId }).IsUnique();
            entity.HasIndex(e => e.ChildId);
        });

        modelBuilder.Entity<PhotoLike>(entity =>
        {
            entity.ToTable("PhotoLikes");
            entity.Property(e => e.Name).HasMaxLength(PhotoLike.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            // The photo and the child must both belong to the like's organisation.
            entity.HasOne(e => e.Photo)
                .WithMany(p => p.Likes)
                .HasForeignKey(e => new { e.OrganisationId, e.PhotoId })
                .HasPrincipalKey(p => new { p.OrganisationId, p.Id })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // One like per account, photo and child: a parent of two children in one photo likes it for each.
            entity.HasIndex(e => new { e.PhotoId, e.ChildId, e.UserId }).IsUnique();
        });

        modelBuilder.Entity<PhotoComment>(entity =>
        {
            entity.ToTable("PhotoComments", t => t.HasCheckConstraint("CK_PhotoComments_Text", "LEN([Text]) > 0"));
            entity.Property(e => e.Name).HasMaxLength(PhotoLike.MaxNameLength);
            entity.Property(e => e.Text).HasMaxLength(PhotoComment.MaxTextLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne(e => e.Photo)
                .WithMany(p => p.Comments)
                .HasForeignKey(e => new { e.OrganisationId, e.PhotoId })
                .HasPrincipalKey(p => new { p.OrganisationId, p.Id })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A photo's comments, in order.
            entity.HasIndex(e => new { e.PhotoId, e.CommentedAtUtc });
        });

        modelBuilder.Entity<MessageThread>(entity =>
        {
            entity.ToTable("MessageThreads");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the child must be the conversation's own organisation's.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // One conversation per child.
            entity.HasIndex(e => e.ChildId).IsUnique();
        });

        modelBuilder.Entity<Message>(entity =>
        {
            // Append-only: a message is never changed or deleted once sent.
            entity.ToTable("Messages", t =>
            {
                t.HasTrigger("TR_Messages_AppendOnly");
                t.HasCheckConstraint("CK_Messages_Text", "LEN([Text]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.SenderName).HasMaxLength(Message.MaxNameLength);
            entity.Property(e => e.Text).HasMaxLength(Message.MaxTextLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne(e => e.Thread)
                .WithMany(t => t.Messages)
                .HasForeignKey(e => new { e.OrganisationId, e.ThreadId })
                .HasPrincipalKey(t => new { t.OrganisationId, t.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A conversation's messages, in order.
            entity.HasIndex(e => new { e.ThreadId, e.SentAtUtc });
        });

        modelBuilder.Entity<Announcement>(entity =>
        {
            entity.ToTable("Announcements", t =>
            {
                t.HasCheckConstraint("CK_Announcements_Title", "LEN([Title]) > 0");
                t.HasCheckConstraint("CK_Announcements_Text", "LEN([Text]) > 0");
                // Sent or cancelled, never both.
                t.HasCheckConstraint("CK_Announcements_SentOrCancelled", "[SentAtUtc] IS NULL OR [CancelledAtUtc] IS NULL");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Title).HasMaxLength(Announcement.MaxTitleLength);
            entity.Property(e => e.Text).HasMaxLength(Announcement.MaxTextLength);
            entity.Property(e => e.TimeZoneId).HasMaxLength(64);
            entity.Property(e => e.CreatedByName).HasMaxLength(Announcement.MaxNameLength);
            entity.Property(e => e.CancelledByName).HasMaxLength(Announcement.MaxNameLength);
            entity.Property(e => e.SendAtLocal).HasColumnType("datetime2(0)");
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must be the announcement's own organisation's.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            // The room must be the announcement's centre's, as a child's room is the child's centre's.
            entity.HasOne<Room>()
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // The ones still to go, for the send.
            entity.HasIndex(e => new { e.SentAtUtc, e.CancelledAtUtc });
            entity.HasIndex(e => new { e.CentreId, e.CreatedAtUtc });
        });

        modelBuilder.Entity<AnnouncementRecipient>(entity =>
        {
            entity.ToTable("AnnouncementRecipients");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne(e => e.Announcement)
                .WithMany(a => a.Recipients)
                .HasForeignKey(e => new { e.OrganisationId, e.AnnouncementId })
                .HasPrincipalKey(a => new { a.OrganisationId, a.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A child's family is reached once per announcement.
            entity.HasIndex(e => new { e.AnnouncementId, e.ChildId }).IsUnique();
            entity.HasIndex(e => e.ChildId);
        });

        modelBuilder.Entity<PhotoEmailSend>(entity =>
        {
            entity.ToTable("PhotoEmailSends");
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // Each send follows one earlier send of the same child, or is the child's first: two
            // servers that both decide to send can't both record it. The filter EF Core adds to a
            // unique index on a nullable column is taken off, so the first send is unique too
            // (SQL Server counts NULLs as equal in a unique index).
            entity.HasIndex(e => new { e.ChildId, e.PreviousSendId }).IsUnique().HasFilter(null);
            entity.HasIndex(e => new { e.ChildId, e.SentAtUtc });
        });

        modelBuilder.Entity<Incident>(entity =>
        {
            entity.ToTable("Incidents", t =>
            {
                t.HasCheckConstraint("CK_Incidents_Location", "LEN([Location]) > 0");
                t.HasCheckConstraint("CK_Incidents_WhatHappened", "LEN([WhatHappened]) > 0");
                // An injury always says what first aid was given (IncidentRules).
                t.HasCheckConstraint("CK_Incidents_FirstAid", "[Injury] IS NULL OR [FirstAid] IS NOT NULL");
                // A signature has its time and the name typed, or neither. LEN of a null name is
                // unknown, which a check lets through, so the name is also checked for null.
                t.HasCheckConstraint("CK_Incidents_Signed", "([SignedAtUtc] IS NULL AND [SignedByName] IS NULL) OR ([SignedAtUtc] IS NOT NULL AND [SignedByName] IS NOT NULL AND LEN([SignedByName]) > 0)");
                // A signed report is never changed (task 2).
                t.HasTrigger("TR_Incidents_SignedStays");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Location).HasMaxLength(IncidentRules.MaxLocationLength);
            entity.Property(e => e.WhatHappened).HasMaxLength(IncidentRules.MaxTextLength);
            entity.Property(e => e.Injury).HasMaxLength(IncidentRules.MaxTextLength);
            entity.Property(e => e.FirstAid).HasMaxLength(IncidentRules.MaxTextLength);
            entity.Property(e => e.WhoWasTold).HasMaxLength(IncidentRules.MaxWhoWasToldLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(Incident.MaxNameLength);
            entity.Property(e => e.CorrectedByName).HasMaxLength(Incident.MaxNameLength);
            entity.Property(e => e.SignedByName).HasMaxLength(Incident.MaxNameLength);
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the child must be the report's own organisation's.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A child's reports, newest first, and a centre's day of them for the tablet.
            entity.HasIndex(e => new { e.ChildId, e.OccurredAtUtc });
            entity.HasIndex(e => new { e.CentreId, e.OccurredAtUtc });
        });

        modelBuilder.Entity<IncidentPdf>(entity =>
        {
            // Append-only: the signed PDF is never changed or deleted.
            entity.ToTable("IncidentPdfs", t =>
            {
                t.HasTrigger("TR_IncidentPdfs_AppendOnly");
                t.HasCheckConstraint("CK_IncidentPdfs_Content", "DATALENGTH([Content]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The report must be the PDF's own organisation's.
            entity.HasOne<Incident>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.IncidentId })
                .HasPrincipalKey(i => new { i.OrganisationId, i.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // One PDF per report.
            entity.HasIndex(e => e.IncidentId).IsUnique();
        });

        modelBuilder.Entity<MedicationAuthorization>(entity =>
        {
            entity.ToTable("MedicationAuthorizations", t =>
            {
                t.HasCheckConstraint("CK_MedicationAuthorizations_Medication", "LEN([Medication]) > 0");
                t.HasCheckConstraint("CK_MedicationAuthorizations_Amount", "LEN([Amount]) > 0");
                // At least one time of day (O. Reg. 137/15, s. 40(1)(d)), as "HH:mm" separated by commas.
                t.HasCheckConstraint("CK_MedicationAuthorizations_Times", "LEN([Times]) >= 5");
                t.HasCheckConstraint("CK_MedicationAuthorizations_Dates", "[EndsOn] >= [StartsOn]");
                t.HasCheckConstraint("CK_MedicationAuthorizations_Signed", "LEN([AuthorizedByName]) > 0");
                // An end has its time and who ended it, or neither.
                t.HasCheckConstraint("CK_MedicationAuthorizations_Ended", "([EndedAtUtc] IS NULL AND [EndedByName] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedByName] IS NOT NULL AND LEN([EndedByName]) > 0)");
                // Never changed or deleted: it can only be ended, once.
                t.HasTrigger("TR_MedicationAuthorizations_Kept");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Medication).HasMaxLength(MedicationRules.MaxMedicationLength);
            entity.Property(e => e.Amount).HasMaxLength(MedicationRules.MaxAmountLength);
            entity.Property(e => e.Times).HasMaxLength(6 * MedicationRules.MaxTimes);
            entity.Property(e => e.Instructions).HasMaxLength(MedicationRules.MaxInstructionsLength);
            entity.Property(e => e.AuthorizedByName).HasMaxLength(MedicationAuthorization.MaxNameLength);
            entity.Property(e => e.AuthorizedByRelationship).HasMaxLength(MedicationAuthorization.MaxNameLength);
            entity.Property(e => e.EndedByName).HasMaxLength(MedicationAuthorization.MaxNameLength);
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the child must be the authorization's own organisation's.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A child's authorizations, latest first.
            entity.HasIndex(e => new { e.ChildId, e.StartsOn });
        });

        modelBuilder.Entity<MedicationDose>(entity =>
        {
            // Append-only: a dose given is never changed or deleted.
            entity.ToTable("MedicationDoses", t =>
            {
                t.HasTrigger("TR_MedicationDoses_AppendOnly");
                t.HasCheckConstraint("CK_MedicationDoses_RecordedBy", "LEN([RecordedByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Note).HasMaxLength(MedicationDoseRules.MaxNoteLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(MedicationDose.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre, the child and the authorization must be the dose's own organisation's.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Child>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<MedicationAuthorization>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.AuthorizationId })
                .HasPrincipalKey(m => new { m.OrganisationId, m.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // An authorization's doses, and a centre's day of them for the tablet.
            entity.HasIndex(e => new { e.AuthorizationId, e.GivenAtUtc });
            entity.HasIndex(e => new { e.CentreId, e.GivenAtUtc });
        });

        modelBuilder.Entity<MenuItem>(entity =>
        {
            entity.ToTable("MenuItems", t => t.HasCheckConstraint("CK_MenuItems_Food", "LEN([Food]) > 0"));
            entity.Property(e => e.Meal).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Food).HasMaxLength(MenuItem.MaxFoodLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the item's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // One lunch a day at a centre; also how a day's menu is read.
            entity.HasIndex(e => new { e.CentreId, e.Date, e.Meal }).IsUnique();
        });

        modelBuilder.Entity<MenuPublication>(entity =>
        {
            entity.ToTable("MenuPublications", t =>
            {
                t.HasCheckConstraint("CK_MenuPublications_Month", "DAY([Month]) = 1");
                t.HasTrigger("TR_MenuPublications_Stays");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.PublishedByName).HasMaxLength(MenuPublication.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A month is published once at a centre.
            entity.HasIndex(e => new { e.CentreId, e.Month }).IsUnique();
        });

        modelBuilder.Entity<ParentConcern>(entity =>
        {
            // Append-only: what comes of a concern is an entry of its own.
            entity.ToTable("ParentConcerns", t =>
            {
                t.HasTrigger("TR_ParentConcerns_Stays");
                t.HasCheckConstraint("CK_ParentConcerns_Words", "LEN([RaisedByName]) > 0 AND LEN([Text]) > 0");
                // By a parent who is on file, on their own page; or some other way, and written down by the office.
                t.HasCheckConstraint("CK_ParentConcerns_RecordedBy",
                    "([Way] = 'InAlaga' AND [ContactId] IS NOT NULL AND [RecordedByName] IS NULL AND [RecordedByUserId] IS NULL)" +
                    " OR ([Way] <> 'InAlaga' AND [RecordedByName] IS NOT NULL AND LEN([RecordedByName]) > 0)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Way).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.RaisedByName).HasMaxLength(ParentConcernRules.MaxNameLength);
            entity.Property(e => e.Text).HasMaxLength(ParentConcernRules.MaxTextLength);
            entity.Property(e => e.RecordedByName).HasMaxLength(ParentConcernRules.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre and the child must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Child)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // Lets an entry point at "this concern in this organisation".
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasIndex(e => new { e.CentreId, e.RaisedAtUtc });
            entity.HasIndex(e => e.ContactId);
        });

        modelBuilder.Entity<ParentConcernEntry>(entity =>
        {
            entity.ToTable("ParentConcernEntries", t =>
            {
                t.HasTrigger("TR_ParentConcernEntries_Stays");
                // Each kind carries what it needs and nothing it doesn't.
                t.HasCheckConstraint("CK_ParentConcernEntries_Shape",
                    "([Kind] IN ('Step', 'Reply') AND [Text] IS NOT NULL AND LEN([Text]) > 0 AND [Way] IS NULL)" +
                    " OR ([Kind] = 'Answer' AND [Text] IS NOT NULL AND LEN([Text]) > 0 AND [Way] IS NOT NULL)" +
                    " OR ([Kind] = 'Closed' AND ([Text] IS NULL OR LEN([Text]) > 0) AND [Way] IS NULL)" +
                    " OR ([Kind] IN ('Reopened', 'TakenBack') AND [Text] IS NULL AND [Way] IS NULL)");
                t.HasCheckConstraint("CK_ParentConcernEntries_ByName", "LEN([ByName]) > 0");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Way).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Text).HasMaxLength(ParentConcernRules.MaxTextLength);
            entity.Property(e => e.ByName).HasMaxLength(ParentConcernRules.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ParentConcern>()
                .WithMany(c => c.Entries)
                .HasForeignKey(e => new { e.OrganisationId, e.ConcernId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.ConcernId, e.RecordedAtUtc });
        });

        modelBuilder.Entity<AllergyListPosting>(entity =>
        {
            entity.ToTable("AllergyListPostings", t =>
            {
                t.HasCheckConstraint("CK_AllergyListPostings_Children", "[Children] >= 0");
                t.HasTrigger("TR_AllergyListPostings_Stays");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.PostedByName).HasMaxLength(AllergyListPosting.MaxNameLength);
            entity.Property(e => e.Fingerprint).HasMaxLength(AllergyListPosting.FingerprintLength).IsFixedLength().IsUnicode(false);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the row's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // The last time a centre put its list up.
            entity.HasIndex(e => new { e.CentreId, e.PostedAtUtc });
        });

        modelBuilder.Entity<CentreDocument>(entity =>
        {
            entity.ToTable("CentreDocuments", t =>
            {
                t.HasCheckConstraint("CK_CentreDocuments_Version", "[Version] > 0");
                t.HasCheckConstraint("CK_CentreDocuments_Content", "DATALENGTH([Content]) > 0 AND DATALENGTH([Sha256]) = 32");
                t.HasTrigger("TR_CentreDocuments_Stays");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Title).HasMaxLength(CentreDocument.MaxTitleLength);
            entity.Property(e => e.Note).HasMaxLength(CentreDocument.MaxNoteLength);
            entity.Property(e => e.FileName).HasMaxLength(CentreDocument.MaxFileNameLength);
            entity.Property(e => e.Sha256).HasMaxLength(32);
            entity.Property(e => e.PublishedByName).HasMaxLength(200);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must belong to the document's organisation.
            entity.HasOne<Centre>()
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // Versions count up per kind at a centre; two publishing at once can't take the same number.
            entity.HasIndex(e => new { e.CentreId, e.Kind, e.Version }).IsUnique();
            // Lets signatures point at "this document in this organisation".
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
        });

        modelBuilder.Entity<DocumentAcknowledgement>(entity =>
        {
            entity.ToTable("DocumentAcknowledgements", t =>
            {
                t.HasCheckConstraint("CK_DocumentAcknowledgements_Name", "LEN([SignedByName]) > 0");
                t.HasTrigger("TR_DocumentAcknowledgements_Stays");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.SignedByName).HasMaxLength(DocumentAcknowledgement.MaxNameLength);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The document must be the signature's own organisation's.
            entity.HasOne(e => e.Document)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.DocumentId })
                .HasPrincipalKey(d => new { d.OrganisationId, d.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AlagaUser>()
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // One signature per account for each version.
            entity.HasIndex(e => new { e.DocumentId, e.UserId }).IsUnique();
        });

        modelBuilder.Entity<RulePack>(entity =>
        {
            entity.ToTable("RulePacks", t =>
            {
                t.HasCheckConstraint("CK_RulePacks_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                t.HasCheckConstraint("CK_RulePacks_TwoAdults", "[TwoAdultsFromChildren] > 1 AND ([TwoAdultsFromInfants] IS NULL OR [TwoAdultsFromInfants] > 1)");
                // A family age group rule is all there or not there at all. Each value is tested
                // IS NOT NULL as well: in SQL a comparison with NULL is unknown, and a CHECK
                // constraint lets unknown through.
                t.HasCheckConstraint(
                    "CK_RulePacks_Family",
                    "([FamilyMaxChildren] IS NULL AND [FamilyMaxUnder24Months] IS NULL AND [FamilyOneStaffMaxChildren] IS NULL" +
                    " AND [FamilyOneStaffMaxUnder24Months] IS NULL AND [FamilyThreeStaffAboveChildren] IS NULL AND [FamilyThreeStaffUnderMonths] IS NULL)" +
                    " OR ([FamilyMaxChildren] IS NOT NULL AND [FamilyMaxUnder24Months] IS NOT NULL AND [FamilyOneStaffMaxChildren] IS NOT NULL" +
                    " AND [FamilyOneStaffMaxUnder24Months] IS NOT NULL AND [FamilyThreeStaffAboveChildren] IS NOT NULL AND [FamilyThreeStaffUnderMonths] IS NOT NULL" +
                    " AND [FamilyMaxChildren] > 0 AND [FamilyMaxUnder24Months] > 0 AND [FamilyOneStaffMaxChildren] > 0" +
                    " AND [FamilyOneStaffMaxUnder24Months] > 0 AND [FamilyThreeStaffAboveChildren] > 0 AND [FamilyThreeStaffUnderMonths] > 0)");
                // The half day starts where the full day ends, or the two are the same number (no half day).
                t.HasCheckConstraint("CK_RulePacks_Supervisor", "[SupervisorAllDayBelow] > 0 AND [SupervisorHalfDayBelow] >= [SupervisorAllDayBelow]");
                // All three or none, like the family age group's.
                t.HasCheckConstraint(
                    "CK_RulePacks_InfantsApart",
                    "([InfantsApartFrom] IS NULL AND [InfantsApartStartsAt] IS NULL AND [InfantsApartEndsAt] IS NULL)" +
                    " OR ([InfantsApartFrom] IS NOT NULL AND [InfantsApartStartsAt] IS NOT NULL AND [InfantsApartEndsAt] IS NOT NULL" +
                    " AND [InfantsApartFrom] > 0 AND [InfantsApartEndsAt] > [InfantsApartStartsAt])");
            });
            entity.Property(e => e.Province).HasMaxLength(2).IsFixedLength();
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.Source).HasMaxLength(500);
            entity.Property(e => e.ReducedRatios).HasConversion<string>().HasMaxLength(40);
            entity.HasIndex(e => new { e.Province, e.EffectiveFrom }).IsUnique();
            entity.HasData(OntarioRules.Pack2015, AlbertaRules.Pack2021);
        });

        modelBuilder.Entity<RatioRule>(entity =>
        {
            entity.ToTable("RatioRules", t =>
            {
                t.HasCheckConstraint("CK_RatioRules_Ratio", "[Staff] > 0 AND [Children] > 0");
                t.HasCheckConstraint("CK_RatioRules_MaxGroupSize", "[MaxGroupSize] IS NULL OR [MaxGroupSize] > 0");
                t.HasCheckConstraint("CK_RatioRules_Ages", "[MaxAgeMonths] > [MinAgeMonths]");
                // A reduced ratio is both numbers or neither, and lets each staff member take more
                // children, not fewer. IS NOT NULL for the same reason as CK_RulePacks_Family.
                t.HasCheckConstraint(
                    "CK_RatioRules_Reduced",
                    "([ReducedStaff] IS NULL AND [ReducedChildren] IS NULL)" +
                    " OR ([ReducedStaff] IS NOT NULL AND [ReducedChildren] IS NOT NULL AND [ReducedStaff] > 0 AND [ReducedChildren] > 0 AND [ReducedChildren] * [Staff] >= [Children] * [ReducedStaff])");
                t.HasCheckConstraint("CK_RatioRules_MixedAge", "[MixedAgePercent] IS NULL OR [MixedAgePercent] BETWEEN 1 AND 100");
                // The hours of the qualified share are both there, in order, or neither is.
                t.HasCheckConstraint(
                    "CK_RatioRules_QualifiedHours",
                    "([QualifiedStartsAt] IS NULL AND [QualifiedEndsAt] IS NULL)" +
                    " OR ([QualifiedStartsAt] IS NOT NULL AND [QualifiedEndsAt] IS NOT NULL AND [QualifiedStartsAt] < [QualifiedEndsAt])");
            });
            entity.Property(e => e.AgeGroup).HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.MixedAges).HasConversion<string>().HasMaxLength(40);
            entity.Ignore(e => e.RatioText);
            entity.HasOne(e => e.RulePack)
                .WithMany(p => p.RatioRules)
                .HasForeignKey(e => e.RulePackId)
                .OnDelete(DeleteBehavior.Cascade);

            // One rule per age group in a pack.
            entity.HasIndex(e => new { e.RulePackId, e.AgeGroup }).IsUnique();
            entity.HasData(OntarioRules.Ratios2015);
            entity.HasData(AlbertaRules.Ratios2021);
        });

        modelBuilder.Entity<Inquiry>(entity =>
        {
            entity.ToTable("Inquiries", t =>
            {
                t.HasCheckConstraint("CK_Inquiries_ChildName", "LEN([ChildFirstName]) > 0 AND LEN([ChildLastName]) > 0");
                t.HasCheckConstraint("CK_Inquiries_Parent", "LEN([ParentName]) > 0 AND LEN([ParentEmail]) > 0");
                // At least one weekday, and nothing but weekdays.
                t.HasCheckConstraint("CK_Inquiries_Days", "[Days] > 0 AND [Days] <= 31");
                // Milestone 2.5, task 2: a child taken off the waitlist has a reason and who did it.
                t.HasCheckConstraint("CK_Inquiries_Closed",
                    "([ClosedAtUtc] IS NULL AND [ClosedReason] IS NULL AND [ClosedByName] IS NULL)"
                    + " OR ([ClosedAtUtc] IS NOT NULL AND LEN([ClosedReason]) > 0 AND [ClosedByName] IS NOT NULL)");
                t.HasCheckConstraint("CK_Inquiries_Priority", "[Priority] IN ('None', 'Sibling', 'StaffChild', 'Other')");
                t.HasCheckConstraint("CK_Inquiries_Program", "[Program] IN ('DayCare', 'OutOfSchoolCare', 'PreschoolCare')");
                t.HasCheckConstraint("CK_Inquiries_Language", "[Language] IN ('en', 'fr')");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.ChildFirstName).HasMaxLength(Inquiry.MaxNameLength);
            entity.Property(e => e.ChildLastName).HasMaxLength(Inquiry.MaxNameLength);
            entity.Property(e => e.ParentName).HasMaxLength(Inquiry.MaxParentNameLength);
            entity.Property(e => e.ParentEmail).HasMaxLength(Inquiry.MaxEmailLength);
            entity.Property(e => e.ParentPhone).HasMaxLength(Inquiry.MaxPhoneLength);
            entity.Property(e => e.Language).HasMaxLength(2);
            entity.Property(e => e.Notes).HasMaxLength(Inquiry.MaxNotesLength);
            entity.Property(e => e.Priority).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Program).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.ClosedReason).HasMaxLength(Inquiry.MaxReasonLength);
            entity.Property(e => e.ClosedByName).HasMaxLength(200);
            entity.Property(e => e.PositionLinkHash).HasMaxLength(32);
            entity.HasIndex(e => e.PositionLinkHash).IsUnique().HasFilter("[PositionLinkHash] IS NOT NULL");
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must be the inquiry's own organisation's.
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(e => new { e.CentreId, e.ReceivedAtUtc });

            // Lets an offer point at "this inquiry at this centre" (Milestone 2.5, task 3).
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
        });

        modelBuilder.Entity<PlaceOffer>(entity =>
        {
            entity.ToTable("PlaceOffers", t =>
            {
                t.HasCheckConstraint("CK_PlaceOffers_Days", "[Days] > 0 AND [Days] <= 31");
                t.HasCheckConstraint("CK_PlaceOffers_AnswerBy", "[AnswerBy] <= [StartDate]");
                t.HasCheckConstraint("CK_PlaceOffers_Answer",
                    "([Answer] IS NULL AND [AnsweredAtUtc] IS NULL) OR ([Answer] IN ('Accepted', 'Declined', 'DeclinedAndLeft') AND [AnsweredAtUtc] IS NOT NULL)");
                t.HasCheckConstraint("CK_PlaceOffers_Withdrawn",
                    "([WithdrawnAtUtc] IS NULL AND [WithdrawnByName] IS NULL) OR ([WithdrawnAtUtc] IS NOT NULL AND [WithdrawnByName] IS NOT NULL AND [Answer] IS NULL)");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.OfferedByName).HasMaxLength(PlaceOffer.MaxNameLength);
            entity.Property(e => e.WithdrawnByName).HasMaxLength(PlaceOffer.MaxNameLength);
            entity.Property(e => e.AnswerLinkHash).HasMaxLength(32);
            entity.Property(e => e.Answer).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(e => e.AnswerLinkHash).IsUnique();
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must be the offer's own organisation's, and the inquiry and room that centre's.
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Inquiry)
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.InquiryId })
                .HasPrincipalKey(i => new { i.CentreId, i.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Room)
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.RoomId })
                .HasPrincipalKey(r => new { r.CentreId, r.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // The child started from the offer (task 5) must be the offer's own organisation's.
            entity.HasOne(e => e.Child)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.ChildId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.ChildId).IsUnique().HasFilter("[ChildId] IS NOT NULL");
            // A save that sets the child checks no one set it first, so two servers can't both start the child.
            entity.Property(e => e.ChildId).IsConcurrencyToken();

            // Lets the enrollment forms point at "this offer at this centre" (task 4).
            entity.HasAlternateKey(e => new { e.CentreId, e.Id });
        });

        modelBuilder.Entity<EnrollmentForm>(entity =>
        {
            entity.ToTable("EnrollmentForms", t =>
            {
                t.HasCheckConstraint("CK_EnrollmentForms_Child", "LEN([ChildFirstName]) > 0 AND LEN([ChildLastName]) > 0");
                t.HasCheckConstraint("CK_EnrollmentForms_Signed",
                    "([SignedAtUtc] IS NULL AND [SignedByName] IS NULL AND [SignedPdf] IS NULL)"
                    + " OR ([SignedAtUtc] IS NOT NULL AND LEN([SignedByName]) > 0 AND [SignedPdf] IS NOT NULL)");
                t.HasTrigger("TR_EnrollmentForms_SignedStays");
            });
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.ChildFirstName).HasMaxLength(EnrollmentForm.MaxNameLength);
            entity.Property(e => e.ChildLastName).HasMaxLength(EnrollmentForm.MaxNameLength);
            entity.Property(e => e.ChildPreferredName).HasMaxLength(EnrollmentForm.MaxNameLength);
            entity.Property(e => e.Allergies).HasMaxLength(EnrollmentForm.MaxHealthLength);
            entity.Property(e => e.MedicalNeeds).HasMaxLength(EnrollmentForm.MaxHealthLength);
            entity.Property(e => e.DietaryNeeds).HasMaxLength(EnrollmentForm.MaxHealthLength);
            entity.Property(e => e.HealthNotes).HasMaxLength(EnrollmentForm.MaxHealthNotesLength);
            entity.Property(e => e.SignedByName).HasMaxLength(EnrollmentForm.MaxSignerLength);
            entity.HasIndex(e => e.PlaceOfferId).IsUnique();
            entity.HasIndex(e => e.UserId);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            entity.HasOne<Organisation>()
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);
            // The centre must be the forms' own organisation's, and the offer that centre's.
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.PlaceOffer)
                .WithMany()
                .HasForeignKey(e => new { e.CentreId, e.PlaceOfferId })
                .HasPrincipalKey(o => new { o.CentreId, o.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AlagaUser>()
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditEntry>(entity =>
        {
            // The trigger makes the log append-only. Declaring it stops EF Core using OUTPUT on insert, which SQL Server refuses on a table with triggers.
            entity.ToTable("AuditLog", t => t.HasTrigger("TR_AuditLog_AppendOnly"));
            entity.Property(e => e.Id).UseIdentityColumn();
            entity.Property(e => e.ActorName).HasMaxLength(200);
            entity.Property(e => e.Action).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.EntityType).HasMaxLength(100);
            entity.Property(e => e.EntityId).HasMaxLength(200);
            entity.HasQueryFilter(TenantFilter, e => IsSystemScope || e.OrganisationId == ScopeOrganisationId);

            // No foreign keys: the log outlives the rows and accounts it mentions.
            entity.HasIndex(e => new { e.OrganisationId, e.OccurredAtUtc });
            entity.HasIndex(e => new { e.EntityType, e.EntityId });
        });
    }
}
