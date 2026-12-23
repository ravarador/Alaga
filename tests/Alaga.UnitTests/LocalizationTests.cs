using System.Globalization;
using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Alaga.Ratios.Localization;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.4, task 1: the app's words in French. Every English text the code asks for has a
/// French entry, the compiled resources are found the way the pages find them, and the language
/// choice is read and kept as intended.
/// </summary>
public class LocalizationTests
{
    private static readonly string SourceFolder = FindSourceFolder();

    private static readonly Dictionary<string, string> French = XDocument
        .Load(Path.Combine(SourceFolder, "Alaga.Ratios", "Resources", "Localization", "Strings.fr.resx"))
        .Root!.Elements("data")
        .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);

    // L["..."] in pages and Words.Of("...") in code, with C#'s \" and \\ escapes.
    private static readonly Regex KeyPattern = new(@"(?:\bL\[|Words\.Of\()\s*""((?:[^""\\]|\\.)*)""", RegexOptions.Compiled);

    [Fact]
    public void Every_text_the_code_translates_has_a_French_entry()
    {
        var used = UsedKeys();
        Assert.NotEmpty(used);
        var missing = used.Where(k => !French.ContainsKey(k.Key)).Select(k => $"{k.Key} ({k.File})").ToList();
        Assert.True(missing.Count == 0, "No French for:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void Texts_chosen_at_run_time_have_French_entries()
    {
        // Keys the scan above can't see, because the page passes a value rather than the text.
        var keys = AppAreas.All.Select(a => a.Label)
            .Concat(AppAreas.All.Select(a => a.ParentLabel).OfType<string>())
            .Concat([
                PasswordResetLinks.LifespanText,
                PasswordResetLinks.ExpiredMessage,
                InvitationLinks.ExpiredMessage,
                SignInRules.LockedOutMessage,
                Alaga.Web.Family.FamilyEmailSettingsService.NotAGuardian,
                Alaga.Web.Enrollment.EnrollmentFormService.NotYours,
                Alaga.Web.Documents.DocumentService.NotYours,
                Alaga.Web.Incidents.IncidentService.CantSee,
                Alaga.Web.Messages.MessageService.CantSee,
                InvitationTokenProviderOptions.LifespanText,
                Alaga.Web.SignUp.SignUpService.LinkLifespanText,
                // Milestone 4.4, task 5: the tablet's messages, kept as constants the tests compare.
                Alaga.Shared.Classroom.OfflineUnlock.WrongPin,
                Alaga.Shared.Classroom.OfflineUnlock.ChooseYourName,
                Alaga.Shared.Classroom.OfflineUnlock.Expired,
                Alaga.Shared.Classroom.AppTablet.NothingKept,
                Alaga.Shared.Classroom.AppTablet.OfflineNotice,
                Alaga.Shared.Classroom.AppTablet.Locked,
                Alaga.Shared.Classroom.TabletSetup.NoConnection,
                Alaga.Shared.Classroom.TabletSetup.AddressNeeded,
                Alaga.Shared.Classroom.TabletSetup.NotAlaga,
                Alaga.Shared.Classroom.AppDevice.NotRegistered,
                Alaga.Shared.Classroom.ApiClassroomStore.UnknownTablet,
                // Gaps in the plan, task 2: why a family's word wasn't stored.
                Alaga.Web.Attendance.AttendanceNoticeService.NotFound,
                Alaga.Web.Attendance.AttendanceNoticeService.CantTell,
                Alaga.Web.Attendance.AttendanceNoticeService.CantRecord,
                Alaga.Web.Attendance.AttendanceNoticeService.OnlyManagersName,
                Alaga.Web.Attendance.AttendanceNoticeService.OnlyManagersTakeBack,
                Alaga.Web.Attendance.AttendanceNoticeService.CallTheCentre,
                Alaga.Web.Attendance.AttendanceNoticeService.IdUsed,
                Alaga.Web.Attendance.DoorService.CodeIsOver,
                // Gaps in the plan, task 5: why an outing wasn't planned, changed or answered.
                Alaga.Web.Outings.OutingService.NotFound,
                Alaga.Web.Outings.OutingService.NotAllowed,
                Alaga.Web.Outings.OutingService.HasEnded,
                Alaga.Web.Outings.OutingService.HasLeft,
                Alaga.Web.Outings.OutingService.ChangedMeanwhile,
                Alaga.Web.IndividualPlans.IndividualPlanService.NotFound,
                Alaga.Web.IndividualPlans.IndividualPlanService.NotAllowed,
                Alaga.Web.IndividualPlans.IndividualPlanService.ChangedMeanwhile,
                // Gaps in the plan, task 7: why a day wasn't put in the calendar, changed or taken out.
                Alaga.Web.CentreCalendars.CalendarService.NotAllowed,
                Alaga.Web.CentreCalendars.CalendarService.NotFound,
                Alaga.Web.CentreCalendars.CalendarService.ChangedMeanwhile,
                Alaga.Web.App.AppEndpoints.UnknownTablet,
                Alaga.Web.App.AppEndpoints.WrongPassword,
                Alaga.Web.Schedule.TimeOffService.Locked,
                Alaga.Web.Schedule.TimeOffService.RequestNotFound,
                Alaga.Web.Schedule.TimeOffService.AlreadyDecided,
                Alaga.Web.Schedule.TimeClockService.Locked,
                // Task 5c: the staff and schedule screens' messages, kept as constants the tests compare.
                Alaga.Web.Staff.StaffCredentialService.NotFound,
                Alaga.Web.Schedule.ScheduleService.CentreNotFound,
                Alaga.Web.Schedule.ScheduleService.ShiftNotFound,
                Alaga.Web.Schedule.ScheduleService.ShiftPassed,
                Alaga.Web.Schedule.TimesheetService.StaffNotFound,
                Alaga.Web.Schedule.TimesheetService.PunchNotFound,
                Alaga.Web.Schedule.TimesheetService.AlreadyVoided,
                Alaga.Web.Planner.PlannerService.RoomNotFound,
                Alaga.Web.Planner.PlannerService.ActivityNotFound,
                Alaga.Web.Planner.PlannerService.AlreadyDone,
                // Task 5c: the safety screens' messages.
                Alaga.Web.Safety.RollCallService.NotFound,
                Alaga.Web.Safety.RollCallService.AlreadyEnded,
                Alaga.Web.Safety.HazardService.NotFound,
                Alaga.Web.Safety.HazardService.AlreadyTold,
                Alaga.Web.Safety.HazardService.AlreadyRemoved,
                Alaga.Web.Safety.SeriousOccurrenceService.NotFound,
                Alaga.Web.Safety.SeriousOccurrenceService.AlreadyRecorded,
                Alaga.Web.Safety.SeriousOccurrenceService.NoticeFirst,
                Alaga.Web.Safety.DrillService.CentreNotFound,
                // Task 5c: the enrollment screens' messages.
                Alaga.Web.Enrollment.OfferService.NotAllowed,
                Alaga.Web.Enrollment.OfferService.NotOpen,
                Alaga.Web.Enrollment.WaitlistService.NotAllowed,
                Alaga.Web.Enrollment.WaitlistService.NotFound,
                Alaga.Web.Enrollment.WaitlistService.AcceptedPlace,
                Alaga.Web.Enrollment.InquiryService.TooMany,
                Alaga.Web.Enrollment.EnrollmentFormService.SignedAlready,
                // Task 5c: the people and organisation screens' messages.
                Alaga.Web.Identity.InvitationTokenProviderOptions.LifespanText,
                new Alaga.Web.Email.EmailNotConfiguredException().Message,
                Alaga.Web.Email.SmtpEmailSender.NotSent,
                // Task 5c: the documents, menu, announcement, daily report and observation screens' messages.
                Alaga.Web.Documents.DocumentService.NotAllowed,
                Alaga.Web.Menus.MenuMonths.NotAllowed,
                Alaga.Web.Menus.MenuService.NotAllowed,
                Alaga.Web.Announcements.AnnouncementService.NotAllowed,
                Alaga.Web.Reports.ReportSendService.NotAllowed,
                Alaga.Web.Observations.ObservationService.NotFound,
                Alaga.Web.Observations.ObservationService.AlreadyUsed,
                // Milestone 4.5, task 1: the support console's messages.
                Alaga.Web.Support.SupportRules.NotStaff,
                Alaga.Web.Support.SupportRules.ChooseCentre,
                Alaga.Web.Support.SupportRules.CentreNotFound,
                Alaga.Web.Support.SupportRules.ReasonTooShort,
                Alaga.Web.Support.SupportRules.ReasonTooLong,
                Alaga.Web.Support.SupportRules.SessionLengthText,
                // Alberta plan, task 11: the monthly claim's messages.
                Alaga.Web.Claims.ClaimService.CentreNotFound,
                Alaga.Web.Claims.ClaimService.PersonNotFound,
                Alaga.Web.Claims.ClaimService.EntryNotFound,
                // Alberta plan, tasks 12 to 15: the messages about prices, children's fees, charges, invoices and payments.
                Alaga.Web.Billing.BillingAccess.CentreNotFound,
                Alaga.Web.Billing.FeeService.FeeNotFound,
                Alaga.Web.Billing.ChildBillingService.ChildNotFound,
                Alaga.Web.Billing.ChildBillingService.EntryNotFound,
                Alaga.Web.Billing.ChargeService.ChargeNotFound,
                Alaga.Web.Billing.InvoiceService.InvoiceNotFound,
                Alaga.Web.Billing.PaymentService.PaymentNotFound,
            ])
            .Concat(Alaga.Data.Rules.OpeningHours.TimeZones.Select(z => z.Name))
            // Task 5c: the audit log's words chosen by value.
            .Concat(Alaga.Web.Auditing.AuditWords.TextsChosenAtRunTime)
            // Milestone 4.4, task 4: kept in English in the database, translated as shown.
            .Concat(Alaga.Web.Safety.SeriousOccurrenceRules.Categories.SelectMany(Alaga.Web.Safety.SeriousOccurrenceRules.Subcategories))
            .Concat(Enumerable.Range(2026, 10).SelectMany(year => Alaga.Web.Safety.OntarioBusinessDays.Holidays(year).Values).Distinct())
            .Concat(Enumerable.Range(2026, 10).SelectMany(year => Alaga.Web.Safety.AlbertaWorkingDays.Holidays(year).Values).Distinct())
            // Gaps in the plan, task 7: the holidays a director can put in the calendar, kept in English and shown in the reader's language.
            .Concat(Enumerable.Range(2026, 10)
                .SelectMany(year => new[] { Alaga.Data.Entities.Provinces.Ontario, Alaga.Data.Entities.Provinces.Alberta }.SelectMany(p => Alaga.Web.CentreCalendars.HolidayList.Of(p, year)))
                .Select(h => h.Name).Distinct());
        var missing = keys.Where(k => !French.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, "No French for:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void Every_constant_the_code_translates_has_a_French_entry()
    {
        // Words.Of(NotFound): the text is a constant of the same file or, after its class's name, of another.
        var files = SourceFiles().Select(f => (Name: Path.GetRelativePath(SourceFolder, f), Text: File.ReadAllText(f))).ToList();
        var constants = files.ToDictionary(f => f.Name, f => ConstantPattern.Matches(f.Text)
            .DistinctBy(m => m.Groups[1].Value).ToDictionary(m => m.Groups[1].Value, m => Unescaped(m.Groups[2].Value)));
        var byClass = files.SelectMany(f => ClassPattern.Matches(f.Text).Select(m => (Class: m.Groups[1].Value, f.Name))).ToLookup(c => c.Class, c => c.Name);
        var translated = (from file in files
                          from Match use in ConstantUsePattern.Matches(file.Text)
                          let owner = use.Groups[1].Value
                          from place in owner.Length == 0 ? [file.Name] : byClass[owner]
                          where constants[place].ContainsKey(use.Groups[2].Value)
                          select (Text: constants[place][use.Groups[2].Value], file.Name)).Distinct().ToList();
        Assert.True(translated.Count > 50, $"Only {translated.Count} found: does the scan still read the code?");
        var missing = translated.Where(t => !French.ContainsKey(t.Text)).Select(t => $"{t.Text} ({t.Name})").ToList();
        Assert.True(missing.Count == 0, "No French for:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void What_a_screen_answers_is_never_in_English_only()
    {
        // A sentence that a service returns, or a page shows, without Words.Of or L[...] stays English on a French page.
        string[] englishOnPurpose =
        [
            // Signing up isn't open yet, and its pages are in English, like the website.
            Path.Combine("Alaga.Web", "SignUp"), Path.Combine("Alaga.Web", "Components", "SignUp"),
            // What the made-up centres' staff and parents wrote.
            Path.Combine("Alaga.Data", "Demo"),
            // For whoever runs the server: its settings, its state and the demo clock.
            Path.Combine("Alaga.Web", "Email", "SmtpEmailSender.cs"), Path.Combine("Alaga.Web", "Demo"), "DemoClockPage.razor", "StatusPage.razor",
        ];
        // Only a fault in the app itself sends these.
        string[] neverShown = ["The event has no id.", "{input.Kind} events need {Needs(child, staff, room, undoes)}."];
        // A section of a regulation, or only words that were translated before.
        static bool HasWordsOfItsOwn(string text) =>
            !text.StartsWith("O. Reg. 137/15", StringComparison.Ordinal) && Regex.Matches(Regex.Replace(text, @"\{[^{}]*\}", ""), "[A-Za-z']{2,}").Count > 1;
        var english = new List<string>();
        foreach (var file in SourceFiles().Where(f => !englishOnPurpose.Any(p => f.Contains(p, StringComparison.Ordinal))))
        {
            english.AddRange(CodeLines(file)
                .SelectMany(line => BareSentencePattern.Matches(line))
                .Select(m => m.Groups[1].Value)
                .Where(text => !neverShown.Contains(text) && HasWordsOfItsOwn(text))
                .Select(text => $"{Path.GetRelativePath(SourceFolder, file)}: {text}"));
        }
        Assert.True(english.Count == 0, "Put these through Words.Of:\n" + string.Join("\n", english));
    }

    [Fact]
    public void No_page_holds_a_word_in_English_only()
    {
        // <span>No photos</span>, or title="No photos": written straight into a page, without L[...], it stays English on a French page.
        string[] englishOnPurpose =
        [
            // As in the test above: signing up, and what whoever runs the server reads.
            "Alaga.Web.SignUp", "Alaga.Web.Components.SignUp", "Alaga.Web.Demo", "DemoClock", "StatusPage", "Alaga.Web.Components.Pages.Error",
        ];
        // An address, and what a door code looks like.
        string[] notWords = ["https://", "K7QM-4TZD"];
        var texts = new[] { typeof(AppAreas).Assembly, typeof(Alaga.Shared.DisplayTime).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(WrittenInPages)
            .ToList();
        Assert.True(texts.Count > 1000, $"Only {texts.Count} found: does the scan still read the pages?");
        var english = texts
            .Where(t => !englishOnPurpose.Any(p => t.Page.Contains(p, StringComparison.Ordinal)) && !notWords.Contains(t.Text))
            .Where(t => Regex.IsMatch(t.Text.Replace(Alaga.Shared.Product.Name, "", StringComparison.Ordinal), "[A-Za-z]{2,}"))
            .Select(t => $"{t.Page}: {t.Text}")
            .Distinct().ToList();
        Assert.True(english.Count == 0, "Put these through L[...]:\n" + string.Join("\n", english));
    }

    [Fact]
    public void Every_section_of_Ontarios_regulation_named_as_a_source_has_a_French_entry()
    {
        // "O. Reg. 137/15, s. 8(1)" on its own: kept in English with the rule, and translated where it is shown.
        var sources = SourceFiles().SelectMany(CodeLines).SelectMany(line => SourcePattern.Matches(line)).Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(sources.Count > 10, $"Only {sources.Count} found: does the scan still read the code?");
        Assert.Empty(sources.Where(s => !French.ContainsKey(s)));
    }

    private static readonly Regex ConstantPattern = new(@"const string (\w+)\s*=\s*""((?:[^""\\]|\\.)*)"";", RegexOptions.Compiled);

    private static readonly Regex ClassPattern = new(@"\bclass (\w+)", RegexOptions.Compiled);

    // Words.Of(NotFound), L[Service.NotFound], L[Alaga.Web.Some.Service.NotFound].
    private static readonly Regex ConstantUsePattern = new(@"(?:\bL\[|Words\.Of\()(?:\w+\.)*?(?:(\w+)\.)?([A-Z]\w*)\s*[,)\]]", RegexOptions.Compiled);

    // return "Choose a day."; return [$"Keep it to {n} characters."]; Refuse("…"); problems.Add("…"); error = "…"; x ? "…" : "…"
    private static readonly Regex BareSentencePattern = new(
        @"(?:\breturn|=>|\?|:|Refuse\(|\bAdd\(|(?<!const string \w+ )=)\s*[(\[]*\$?""((?:[A-Z]|\{)(?:[^""\\]|\\.)* (?:[^""\\]|\\.)*[.?])""", RegexOptions.Compiled);

    private static readonly Regex SourcePattern = new(@"(?<!Words\.Of\()(?<!L\[)""(O\. Reg\. 137/15, (?:s\.|Schedule)[^""{]{0,70})""", RegexOptions.Compiled);

    [Fact]
    public void A_key_with_a_context_goes_through_Words()
    {
        // A context ("[yes or no] No") is taken off by Words.Of; a page's L[...] would show it in
        // English. Found in task 5c: the Staff table read "[yes or no] No".
        var throughL = new List<string>();
        foreach (var file in new[] { "Alaga.Web", "Alaga.Shared", "Alaga.Ratios" }
                     .SelectMany(project => Directory.EnumerateFiles(Path.Combine(SourceFolder, project), "*.razor", SearchOption.AllDirectories)))
        {
            throughL.AddRange(ContextThroughL.Matches(File.ReadAllText(file)).Select(m => $"{Path.GetRelativePath(SourceFolder, file)}: {m.Value}"));
        }
        Assert.True(throughL.Count == 0, "Use Words.Of for:\n" + string.Join("\n", throughL));
    }

    [Fact]
    public void No_key_holds_a_line_break()
    {
        // A key written with "\n" in the code is read here with the two characters, so its French
        // entry would never match the line break the app looks up: join sentences instead.
        Assert.Empty(UsedKeys().Where(k => k.Key.Contains("\\n", StringComparison.Ordinal)).Select(k => $"{k.File}: {k.Key}"));
    }

    private static readonly Regex ContextThroughL = new(@"\bL\[\s*""\[[^""]*""", RegexOptions.Compiled);

    [Fact]
    public void Every_French_entry_is_what_the_app_reads()
    {
        // .NET's resources treat keys that differ only in capitals as one, and drop the second
        // when compiling: "none" was read in English while "None" was in French. Such a pair
        // needs a context ("[amount eaten] none").
        var sameButCapitals = French.Keys.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => string.Join(" / ", g)).ToList();
        Assert.True(sameButCapitals.Count == 0, "Keys that differ only in capitals:\n" + string.Join("\n", sameButCapitals));
        foreach (var (english, french) in French)
        {
            Assert.Equal(french, Languages.In(Languages.French, () => Words.Of(english)));
        }
    }

    [Fact]
    public void A_keys_context_is_left_out_in_English()
    {
        Assert.Equal("none", Languages.In(Languages.English, () => Words.Of("[amount eaten] none")));
        Assert.Equal("rien", Languages.In(Languages.French, () => Words.Of("[amount eaten] none")));
        Assert.Equal("Aucune", Languages.In(Languages.French, () => Words.Of("None")));
        Assert.Equal("[not a context]", Words.WithoutContext("[not a context]"));
        Assert.Equal("you", Words.WithoutContext("[liked by] you"));
    }

    [Fact]
    public void French_keeps_a_time_and_a_colon_on_the_line_of_their_word()
    {
        // The spaces in "8 h 30", "Nom :", "« oui »" and "10 %" are no-break spaces (U+00A0): on a phone a line broke inside them.
        var plain = new Regex(@" :|« | »| %|[\d}] h\b");
        var breaks = French.Where(f => plain.IsMatch(f.Value)).Select(f => f.Value).Concat(Dates.FrenchPatterns.Values.Where(p => p.Contains("H ", StringComparison.Ordinal))).ToList();
        Assert.True(breaks.Count == 0, "Use a no-break space in:\n" + string.Join("\n", breaks));
    }

    [Fact]
    public void French_keeps_each_placeholder_of_the_English()
    {
        var placeholder = new Regex(@"\{\d+\}");
        foreach (var (english, french) in French)
        {
            Assert.False(string.IsNullOrWhiteSpace(french), $"Empty French for: {english}");
            Assert.Equal(
                placeholder.Matches(english).Select(m => m.Value).Order(),
                placeholder.Matches(french).Select(m => m.Value).Order());
        }
    }

    [Fact]
    public void Words_are_French_only_while_French_is_chosen()
    {
        Assert.Equal("Se connecter", Languages.In(Languages.French, () => Words.Of("Sign in")));
        Assert.Equal("Sign in", Languages.In(Languages.English, () => Words.Of("Sign in")));
        Assert.Equal("Bienvenue sur Alaga", Languages.In(Languages.French, () => Words.Of("Welcome to {0}", "Alaga")));
        // A text with no French entry stays in English rather than failing.
        Assert.Equal("Not translated yet", Languages.In(Languages.French, () => Words.Of("Not translated yet")));
    }

    [Fact]
    public void Pages_find_the_same_resources_through_the_string_localizer()
    {
        // As AddLocalization(o => o.ResourcesPath = "Resources") sets it up in Program.cs.
        var factory = new ResourceManagerStringLocalizerFactory(
            Options.Create(new LocalizationOptions { ResourcesPath = "Resources" }), NullLoggerFactory.Instance);
        var localizer = new StringLocalizer<Strings>(factory);

        var french = Languages.In(Languages.French, () => localizer["Sign out"]);
        Assert.Equal("Se déconnecter", french.Value);
        Assert.False(french.ResourceNotFound);
        Assert.Equal("Clés d'accès", Languages.In("fr", () => localizer["Passkeys"].Value));
        Assert.Equal("Sign out", Languages.In(Languages.English, () => localizer["Sign out"].Value));
    }

    [Fact]
    public void Form_check_messages_follow_the_language()
    {
        Assert.Equal("Entrez votre courriel.", Languages.In("fr", () => CheckWords.EnterEmail));
        Assert.Equal("Enter your email.", Languages.In("en", () => CheckWords.EnterEmail));
        foreach (var property in typeof(CheckWords).GetProperties())
        {
            var english = Languages.In("en", () => (string)property.GetValue(null)!);
            Assert.True(French.ContainsKey(english), $"No French for the {property.Name} check: {english}");
        }
    }

    [Fact]
    public void Password_rule_messages_are_Identitys_own_in_English_and_translated_in_French()
    {
        var plain = new IdentityErrorDescriber();
        var localized = new LocalizedIdentityErrors();
        var pairs = new (Func<IdentityErrorDescriber, IdentityError> Error, string Name)[]
        {
            (d => d.PasswordTooShort(6), "too short"),
            (d => d.PasswordRequiresUniqueChars(1), "unique"),
            (d => d.PasswordRequiresNonAlphanumeric(), "non alphanumeric"),
            (d => d.PasswordRequiresDigit(), "digit"),
            (d => d.PasswordRequiresLower(), "lower"),
            (d => d.PasswordRequiresUpper(), "upper"),
            (d => d.PasswordMismatch(), "mismatch"),
        };
        foreach (var (error, name) in pairs)
        {
            var english = Languages.In("en", () => error(plain));
            Assert.Equal(english.Description, Languages.In("en", () => error(localized)).Description);
            var french = Languages.In("fr", () => error(localized));
            Assert.Equal(english.Code, french.Code);
            Assert.NotEqual(english.Description, french.Description);
            Assert.True(French.ContainsKey(english.Description), $"No French for Identity's {name} message");
        }
    }

    [Fact]
    public void Every_date_pattern_the_code_formats_has_a_French_order()
    {
        var pattern = new Regex(@"Dates\.Format\([^;]*?""((?:[^""\\]|\\.)*)""\)");
        var used = new[] { "Alaga.Web", "Alaga.Shared", "Alaga.Ratios" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(SourceFolder, project), "*.*", SearchOption.AllDirectories))
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .SelectMany(f => pattern.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();
        Assert.NotEmpty(used);
        var missing = used.Where(p => !Dates.FrenchPatterns.ContainsKey(p)).ToList();
        Assert.True(missing.Count == 0, "No French order for: " + string.Join(", ", missing));
    }

    [Fact]
    public void No_page_writes_a_date_in_English_only()
    {
        string[] onPurpose =
        [
            // Has the French way beside it.
            "Languages.cs",
            // The payroll file, which reads the same whatever the reader's language.
            "Timesheets.cs",
            // Kept in the waitlist's record, as every text that is stored.
            "Offers.cs",
            Path.Combine("Alaga.Data", "Demo"), Path.Combine("Alaga.Web", "Demo"),
        ];
        // birthday.ToString("MMMM d, yyyy") and $"{birthday:MMMM d}": Dates.Format writes it in the reader's language.
        var pattern = new Regex(@"\.ToString\(\s*""[^""]*(?:MMM|ddd|h:mm)[^""]*""|\{[^{}""]+:[^{}""]*(?:MMM|ddd|h:mm)[^{}""]*\}");
        var english = SourceFiles().Where(f => !onPurpose.Any(p => f.Contains(p, StringComparison.Ordinal)))
            .SelectMany(f => CodeLines(f).SelectMany(line => pattern.Matches(line)).Select(m => $"{Path.GetRelativePath(SourceFolder, f)}: {m.Value}"))
            .ToList();
        Assert.True(english.Count == 0, "Use Dates.Format for:\n" + string.Join("\n", english));
    }

    [Fact]
    public void Dates_are_written_the_French_way_in_French_and_as_before_in_English()
    {
        var day = new DateOnly(2026, 12, 6);
        var at = new DateTimeOffset(2026, 12, 6, 14, 5, 0, TimeSpan.FromHours(-5));
        Assert.Equal("December 6, 2026", Languages.In("en", () => Dates.Format(day, "MMMM d, yyyy")));
        Assert.Equal("6 décembre 2026", Languages.In("fr", () => Dates.Format(day, "MMMM d, yyyy")));
        Assert.Equal("1er décembre 2026", Languages.In("fr", () => Dates.Format(new DateOnly(2026, 12, 1), "MMMM d, yyyy")));
        Assert.Equal("mardi 1er décembre, 14 h 05", Languages.In("fr", () => Dates.Format(new DateTimeOffset(2026, 12, 1, 14, 5, 0, TimeSpan.Zero), "dddd, MMMM d, h:mm tt")));
        Assert.Equal("décembre 2026", Languages.In("fr", () => Dates.Format(new DateOnly(2026, 12, 1), "MMMM yyyy")));
        Assert.Equal("Sunday, December 6, 2:05 PM", Languages.In("en", () => Dates.Format(at, "dddd, MMMM d, h:mm tt")));
        Assert.Equal("dimanche 6 décembre, 14 h 05", Languages.In("fr", () => Dates.Format(at, "dddd, MMMM d, h:mm tt")));
        Assert.Equal("6 décembre 2026 à 14 h 05 HNE", Languages.In("fr", () => Alaga.Shared.DisplayTime.Format(at.ToUniversalTime(), Alaga.Shared.DisplayTime.DefaultTimeZone)));
        Assert.Equal("December 6, 2026 at 2:05 PM EST", Languages.In("en", () => Alaga.Shared.DisplayTime.Format(at.ToUniversalTime(), Alaga.Shared.DisplayTime.DefaultTimeZone)));
    }

    [Fact]
    public void A_daily_report_reads_in_French()
    {
        var zone = Alaga.Shared.DisplayTime.DefaultTimeZone;
        var start = new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);
        var meal = new Alaga.Ratios.ReportEntryRecord(Guid.NewGuid(), Guid.NewGuid(), Alaga.Ratios.ReportEntryKind.Meal, start, start)
        {
            Meal = Alaga.Ratios.MealKind.Lunch, Text = "pâtes", Eaten = Alaga.Ratios.AmountEaten.Most,
        };
        var nap = new Alaga.Ratios.ReportEntryRecord(Guid.NewGuid(), Guid.NewGuid(), Alaga.Ratios.ReportEntryKind.Nap, start, start)
        {
            StartedAtUtc = start, EndedAtUtc = start.AddMinutes(90),
        };
        Assert.Equal("Lunch: pâtes. Ate most.", Languages.In("en", () => Alaga.Shared.Reports.ReportWords.Describe(meal, zone)));
        Assert.Equal("Dîner : pâtes. A mangé presque tout.", Languages.In("fr", () => Alaga.Shared.Reports.ReportWords.Describe(meal, zone)));
        Assert.Equal("Sieste de 13 h 00 à 14 h 30 (1 h 30 min).", Languages.In("fr", () => Alaga.Shared.Reports.ReportWords.Describe(nap, zone)));
    }

    [Fact]
    public void Ages_and_medication_dates_read_in_French()
    {
        Assert.Equal("3 years 2 months", Languages.In("en", () => Alaga.Web.Children.ChildRules.AgeText(new DateOnly(2023, 10, 1), new DateOnly(2026, 12, 6))));
        Assert.Equal("3 ans et 2 mois", Languages.In("fr", () => Alaga.Web.Children.ChildRules.AgeText(new DateOnly(2023, 10, 1), new DateOnly(2026, 12, 6))));
        Assert.Equal("18 mois", Languages.In("fr", () => Alaga.Web.Children.ChildRules.AgeText(new DateOnly(2025, 6, 1), new DateOnly(2026, 12, 6))));
        Assert.Equal("December 7 to 14, 2026", Languages.In("en", () => Alaga.Ratios.MedicationRules.DatesText(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 14))));
        Assert.Equal("du 7 décembre au 14 décembre 2026", Languages.In("fr", () => Alaga.Ratios.MedicationRules.DatesText(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 14))));
        Assert.Equal("9 h 00 et 13 h 30", Languages.In("fr", () => Alaga.Ratios.MedicationRules.TimesText([new TimeOnly(9, 0), new TimeOnly(13, 30)])));
        Assert.Equal("9:00 AM and 1:30 PM", Languages.In("en", () => Alaga.Ratios.MedicationRules.TimesText([new TimeOnly(9, 0), new TimeOnly(13, 30)])));
    }

    [Theory]
    [InlineData("fr", "fr")]
    [InlineData("FR", "fr")]
    [InlineData(" fr ", "fr")]
    [InlineData("fr-CA", "fr")]
    [InlineData("fr-FR", "fr")]
    [InlineData("fresh", "en")]
    [InlineData("en-CA", "en")]
    [InlineData("en", "en")]
    [InlineData(null, "en")]
    [InlineData("", "en")]
    [InlineData("es", "en")]
    public void Only_French_or_English_is_kept(string? asked, string kept) => Assert.Equal(kept, Languages.Normalize(asked));

    // Milestone 4.4, task 5: the tablet app has no cookie; it says its language in a header.
    [Theory]
    [InlineData("fr", null, "fr-CA")]
    [InlineData("fr-CA", null, "fr-CA")]
    [InlineData("en", null, "en")]
    [InlineData(null, null, null)]
    [InlineData("fr", "en", "en")]
    public async Task The_tablet_apps_language_header_chooses_the_words_after_the_cookie(string? header, string? cookie, string? chosen)
    {
        Assert.Equal(Alaga.Shared.Classroom.ApiClassroomStore.LanguageHeader, Languages.LanguageHeader);
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        if (header is not null)
        {
            context.Request.Headers[Languages.LanguageHeader] = header;
        }
        if (cookie is not null)
        {
            context.Request.Headers.Cookie = Languages.CookieName + "=" + Uri.EscapeDataString(
                Microsoft.AspNetCore.Localization.CookieRequestCultureProvider.MakeCookieValue(new(Languages.CultureOf(cookie))));
        }
        var provider = Assert.Single(Languages.Options().RequestCultureProviders);
        var result = await provider.DetermineProviderCultureResult(context);
        Assert.Equal(chosen, result?.UICultures.Single().Value);
    }

    [Fact]
    public void The_switch_offers_the_other_language_in_its_own_words()
    {
        Assert.Equal((Languages.French, "Français"), Languages.In("en", () => Languages.Other));
        Assert.Equal((Languages.English, "English"), Languages.In("fr", () => Languages.Other));
        Assert.Equal("fr", Languages.In("fr", () => Languages.Current));
        Assert.Equal("fr-CA", Languages.CultureOf("fr").Name);
    }

    [Fact]
    public void Short_dates_follow_the_language()
    {
        var date = new DateTimeOffset(2026, 12, 6, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal("Dec 6, 2026", Languages.In("en", () => Languages.ShortDate(date)));
        Assert.Equal("6 déc. 2026", Languages.In("fr", () => Languages.ShortDate(date)));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(null, "fr", "fr-CA")]
    [InlineData(null, "en", "en")]
    [InlineData("fr", null, "fr-CA")]
    [InlineData("en", "fr", "en")]
    [InlineData("fr", "en", "fr-CA")]
    public async Task The_account_choice_comes_before_the_device_choice(string? account, string? device, string? expected)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        if (account is not null)
        {
            context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(AlagaClaims.Language, account)], "test"));
        }
        if (device is not null)
        {
            // The cookie exactly as the language endpoint writes it.
            var value = Microsoft.AspNetCore.Localization.CookieRequestCultureProvider.MakeCookieValue(
                new Microsoft.AspNetCore.Localization.RequestCulture(Languages.CultureOf(device)));
            context.Request.Headers.Cookie = $"{Languages.CookieName}={Uri.EscapeDataString(value)}";
        }

        var provider = Assert.Single(Languages.Options().RequestCultureProviders);
        var result = await provider.DetermineProviderCultureResult(context);

        Assert.Equal(expected, result?.UICultures.Single().Value);
    }

    [Fact]
    public void The_language_claim_is_read_only_for_a_signed_in_person()
    {
        var claim = new System.Security.Claims.Claim(AlagaClaims.Language, "fr");
        var signedIn = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([claim], "test"));
        var anonymous = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([claim]));
        Assert.Equal("fr", AlagaClaims.LanguageOf(signedIn));
        Assert.Null(AlagaClaims.LanguageOf(anonymous));
    }

    private static List<(string Key, string File)> UsedKeys()
    {
        var keys = new List<(string, string)>();
        foreach (var file in SourceFiles())
        {
            foreach (var line in CodeLines(file))
            {
                foreach (Match match in KeyPattern.Matches(line))
                {
                    keys.Add((Unescaped(match.Groups[1].Value), Path.GetRelativePath(SourceFolder, file)));
                }
            }
        }
        return keys;
    }

    private static readonly Dictionary<short, OpCode> OpCodeOf = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    // The attributes whose text is read or heard.
    private static readonly string[] ReadAttributes = ["aria-label", "title", "placeholder", "alt"];

    /// <summary>
    /// The texts written straight into a page's markup. Razor compiles them to calls with the text itself:
    /// AddContent(3, "No photos"), AddMarkupContent(4, "&lt;h2&gt;Photos&lt;/h2&gt;"), AddAttribute(5, "title", "No photos").
    /// </summary>
    private static IEnumerable<(string Page, string Text)> WrittenInPages(Type type)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(all))
        {
            var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
            // The text in the step before, and an attribute's text that no call has translated yet.
            string? last = null, inAttribute = null;
            for (var i = 0; i < il.Length;)
            {
                var code = OpCodeOf[il[i] == 0xFE ? (short)(0xFE00 | il[i + 1]) : il[i]];
                i += code.Size;
                var text = code.OperandType == OperandType.InlineString ? method.Module.ResolveString(BitConverter.ToInt32(il, i)) : null;
                if (text is not null && ReadAttributes.Contains(last))
                {
                    inAttribute = text;
                }
                else if (code.OperandType == OperandType.InlineMethod && (last ?? inAttribute) is not null)
                {
                    var called = method.Module.ResolveMethod(BitConverter.ToInt32(il, i), type.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : null)!;
                    if (last is not null && called.Name is "AddContent" or "AddMarkupContent")
                    {
                        yield return (type.FullName!, WebUtility.HtmlDecode(Regex.Replace(last, "<[^>]*>", " ")).Trim());
                    }
                    else if (inAttribute is not null && called.Name is "AddAttribute")
                    {
                        yield return (type.FullName!, inAttribute.Trim());
                    }
                    if (called.Name is "AddAttribute" || called.DeclaringType == typeof(Words) || called.Name is "get_Item")
                    {
                        inAttribute = null;
                    }
                }
                last = text;
                i += code.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, i)),
                    _ => 4,
                };
            }
        }
    }

    /// <summary>A string as the code has it, without C#'s \" and \\ escapes.</summary>
    private static string Unescaped(string literal) =>
        literal.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);

    /// <summary>A file's lines without the comments.</summary>
    private static IEnumerable<string> CodeLines(string file) =>
        File.ReadLines(file).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal));

    /// <summary>The code and pages of the projects whose words are translated.</summary>
    private static IEnumerable<string> SourceFiles() => new[] { "Alaga.Web", "Alaga.Shared", "Alaga.Ratios", "Alaga.Data" }
        .SelectMany(project => Directory.EnumerateFiles(Path.Combine(SourceFolder, project), "*.*", SearchOption.AllDirectories))
        .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string FindSourceFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Alaga.slnx")))
            {
                return Path.Combine(dir.FullName, "src");
            }
        }

        throw new DirectoryNotFoundException("Couldn't find the repository root (Alaga.slnx) above " + AppContext.BaseDirectory);
    }
}
