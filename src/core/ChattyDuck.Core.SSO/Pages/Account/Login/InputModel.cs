using System.ComponentModel.DataAnnotations;

namespace ChattyDuck.Core.SSO.Pages.Account.Login;

public class InputModel
{
    // The user name is the email (ADR 0006), so the field is labelled "Email" but keeps the template's property name:
    // the sign-in code passes it to PasswordSignInAsync as the user name, unchanged.
    [Required]
    [Display(Name = "Email")]
    public string? Username { get; set; }
    [Required]
    public string? Password { get; set; }
    public bool RememberLogin { get; set; }
    public string? ReturnUrl { get; set; }
    public string? Button { get; set; }
}
