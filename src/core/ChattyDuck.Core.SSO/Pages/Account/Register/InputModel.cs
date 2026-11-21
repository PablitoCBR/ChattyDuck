using System.ComponentModel.DataAnnotations;

namespace ChattyDuck.Core.SSO.Pages.Account.Register;

/// <summary>
/// The registration form. There is deliberately no user name field (the email is the user name) and no role field:
/// nothing a client posts can make the new user an administrator (ADR 0006, Decision 4).
/// </summary>
public class InputModel
{
    // Lengths match ConfigurationUser (the seeded administrators) and ASP.NET Identity's 256-character Email column.
    [Required, EmailAddress, MaxLength(256)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [Required, MaxLength(100)]
    [Display(Name = "First name")]
    public string? FirstName { get; set; }

    [Required, MaxLength(100)]
    [Display(Name = "Last name")]
    public string? LastName { get; set; }

    // Strength rules are ASP.NET Identity's password options, checked by UserManager; here only presence and an upper
    // bound, so a huge value is rejected before it reaches the password hasher.
    [Required, MaxLength(128)]
    [DataType(DataType.Password)]
    [Display(Name = "Password")]
    public string? Password { get; set; }

    [Required]
    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
    [Display(Name = "Confirm password")]
    public string? ConfirmPassword { get; set; }

    public string? ReturnUrl { get; set; }

    public string? Button { get; set; }
}
