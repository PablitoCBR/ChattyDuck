using System.Security.Claims;
using ChattyDuck.Core.SSO.Models;
using Duende.IdentityModel;
using Microsoft.AspNetCore.Identity;

namespace ChattyDuck.Core.SSO.Accounts;

/// <summary>The data needed to create a local (password) account.</summary>
public sealed record NewUserAccount(string Email, string FirstName, string LastName, string Password);

/// <summary>Outcome of <see cref="UserAccountService.CreateAsync"/>: the created user, or the errors that prevented it.</summary>
public sealed record UserAccountCreationResult(ApplicationUser? User, IdentityResult Result)
{
    public bool Succeeded => Result.Succeeded && User is not null;
}

/// <summary>
/// Creates local user accounts. It is the single place that decides what a user row and its profile claims look like,
/// so that self-registered users (the registration page) and seeded administrators (<c>Bootstrap.Users</c>) cannot
/// drift apart (ADR 0006, Decision 4).
/// </summary>
/// <remarks>
/// <para>
/// The Identity user name <em>is</em> the email. ASP.NET Identity requires the user name to be unique and the email is
/// unique too (<c>RequireUniqueEmail</c>), so one value satisfies both, and the standard password sign-in by user name
/// works unchanged. The person's display name ("First Last") is the <c>name</c> claim and does not have to be unique.
/// </para>
/// <para>
/// Deliberately, this service cannot assign roles. Callers that need one (only the administrator seeding) add it
/// themselves, so no request-driven code path can grant a role by passing a parameter.
/// </para>
/// </remarks>
public sealed partial class UserAccountService(UserManager<ApplicationUser> userManager, ILogger<UserAccountService> logger)
{
    public async Task<UserAccountCreationResult> CreateAsync(NewUserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        var email = account.Email.Trim();
        var firstName = account.FirstName.Trim();
        var lastName = account.LastName.Trim();

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            // No email confirmation yet (ADR 0006, Decision 6). Clients see email_verified = false.
            EmailConfirmed = false,
        };

        var createResult = await userManager.CreateAsync(user, account.Password);
        if (!createResult.Succeeded)
        {
            return new UserAccountCreationResult(null, createResult);
        }

        var claimsResult = await userManager.AddClaimsAsync(user, ProfileClaims(firstName, lastName));
        if (claimsResult.Succeeded)
        {
            return new UserAccountCreationResult(user, claimsResult);
        }

        // CreateAsync and AddClaimsAsync are two separate saves. If the second one fails, remove the user again, so
        // that no account without a display name is left behind and the same email can be registered on a retry.
        var deleteResult = await userManager.DeleteAsync(user);
        if (!deleteResult.Succeeded)
        {
            LogRollbackFailed(user.Id, Describe(deleteResult));
        }

        return new UserAccountCreationResult(null, claimsResult);
    }

    /// <summary>
    /// The OIDC profile claims stored for every local user. <c>name</c> is the display name; <c>preferred_username</c>
    /// and <c>email</c> are derived by IdentityServer from the user row, so they are not stored as claims.
    /// </summary>
    private static Claim[] ProfileClaims(string firstName, string lastName) =>
    [
        new(JwtClaimTypes.Name, $"{firstName} {lastName}"),
        new(JwtClaimTypes.GivenName, firstName),
        new(JwtClaimTypes.FamilyName, lastName),
    ];

    private static string Describe(IdentityResult result) => string.Join(", ", result.Errors.Select(error => error.Description));

    [LoggerMessage(Level = LogLevel.Critical, Message = "User {UserId} was created without profile claims and could not be deleted again: {Errors}")]
    private partial void LogRollbackFailed(string userId, string errors);
}
