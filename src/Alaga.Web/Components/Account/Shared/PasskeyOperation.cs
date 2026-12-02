namespace Alaga.Web.Components.Account.Shared;

/// <summary>What a <see cref="PasskeySubmit"/> button asks the browser to do.</summary>
public enum PasskeyOperation
{
    /// <summary>Make a new passkey for the signed-in person.</summary>
    Create = 0,

    /// <summary>Sign in with an existing passkey.</summary>
    Request = 1,
}

/// <summary>What the browser sent back: the credential, or why there isn't one.</summary>
public sealed class PasskeyInputModel
{
    public string? CredentialJson { get; set; }

    public string? Error { get; set; }
}
