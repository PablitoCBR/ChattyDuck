namespace ChattyDuck.Core.SSO.Configurations;

/// <summary>
/// Settings that describe how the SSO is reached from the outside (configuration section <c>Sso</c>).
/// </summary>
public sealed class SsoSettings
{
    public const string SectionName = "Sso";

    /// <summary>
    /// The public issuer URL, written into the <c>iss</c> claim of every token and into the discovery document
    /// (configuration key <c>Sso__IssuerUri</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// By default IdentityServer derives the issuer from each incoming request. That breaks once the SSO is reached
    /// on more than one address: the browser comes through Envoy's public origin, while the BFF calls the back
    /// channel on the SSO's internal address (ADR 0007). Both must see the same issuer, because clients, Envoy's
    /// <c>jwt_authn</c> and every service compare it exactly.
    /// </para>
    /// <para>
    /// Required outside Development. In Development it may be left out, and IdentityServer then falls back to the
    /// request's own URL, which is right when the SSO is opened directly (for example <c>dotnet run</c>).
    /// </para>
    /// </remarks>
    public Uri? IssuerUri { get; set; }
}
