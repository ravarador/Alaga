using System.Globalization;
using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// An invoice as a family was sent it (Alberta plan, task 14): for a month, to the person who pays, with
/// every child of theirs at the centre. What it says stays as it was that day, whatever changes on the
/// price list since. Never changed or deleted: a wrong one is cancelled once, and a new one made.
/// </summary>
public class Invoice : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxEmailLength = 256;

    public const int MaxReasonLength = 300;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The centre's own count, from 1. A cancelled invoice keeps its number.</summary>
    public int Number { get; set; }

    /// <summary>The month it is for, as its first day.</summary>
    public DateOnly Month { get; set; }

    public Guid PayerContactId { get; set; }

    /// <summary>Who pays, as they were named that day.</summary>
    public required string PayerName { get; set; }

    /// <summary>The centre, as it was named that day.</summary>
    public required string CentreName { get; set; }

    /// <summary>What the centre had every invoice say that day: how to pay, and its address.</summary>
    public string? HowToPay { get; set; }

    /// <summary>The day it was made, local to the centre.</summary>
    public DateOnly IssuedOn { get; set; }

    public DateOnly DueOn { get; set; }

    /// <summary>The sum of its lines, in dollars. Below zero when it gives back more than it charges.</summary>
    public decimal Total { get; set; }

    public DateTimeOffset IssuedAtUtc { get; set; }

    public required string IssuedByName { get; set; }

    /// <summary>When it last went out by email. Null when it didn't, so the family needs it on paper.</summary>
    public DateTimeOffset? EmailedAtUtc { get; set; }

    public string? EmailedTo { get; set; }

    public DateTimeOffset? CancelledAtUtc { get; set; }

    public string? CancelledByName { get; set; }

    public string? CancelReason { get; set; }

    public List<InvoiceLine> Lines { get; } = [];
}

/// <summary>
/// One line of an invoice (Alberta plan, task 14), kept as what it is and not as its words, so each
/// person reads it in their own language.
/// </summary>
public class InvoiceLine : ITenantOwned
{
    /// <summary>A child's first and last name with the space between.</summary>
    public const int MaxChildNameLength = 201;

    public const int MaxBilledForLength = 100;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid InvoiceId { get; set; }

    /// <summary>Its place on the invoice, from 1.</summary>
    public int Position { get; set; }

    public Guid ChildId { get; set; }

    /// <summary>The child, as they were named that day.</summary>
    public required string ChildName { get; set; }

    public BillLineKind Kind { get; set; }

    /// <summary>The kind of fee, for a month's care and for an optional service.</summary>
    public FeeKind? Fee { get; set; }

    /// <summary>The kind of one-time charge.</summary>
    public ChargeKind? Charge { get; set; }

    /// <summary>The centre's name for the fee that day, where it has one.</summary>
    public string? Name { get; set; }

    public string? Note { get; set; }

    /// <summary>The day a one-time charge is for.</summary>
    public DateOnly? ChargedOn { get; set; }

    /// <summary>Dollars. Below zero for what comes off.</summary>
    public decimal Amount { get; set; }

    public Guid? ChargeId { get; set; }

    /// <summary>
    /// What it bills, for example a child's care in a month. No two invoices bill the same thing: this is
    /// unique, and cleared when the invoice is cancelled so that a new one can bill it.
    /// </summary>
    public string? BilledFor { get; set; }

    /// <summary>
    /// What a line bills, for <see cref="BilledFor"/>: a service by the month, a one-time charge, or a child's
    /// care, grant or subsidy at a centre. A child who moves in the middle of a month has care at two.
    /// </summary>
    /// <param name="choiceId">For a service, the family's choice of it.</param>
    /// <param name="chargeId">For a one-time charge, which it is.</param>
    public static string KeyOf(BillLineKind kind, Guid centreId, Guid childId, DateOnly month, Guid? choiceId = null, Guid? chargeId = null)
    {
        var of = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        return kind switch
        {
            BillLineKind.Service => $"service:{choiceId:N}:{of}",
            BillLineKind.Charge => $"charge:{chargeId:N}",
            _ => $"{kind.ToString().ToLowerInvariant()}:{centreId:N}:{childId:N}:{of}",
        };
    }
}

/// <summary>What a line of a bill is.</summary>
public enum BillLineKind
{
    /// <summary>The month's care.</summary>
    Care,

    /// <summary>What the province's grant takes off a preschool fee.</summary>
    Grant,

    /// <summary>What the province's subsidy pays the centre.</summary>
    Subsidy,

    /// <summary>An optional service the family chose, by the month.</summary>
    Service,

    /// <summary>A one-time charge or credit.</summary>
    Charge,
}
