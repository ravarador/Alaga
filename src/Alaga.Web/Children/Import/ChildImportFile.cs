using System.Globalization;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Children.Import;

/// <summary>A guardian or emergency contact as one row of the spreadsheet gives them.</summary>
public sealed record ImportedContact(
    string FullName, string Relationship, string? Phone, string? Email,
    bool IsGuardian, bool IsEmergencyContact, PickupPermission Pickup)
{
    /// <summary>
    /// Who this is, for finding the same person on a sibling's row: their email if they have one,
    /// otherwise their name and phone digits.
    /// </summary>
    public string Key => Email is not null
        ? "email:" + Email.ToUpperInvariant()
        : "name:" + FullName.ToUpperInvariant() + "|" + new string((Phone ?? "").Where(char.IsDigit).ToArray());
}

public sealed record ImportedAlert(HealthAlertKind Kind, string Name, bool IsSevere);

/// <summary>One child's row, read and checked on its own. <see cref="Problems"/> empty means it can be imported.</summary>
public sealed record ImportedRow(
    int Line,
    string FirstName, string LastName, string? PreferredName,
    DateOnly? DateOfBirth, DateOnly? StartDate, string? RoomName,
    IReadOnlyList<ImportedContact> Contacts, IReadOnlyList<ImportedAlert> Alerts,
    IReadOnlyList<string> Problems)
{
    public string DisplayName => $"{(PreferredName ?? FirstName)} {LastName}".Trim();
}

/// <summary>The file as read: its rows, or why it can't be read at all, and the columns it ignored.</summary>
public sealed record ImportedFile(IReadOnlyList<ImportedRow> Rows, string? Error, IReadOnlyList<string> IgnoredColumns);

/// <summary>
/// The children spreadsheet (Milestone 1.1, task 3): one row per child, with up to two guardians,
/// one emergency contact and their health alerts. Its columns are <see cref="Columns"/>; the
/// template a director downloads is built from the same list, so the two can't drift apart.
/// </summary>
public static class ChildImportFile
{
    public const int MaxRows = 2000;

    public const int MaxBytes = 2 * 1024 * 1024;

    public const string FirstName = "First name";
    public const string LastName = "Last name";
    public const string GoesBy = "Goes by";
    public const string DateOfBirth = "Date of birth";
    public const string Room = "Room";
    public const string FirstDay = "First day";
    public const string Allergies = "Allergies";
    public const string SevereAllergies = "Severe allergies";
    public const string MedicalConditions = "Medical conditions";
    public const string DietaryNeeds = "Dietary needs";
    public const string EmergencyName = "Emergency contact name";
    public const string EmergencyRelationship = "Emergency contact relationship";
    public const string EmergencyPhone = "Emergency contact phone";

    public static string GuardianName(int n) => $"Guardian {n} name";
    public static string GuardianRelationship(int n) => $"Guardian {n} relationship";
    public static string GuardianPhone(int n) => $"Guardian {n} phone";
    public static string GuardianEmail(int n) => $"Guardian {n} email";

    public static readonly IReadOnlyList<string> Required = [FirstName, LastName, DateOfBirth];

    public static readonly IReadOnlyList<string> Columns =
    [
        FirstName, LastName, GoesBy, DateOfBirth, Room, FirstDay,
        GuardianName(1), GuardianRelationship(1), GuardianPhone(1), GuardianEmail(1),
        GuardianName(2), GuardianRelationship(2), GuardianPhone(2), GuardianEmail(2),
        EmergencyName, EmergencyRelationship, EmergencyPhone,
        Allergies, SevereAllergies, MedicalConditions, DietaryNeeds,
    ];

    /// <summary>Dates as words or year first. Numbers with slashes are refused: 03/04/2025 is March 4 or April 3.</summary>
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d",
        "MMMM d, yyyy", "MMMM d yyyy", "MMM d, yyyy", "MMM d yyyy", "MMM. d, yyyy",
        "d MMMM yyyy", "d MMM yyyy", "d-MMM-yyyy", "d-MMM-yy", "dd-MMM-yyyy",
    ];

    /// <summary>The template: the column headings, then one example row.</summary>
    public static string Template()
    {
        string[] example =
        [
            "Maya", "Santos", "", "2025-02-04", "Busy Bees", "2026-06-01",
            "Ana Santos", "Mother", "416-555-0101", "ana@example.com",
            "", "", "", "",
            "Rosa Santos", "Grandmother", "647-555-0102",
            "Eggs", "Peanuts", "Asthma", "No pork",
        ];
        return string.Join(",", Columns.Select(Quote)) + "\r\n" + string.Join(",", example.Select(Quote)) + "\r\n";
    }

    /// <param name="today">The day at the centre.</param>
    /// <param name="province">The centre's, for the oldest a child may be.</param>
    public static ImportedFile Read(byte[] bytes, DateOnly today, string province)
    {
        if (bytes.Length == 0)
        {
            return Failed(Words.Of("The file is empty."));
        }
        if (bytes.Length > MaxBytes)
        {
            return Failed(Words.Of("The file is larger than {0} MB. Split it into smaller files.", MaxBytes / 1024 / 1024));
        }
        if (bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04)
        {
            // An .xlsx file is a zip archive, which starts with "PK".
            return Failed(Words.Of("This looks like an Excel workbook. In Excel, choose File, Save As, \"CSV UTF-8\", and choose that file."));
        }

        var lines = CsvFile.Read(CsvFile.Decode(bytes));
        if (lines.Count == 0)
        {
            return Failed(Words.Of("The file is empty."));
        }

        var header = lines[0].Cells.Select(c => c.Trim()).ToList();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var ignored = new List<string>();
        for (var i = 0; i < header.Count; i++)
        {
            var name = header[i];
            if (name.Length == 0)
            {
                continue;
            }
            var known = Columns.FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            if (known is null || index.ContainsKey(known))
            {
                ignored.Add(name);
            }
            else
            {
                index[known] = i;
            }
        }

        var missing = Required.Where(c => !index.ContainsKey(c)).ToList();
        if (missing.Count > 0)
        {
            return Failed(
                Words.Of("The first line must hold the column headings. Missing: {0}. Download the template to see them.", string.Join(", ", missing.Select(m => $"\"{m}\""))),
                ignored);
        }

        var rows = lines.Skip(1).ToList();
        if (rows.Count == 0)
        {
            return Failed(Words.Of("The file has headings but no children."), ignored);
        }
        if (rows.Count > MaxRows)
        {
            return Failed(Words.Of("The file has {0} children. Import at most {1} at a time.", rows.Count, MaxRows), ignored);
        }

        return new ImportedFile(rows.Select(r => ReadRow(r, index, today, province)).ToList(), null, ignored);
    }

    private static ImportedRow ReadRow(CsvRow row, Dictionary<string, int> index, DateOnly today, string province)
    {
        var problems = new List<string>();
        string Cell(string column) =>
            index.TryGetValue(column, out var i) && i < row.Cells.Count ? row.Cells[i].Trim() : "";
        string? Optional(string column) => Cell(column) is { Length: > 0 } value ? value : null;

        var firstName = Name(Cell(FirstName), Words.Of("the first name"), Child.MaxNameLength, problems);
        var lastName = Name(Cell(LastName), Words.Of("the last name"), Child.MaxNameLength, problems);
        var preferred = Optional(GoesBy);
        if (preferred is { Length: > Child.MaxNameLength })
        {
            problems.Add(Words.Of("\"Goes by\" is too long. Keep it under {0} characters.", Child.MaxNameLength));
        }

        var dateOfBirth = ReadDate(Cell(DateOfBirth), DateOfBirth, required: true, problems);
        if (dateOfBirth is { } dob)
        {
            try
            {
                ChildRules.CheckDateOfBirth(dob, today, province);
            }
            catch (ChildrenRefusedException refused)
            {
                problems.Add(refused.Message);
            }
        }
        var startDate = ReadDate(Cell(FirstDay), FirstDay, required: false, problems);
        if (startDate is { } start && dateOfBirth is { } born && start < born)
        {
            problems.Add(Words.Of("The first day can't be before the date of birth."));
        }

        var contacts = new List<ImportedContact>();
        for (var n = 1; n <= 2; n++)
        {
            AddContact(contacts, problems, Words.Of("Guardian {0}", n),
                Cell(GuardianName(n)), Cell(GuardianRelationship(n)), Cell(GuardianPhone(n)), Cell(GuardianEmail(n)),
                isGuardian: true, defaultRelationship: "Guardian");
        }
        AddContact(contacts, problems, Words.Of("The emergency contact"),
            Cell(EmergencyName), Cell(EmergencyRelationship), Cell(EmergencyPhone), "",
            isGuardian: false, defaultRelationship: "Emergency contact");
        if (contacts.Select(c => c.Key).Distinct().Count() < contacts.Count)
        {
            problems.Add(Words.Of("The same person is listed twice for this child."));
        }

        var alerts = new List<ImportedAlert>();
        // Severe first, so an allergy listed in both columns is kept as severe.
        AddAlerts(alerts, problems, Cell(SevereAllergies), HealthAlertKind.Allergy, isSevere: true);
        AddAlerts(alerts, problems, Cell(Allergies), HealthAlertKind.Allergy, isSevere: false);
        AddAlerts(alerts, problems, Cell(MedicalConditions), HealthAlertKind.MedicalCondition, isSevere: false);
        AddAlerts(alerts, problems, Cell(DietaryNeeds), HealthAlertKind.DietaryNeed, isSevere: false);

        return new ImportedRow(
            row.Line, firstName, lastName, preferred, dateOfBirth, startDate, Optional(Room),
            contacts, alerts, problems);
    }

    private static string Name(string value, string what, int maxLength, List<string> problems)
    {
        if (value.Length == 0)
        {
            problems.Add(Words.Of("Enter {0}.", what));
        }
        else if (value.Length > maxLength)
        {
            problems.Add(Words.Of("{0} is too long. Keep it under {1} characters.", char.ToUpperInvariant(what[0]) + what[1..], maxLength));
        }
        return value;
    }

    public static DateOnly? ReadDate(string value, string column, bool required, List<string> problems)
    {
        if (value.Length == 0)
        {
            if (required)
            {
                problems.Add(Words.Of("Enter the {0}.", column.ToLowerInvariant()));
            }
            return null;
        }
        // Excel writes a date-and-time cell as "2025-02-04 00:00:00"; the time means nothing here.
        var datePart = value.EndsWith(" 00:00:00", StringComparison.Ordinal) ? value[..^9] : value;
        if (DateOnly.TryParseExact(datePart, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date))
        {
            return date;
        }
        problems.Add(Words.Of("\"{0}\" in {1} isn't a date we can read. Write it as year-month-day, for example 2025-02-04.", value, column));
        return null;
    }

    private static void AddContact(
        List<ImportedContact> contacts, List<string> problems, string who,
        string name, string relationship, string phone, string email, bool isGuardian, string defaultRelationship)
    {
        if (name.Length == 0)
        {
            if (relationship.Length > 0 || phone.Length > 0 || email.Length > 0)
            {
                problems.Add(Words.Of("{0} has details but no name.", who));
            }
            return;
        }
        if (name.Length > Contact.MaxNameLength)
        {
            problems.Add(Words.Of("{0}'s name is too long.", who));
        }
        if (relationship.Length > ChildContact.MaxRelationshipLength)
        {
            problems.Add(Words.Of("{0}'s relationship is too long.", who));
        }
        if (phone.Length > Contact.MaxPhoneLength)
        {
            problems.Add(Words.Of("{0}'s phone number is too long.", who));
        }
        if (email.Length > 0 && (email.Length > Contact.MaxEmailLength || !System.Net.Mail.MailAddress.TryCreate(email, out _)))
        {
            problems.Add(Words.Of("{0}'s email \"{1}\" doesn't look like an email address.", who, email));
        }

        contacts.Add(new ImportedContact(
            name,
            relationship.Length > 0 ? relationship : defaultRelationship,
            phone.Length > 0 ? phone : null,
            email.Length > 0 ? email : null,
            isGuardian,
            IsEmergencyContact: !isGuardian,
            // Guardians may pick up. An emergency contact isn't on the pickup list until a
            // director says so on the child's page: staff ask a guardian first.
            isGuardian ? PickupPermission.MayPickUp : PickupPermission.NotOnPickupList));
    }

    private static void AddAlerts(List<ImportedAlert> alerts, List<string> problems, string cell, HealthAlertKind kind, bool isSevere)
    {
        foreach (var name in cell.Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (name.Length > HealthAlert.MaxNameLength)
            {
                problems.Add(Words.Of("The health alert \"{0}…\" is too long.", name[..40]));
                continue;
            }
            if (alerts.Any(a => a.Kind == kind && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            alerts.Add(new ImportedAlert(kind, name, isSevere));
        }
    }

    private static ImportedFile Failed(string error, IReadOnlyList<string>? ignored = null) => new([], error, ignored ?? []);

    private static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r', ';']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
