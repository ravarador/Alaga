using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Data.Entities;

namespace Alaga.Web.Billing;

/// <summary>Someone a child's invoice can go to: one of the contacts on their record.</summary>
/// <param name="MayNotPickUp">Marked "must never be given the child", for example under a court order.</param>
/// <param name="Language">The language they chose on their account, if they have one.</param>
public sealed record PayerRow(
    Guid ContactId, string Name, string? Email, bool HasAccount, bool IsGuardian, bool MayNotPickUp, DateTimeOffset AddedAtUtc, string? Language = null)
{
    /// <summary>"Ana Santos", or "Ravi Patel (may not pick up)" for somebody who must not be given the child.</summary>
    public string Label => MayNotPickUp ? Words.Of("{0} (may not pick up)", Name) : Name;
}

/// <summary>How a child is billed from a month, as recorded.</summary>
public sealed record BillingRow(
    Guid Id, DateOnly StartsOn, Guid? PayerContactId, Guid? FeeId, decimal? OwnAmount, bool NoInvoice, string? Reason, DateOnly? LastDay,
    DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>An optional service a family chose, charged each month.</summary>
public sealed record ServiceRow(
    Guid Id, Guid FeeId, DateOnly FirstMonth, DateOnly? LastMonth, string AgreedByName, DateOnly AgreedOn, DateTimeOffset RecordedAtUtc, string RecordedByName)
{
    public bool IsChargedIn(DateOnly month) => FirstMonth <= month && (LastMonth is null || month <= LastMonth);
}

/// <summary>The subsidy approved for a child, by month.</summary>
public sealed record SubsidyRow(Guid Id, DateOnly FirstMonth, DateOnly LastMonth, decimal Amount, string? Reference, DateTimeOffset RecordedAtUtc, string RecordedByName)
{
    public bool IsPaidIn(DateOnly month) => FirstMonth <= month && month <= LastMonth;
}

/// <summary>What a child's bill for a month is worked out from.</summary>
/// <param name="FirstDay">Their first day at this centre, if it is known.</param>
/// <param name="LastDay">Their last day here, for a child who moves to another centre or is leaving.</param>
/// <param name="Billing">What was recorded about their billing and applies that month, if anything.</param>
/// <param name="Payer">Who pays: the person recorded, or the guardian Alaga picks. Null when there is nobody, or the person recorded was taken off the child's record since.</param>
/// <param name="IsHere">Whether they are at the centre at all that month.</param>
/// <param name="Calendar">The centre's calendar for the month: the hours are counted without the time it is closed, as on the claim (gaps in the plan, task 7).</param>
/// <param name="RoomId">Their room, for that.</param>
public sealed record BilledChild(
    Guid Id, string Name, CareProgram? Program, DateOnly? FirstDay, DateOnly? LastDay, IReadOnlyList<UsualWeekRow> Weeks,
    BillingRow? Billing, PayerRow? Payer, IReadOnlyList<ServiceRow> Services, IReadOnlyList<SubsidyRow> Subsidies, bool IsHere = true,
    CentreCalendar? Calendar = null, Guid? RoomId = null);

/// <summary>A line of a child's bill. An amount below zero comes off it.</summary>
/// <param name="Fee">The kind of fee, for care or a service.</param>
/// <param name="Name">The centre's name for it, where it has one.</param>
/// <param name="ChoiceId">For a service by the month, the family's choice of it.</param>
/// <param name="Charge">For a one-time charge, which it is.</param>
public sealed record BillLine(BillLineKind Kind, decimal Amount, FeeKind? Fee = null, string? Name = null, Guid? ChoiceId = null, OneTimeCharge? Charge = null)
{
    public string Text => Kind switch
    {
        BillLineKind.Grant => Words.Of("Paid by the province: Affordability Grant"),
        BillLineKind.Subsidy => Words.Of("Paid by the province: Child Care Subsidy"),
        BillLineKind.Charge when Charge is { } charge => charge.Text(Name),
        _ => Name ?? (Fee is { } kind ? FeeKinds.Describe(kind) : ""),
    };
}

/// <summary>What a one-time charge on a bill is for.</summary>
/// <param name="Id">The charge as recorded.</param>
/// <param name="On">The day it is for.</param>
public sealed record OneTimeCharge(Guid Id, ChargeKind Kind, string? Note, DateOnly On)
{
    /// <summary>"Field trip: Calgary Zoo, January 14, 2027".</summary>
    /// <param name="service">The service's name, for one from the price list.</param>
    public string Text(string? service)
    {
        var what = service ?? ChargeKinds.Describe(Kind);
        return $"{(Note is null ? what : Words.Of("{0}: {1}", what, Note))}, {ClaimCalendar.Day(On)}";
    }
}

/// <summary>A child's bill for a month, as Alaga works it out now.</summary>
/// <param name="UsualMinutes">What their usual week makes of the month, where the hours decide the fee.</param>
/// <param name="Fee">The care fee that applies, if it could be told.</param>
/// <param name="Problems">What has to be settled before there can be an invoice.</param>
/// <param name="Notes">What to look at, though the bill stands without it.</param>
/// <param name="IsHere">Whether they are at the centre at all that month.</param>
public sealed record ChildBill(
    Guid ChildId, string Name, CareProgram? Program, int? UsualMinutes, FeeRow? Fee, IReadOnlyList<BillLine> Lines, PayerRow? Payer,
    string? WhyNoInvoice, IReadOnlyList<string> Problems, IReadOnlyList<string> Notes, bool IsHere = true)
{
    /// <summary>What the family pays.</summary>
    public decimal Total => Lines.Sum(l => l.Amount);
}

/// <summary>
/// Works out what a family owes for a child in a month (Alberta plan, task 13). From Alberta's
/// Affordability Grant Funding Guide (June 2026): a daycare child's flat fee follows the hours they are
/// expected that month, sick days and vacation included, and in the first and last month the hours they
/// "will actually attend", the same hours as on the monthly claim (<see cref="ClaimChildren"/>). A preschool
/// fee is the centre's own, less the grant, and it is one fee "inclusive of all supplementary fees". The
/// guide has no fee for out-of-school care of school-age children, which is the centre's own too; the
/// subsidy comes off that one. Optional services are charged only to a family that chose them, each on its
/// own line. What the province pays comes last.
/// UNVERIFIED (docs/STATUS.md): the guide doesn't say whether general holidays, and other days the centre is
/// closed, count in the hours, and here they don't, as on the claim; nor whether a preschool's services count towards the $100 the grant pays,
/// and here they do; nor what the subsidy may come off, which here is the care fee and never a service.
/// </summary>
public static class ChildBills
{
    /// <summary>The guardian an invoice goes to unless the centre chose someone: one with an account, then one with an email, then the first on file.</summary>
    public static PayerRow? DefaultPayer(IEnumerable<PayerRow> contacts) =>
        contacts.Where(c => c is { IsGuardian: true, MayNotPickUp: false })
            .OrderByDescending(c => c.HasAccount).ThenByDescending(c => c.Email is not null).ThenBy(c => c.AddedAtUtc)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.ContactId)
            .FirstOrDefault();

    /// <summary>What was recorded about a child's billing that applies in a month: the latest that has started, the last recorded first.</summary>
    public static BillingRow? InForce(IEnumerable<BillingRow> rows, DateOnly month) =>
        rows.Where(r => r.StartsOn <= month).OrderByDescending(r => r.StartsOn).ThenByDescending(r => r.RecordedAtUtc).FirstOrDefault();

    /// <summary>A child's bill for a month.</summary>
    public static ChildBill Make(BilledChild child, PriceList prices, DateOnly month)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(prices);
        var (from, to) = Here(child, month);
        var usual = ClaimChildren.HasBands(child.Program) && from <= to
            ? ClaimChildren.UsualMinutes(child.Weeks, from, to, ClaimChildren.ClosedTimes(child.Calendar, from, to), child.RoomId)
            : null;
        var bill = new ChildBill(child.Id, child.Name, child.Program, usual, null, [], child.Payer, null, [], []);
        if (!child.IsHere)
        {
            return bill with { WhyNoInvoice = Words.Of("Not at this centre in {0}.", ClaimCalendar.Name(month)), IsHere = false };
        }
        if (child.Billing is { NoInvoice: true } none)
        {
            return bill with { WhyNoInvoice = none.Reason };
        }

        var (problems, notes, lines) = (new List<string>(), new List<string>(), new List<BillLine>());
        if (child.Payer is null)
        {
            problems.Add(child.Billing?.PayerContactId is null
                ? Words.Of("No parent or guardian on file to send it to.")
                : Words.Of("Whoever paid for them was taken off their record. Choose who pays."));
        }
        var (fee, whyNot) = FeeOf(child, prices, month, usual);
        if (whyNot is not null)
        {
            problems.Add(whyNot);
        }
        else if (fee is not null)
        {
            Care(child, fee, prices, month, lines, problems);
            NotesOn(child, fee, prices, month, from, to, usual, notes);
        }
        foreach (var service in child.Services.Where(s => s.IsChargedIn(month)))
        {
            if (prices.Find(service.FeeId) is not { } offered || !offered.IsOfferedIn(month))
            {
                continue;
            }
            if (offered.PriceIn(month) is { } price)
            {
                lines.Add(new BillLine(BillLineKind.Service, price.Amount, offered.Kind, offered.Title, service.Id));
            }
            else
            {
                problems.Add(Words.Of("No price for {0} in {1}.", offered.Title, ClaimCalendar.Name(month)));
            }
        }
        if (fee is not null)
        {
            PaidByTheProvince(child, fee, prices, month, lines, notes);
        }
        return bill with { Fee = fee, Lines = lines, Problems = problems, Notes = notes };
    }

    /// <summary>The part of a month the child is at the centre.</summary>
    private static (DateOnly From, DateOnly To) Here(BilledChild child, DateOnly month)
    {
        var last = ClaimCalendar.LastDayOf(month);
        return (child.FirstDay is { } started && started > month ? started : month, child.LastDay is { } leaves && leaves < last ? leaves : last);
    }

    /// <summary>The care fee that applies, or why it can't be told.</summary>
    private static (FeeRow? Fee, string? WhyNot) FeeOf(BilledChild child, PriceList prices, DateOnly month, int? usual)
    {
        if (child.Billing?.FeeId is { } chosen)
        {
            return prices.Find(chosen) is { } byHand && byHand.IsOfferedIn(month)
                ? (byHand, null)
                : (null, Words.Of("The fee chosen for them isn't offered any more. Choose another."));
        }
        switch (child.Program)
        {
            case CareProgram.DayCare when usual is { } minutes:
                var kind = FeeKinds.Of(ClaimChildren.BandOf(minutes));
                return prices.Fees.FirstOrDefault(f => f.Kind == kind && f.IsOfferedIn(month)) is { } byHours
                    ? (byHours, null)
                    : (null, Words.Of("The price list has no fee for: {0}.", FeeKinds.Describe(kind)));
            case CareProgram.DayCare:
                return (null, Words.Of("No usual week on file, so Alaga can't tell their fee. Record it on the child's page, or choose the fee."));
            case CareProgram.OutOfSchoolCare or CareProgram.PreschoolCare:
                var own = child.Program == CareProgram.PreschoolCare ? FeeKind.Preschool : FeeKind.OutOfSchool;
                var offered = prices.Fees.Where(f => f.Kind == own && f.IsOfferedIn(month)).ToList();
                return offered.Count switch
                {
                    1 => (offered[0], null),
                    0 => (null, Words.Of("The price list has no fee for: {0}.", FeeKinds.Describe(own))),
                    _ => (null, Words.Of("The price list has several fees for: {0}. Choose theirs.", FeeKinds.Describe(own))),
                };
            default:
                return (null, Words.Of("They have no room, so Alaga can't tell their fee. Choose it."));
        }
    }

    /// <summary>The month's care: an amount of the child's own, or the price list's, within the province's limit.</summary>
    private static void Care(BilledChild child, FeeRow fee, PriceList prices, DateOnly month, List<BillLine> lines, List<string> problems)
    {
        if ((child.Billing?.OwnAmount ?? fee.PriceIn(month)?.Amount) is not { } amount)
        {
            problems.Add(Words.Of("No price for {0} in {1}.", fee.Title, ClaimCalendar.Name(month)));
        }
        else if (prices.LimitOf(fee.Kind) is { } limit && amount > limit)
        {
            problems.Add(Words.Of("{0} is over the province's limit of {1} a month for: {2}.", Money.Format(amount), Money.Format(limit), fee.Title));
        }
        else
        {
            lines.Add(new BillLine(BillLineKind.Care, amount, fee.Kind, fee.Name));
        }
    }

    /// <summary>What the grant takes off a preschool fee, or the subsidy off out-of-school care.</summary>
    private static void PaidByTheProvince(BilledChild child, FeeRow fee, PriceList prices, DateOnly month, List<BillLine> lines, List<string> notes)
    {
        // A preschool's fee counts "inclusive of all supplementary fees", so the services do too.
        if (fee.Kind == FeeKind.Preschool && prices.Rule is { } rule && Math.Min(lines.Sum(l => l.Amount), rule.PreschoolReduction) is > 0 and var grant)
        {
            lines.Add(new BillLine(BillLineKind.Grant, -grant));
        }
        if (child.Subsidies.FirstOrDefault(s => s.IsPaidIn(month)) is not { } subsidy)
        {
            return;
        }
        var care = lines.Where(l => l.Kind == BillLineKind.Care).Sum(l => l.Amount);
        if (fee.Kind != FeeKind.OutOfSchool)
        {
            // "Eligible families with children in full-time kindergarten to grade 6" (alberta.ca, "Child
            // Care Subsidy Program", read Dec 22, 2026), who are in out-of-school care.
            notes.Add(Words.Of("Their subsidy isn't taken off: the province pays it for out-of-school care only."));
        }
        else if (care > 0)
        {
            lines.Add(new BillLine(BillLineKind.Subsidy, -Math.Min(care, subsidy.Amount)));
            if (subsidy.Amount > care)
            {
                notes.Add(Words.Of("Their subsidy of {0} is more than the fee, so only the fee comes off.", Money.Format(subsidy.Amount)));
            }
        }
    }

    private static void NotesOn(
        BilledChild child, FeeRow fee, PriceList prices, DateOnly month, DateOnly from, DateOnly to, int? usual, List<string> notes)
    {
        var isPart = from > month || to < ClaimCalendar.LastDayOf(month);
        if (child.Billing?.FeeId is null)
        {
            if (usual is not { } minutes)
            {
                return;
            }
            if (ClaimChildren.UsualMinutes(child.Weeks, from, to, CentreCalendar.Empty) is { } allTheTime && ClaimChildren.BandOf(allTheTime) != ClaimChildren.BandOf(minutes))
            {
                notes.Add(Words.Of("Their usual hours come to {0} without the time the centre is closed, general holidays included, and {1} with it. This is the fee without it: charge by the same hours as on the monthly claim.",
                    ClaimCalendar.Hours(minutes), ClaimCalendar.Hours(allTheTime)));
            }
            else if (isPart)
            {
                notes.Add(from > month
                    ? Words.Of("Starts on {0}: the fee follows the hours from that day, {1}.", ClaimCalendar.Day(from), ClaimCalendar.Hours(minutes))
                    : Words.Of("Leaves on {0}: the fee follows the hours until that day, {1}.", ClaimCalendar.Day(to), ClaimCalendar.Hours(minutes)));
            }
            return;
        }
        if (usual is { } expected && FeeKinds.IsByHours(fee.Kind) && FeeKinds.Of(ClaimChildren.BandOf(expected)) is var byHours && byHours != fee.Kind)
        {
            // Over the limit of the hours they are expected, a parent has to be paid back ("Reimbursement of parent fees").
            notes.Add(prices.LimitOf(byHours) is { } limit
                ? Words.Of("Their usual week comes to {0} in this month, not the hours of the fee chosen for them. For those hours, the province's limit is {1}.", ClaimCalendar.Hours(expected), Money.Format(limit))
                : Words.Of("Their usual week comes to {0} in this month, not the hours of the fee chosen for them.", ClaimCalendar.Hours(expected)));
        }
        else if (isPart)
        {
            notes.Add(from > month
                ? Words.Of("Starts on {0}: check that the fee chosen for them fits a first month.", ClaimCalendar.Day(from))
                : Words.Of("Leaves on {0}: check that the fee chosen for them fits a last month.", ClaimCalendar.Day(to)));
        }
    }
}
