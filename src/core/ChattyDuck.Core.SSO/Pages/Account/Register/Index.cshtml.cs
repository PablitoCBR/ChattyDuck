using System.Security.Claims;
using ChattyDuck.Core.SSO.Accounts;
using ChattyDuck.Core.SSO.Models;
using Duende.IdentityModel;
using Duende.IdentityServer;
using Duende.IdentityServer.Events;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ChattyDuck.Core.SSO.Pages.Account.Register;

/// <summary>
/// Self-registration (ADR 0006, Decision 4). Creates an ordinary user, signs them in, and continues the authorization
/// request the user came from, so the client receives an authorization code without a second login.
/// </summary>
/// <remarks>
/// Reached from the login page's "Create an account" link, or directly from <c>/connect/authorize?prompt=create</c>,
/// because this page is IdentityServer's <c>UserInteraction.CreateAccountUrl</c>. In both cases <c>returnUrl</c> is the
/// authorization request (<c>/connect/authorize/callback?...</c>). The page never issues tokens itself: tokens still come
/// only from the token endpoint, in exchange for a code bound to the client and to the browser's PKCE verifier.
/// </remarks>
[SecurityHeaders]
[AllowAnonymous]
public class Index : PageModel
{
    private const string DuplicateEmailMessage = "An account with this email already exists.";

    private readonly UserAccountService _accounts;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IIdentityServerInteractionService _interaction;
    private readonly IEventService _events;

    [BindProperty]
    public InputModel Input { get; set; } = default!;

    public Index(
        UserAccountService accounts,
        SignInManager<ApplicationUser> signInManager,
        IIdentityServerInteractionService interaction,
        IEventService events)
    {
        _accounts = accounts;
        _signInManager = signInManager;
        _interaction = interaction;
        _events = events;
    }

    public async Task<IActionResult> OnGet(string? returnUrl)
    {
        returnUrl = SafeReturnUrl(returnUrl);

        // Already signed in: there is nothing to register. Continue where the user was going.
        if (User.Identity?.IsAuthenticated == true)
        {
            return Redirect(returnUrl ?? "~/");
        }

        var context = await _interaction.GetAuthorizationContextAsync(returnUrl);
        Input = new InputModel
        {
            ReturnUrl = returnUrl,
            // A client may suggest the address (login_hint), as it can for the login page.
            Email = context?.LoginHint,
        };

        return Page();
    }

    public async Task<IActionResult> OnPost()
    {
        Input.ReturnUrl = SafeReturnUrl(Input.ReturnUrl);
        var context = await _interaction.GetAuthorizationContextAsync(Input.ReturnUrl);

        // The user clicked "Cancel": behave like the login page and end the authorization request with access_denied.
        if (Input.Button != "register")
        {
            if (context is null)
            {
                return Redirect("~/");
            }

            await _interaction.DenyAuthorizationAsync(context, AuthorizationError.AccessDenied);
            return ReturnToClient(context, Input.ReturnUrl!);
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await _accounts.CreateAsync(new NewUserAccount(Input.Email!, Input.FirstName!, Input.LastName!, Input.Password!));
        if (!result.Succeeded)
        {
            AddErrors(result.Result);
            return Page();
        }

        var user = result.User!;

        // Sign in exactly as a password login does: same SSO session cookie, and an "amr" claim of "pwd", which is
        // what SignInManager.PasswordSignInAsync adds internally. (The SignInAsync overload with an
        // authenticationMethod argument stores it under a different claim type, and IdentityServer then reports
        // amr = "external".) Not persistent, so the session ends with the browser unless the user later logs in with
        // "Remember my login".
        await _signInManager.SignInWithClaimsAsync(user, isPersistent: false,
            [new Claim(JwtClaimTypes.AuthenticationMethod, OidcConstants.AuthenticationMethods.Password)]);
        await _events.RaiseAsync(new UserLoginSuccessEvent(user.UserName, user.Id, user.UserName, clientId: context?.Client.ClientId));
        Telemetry.Metrics.UserLogin(context?.Client.ClientId, IdentityServerConstants.LocalIdentityProvider);

        if (context is not null)
        {
            // Back into the authorization request: IdentityServer now sees a signed-in user and issues the code.
            return ReturnToClient(context, Input.ReturnUrl!);
        }

        // Opened directly, without a client: the user is signed in to the SSO only.
        return Redirect(Input.ReturnUrl ?? "~/");
    }

    /// <summary>
    /// Accepts only local URLs, so the page cannot be used as an open redirect. Authorization requests
    /// (<c>/connect/authorize/callback?...</c>) are local; anything pointing at another host is dropped.
    /// </summary>
    private string? SafeReturnUrl(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? returnUrl : null;

    private IActionResult ReturnToClient(AuthorizationRequest context, string returnUrl) =>
        // Same as the login page: native clients get a loading page instead of a bare redirect, for better UX.
        context.IsNativeClient() ? this.LoadingPage(returnUrl) : Redirect(returnUrl);

    private void AddErrors(IdentityResult result)
    {
        // The email is also the user name, so one taken address produces both DuplicateEmail and DuplicateUserName.
        // Show it once, in words that do not mention user names.
        var duplicate = false;

        foreach (var error in result.Errors)
        {
            if (error.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName))
            {
                duplicate = true;
                continue;
            }

            var field = error.Code.StartsWith("Password", StringComparison.Ordinal) ? $"{nameof(Input)}.{nameof(InputModel.Password)}" : string.Empty;
            ModelState.AddModelError(field, error.Description);
        }

        if (duplicate)
        {
            ModelState.AddModelError($"{nameof(Input)}.{nameof(InputModel.Email)}", DuplicateEmailMessage);
        }
    }
}
