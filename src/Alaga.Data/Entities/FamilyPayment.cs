using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// Money a family paid a centre, or that the centre gave back, as somebody there recorded it (Alberta plan,
/// task 15): Alaga takes no payment itself. It isn't tied to an invoice, since a family pays an amount: the
/// oldest invoice is paid first. Never changed or deleted; one recorded by mistake is taken back once.
/// </summary>
public class FamilyPayment : ITenantOwned
{
    /// <summary>More than a family with several children pays for a year.</summary>
    public const decimal MaxAmount = 50_000;

    public const int MaxReferenceLength = 100;

    public const int MaxRecordedByLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>Whose account it is on: the person the invoices are for, even when the money came from somebody else.</summary>
    public Guid PayerContactId { get; set; }

    /// <summary>The day it was paid or given back, local to the centre.</summary>
    public DateOnly PaidOn { get; set; }

    public PaymentMethod Method { get; set; }

    /// <summary>Dollars. Below zero for money given back to the family.</summary>
    public decimal Amount { get; set; }

    /// <summary>What tells it from another one, for example a cheque's number.</summary>
    public string? Reference { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    public DateTimeOffset? TakenBackAtUtc { get; set; }

    public string? TakenBackByName { get; set; }
}

/// <summary>How a payment was made.</summary>
public enum PaymentMethod
{
    ETransfer,
    Cheque,
    Cash,
    DirectDeposit,
    Card,
    Other,
}
