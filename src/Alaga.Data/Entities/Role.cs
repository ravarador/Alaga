namespace Alaga.Data.Entities;

/// <summary>
/// The roles from the product plan. Stored by name, so the numbers can change without a migration.
/// The platform admin (the SaaS vendor) is left out until it is needed.
/// </summary>
public enum Role
{
    /// <summary>All centres, money, reports and settings in their organisation.</summary>
    Owner,

    /// <summary>The centres assigned to them. Defined now; it gets its own screens in Milestone 0.3.</summary>
    RegionalManager,

    /// <summary>Everything in their centre: approvals and licensing records.</summary>
    Director,

    /// <summary>Check-in, daily reports, observations, incidents and sleep checks for their rooms.</summary>
    Educator,

    /// <summary>Invoices, payments, subsidies and financial reports. Never child profiles, photos, messages or health records.</summary>
    BillingAdmin,

    /// <summary>A parent or guardian: their own children's reports, photos, messages and payments.</summary>
    Parent,
}
