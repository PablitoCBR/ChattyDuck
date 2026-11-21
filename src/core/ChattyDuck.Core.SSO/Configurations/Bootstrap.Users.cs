using ChattyDuck.Core.SSO.Accounts;
using ChattyDuck.Core.SSO.Models;
using Microsoft.AspNetCore.Identity;

namespace ChattyDuck.Core.SSO.Configurations;

public static partial class Bootstrap
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "Startup class is not performance critical.")]
    public class Users
    {
        private const string AdministratorRole = "Administrator";

        public static void Configure(IServiceProvider serviceProvider, Configuration configuration)
        {
            var logger = serviceProvider.GetRequiredService<ILogger<Users>>();
            var userManager = serviceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var accounts = serviceProvider.GetRequiredService<UserAccountService>();

            if (configuration.Administrators.Count == 0)
            {
                return;
            }

            if (!EnsureRoleExists(roleManager, AdministratorRole, logger))
            {
                return;
            }

            foreach (var admin in configuration.Administrators)
            {
                // Administrators are identified by email, like every other user (ADR 0006: the user name is the email).
                var user = userManager.FindByEmailAsync(admin.Email).GetAwaiter().GetResult();

                if (user is null)
                {
                    user = CreateUser(accounts, admin, logger);

                    if (user is null)
                    {
                        continue;
                    }
                }
                else
                {
                    logger.LogInformation("Administrator user {Email} already exists.", admin.Email);

                    if (!EnsureUserNameIsEmail(userManager, user, logger))
                    {
                        continue;
                    }
                }

                EnsureUserInRole(userManager, user, AdministratorRole, logger);
            }
        }

        private static bool EnsureRoleExists(RoleManager<IdentityRole> roleManager, string roleName, ILogger logger)
        {
            if (roleManager.RoleExistsAsync(roleName).GetAwaiter().GetResult())
            {
                return true;
            }

            logger.LogInformation("Creating role {RoleName}.", roleName);
            var result = roleManager.CreateAsync(new IdentityRole(roleName)).GetAwaiter().GetResult();

            if (!result.Succeeded)
            {
                logger.LogCritical("Failed to create role {RoleName}. Errors: {Errors}", roleName, string.Join(", ", result.Errors.Select(e => e.Description)));
            }

            return result.Succeeded;
        }

        private static ApplicationUser? CreateUser(UserAccountService accounts, ConfigurationUser admin, ILogger logger)
        {
            if (string.IsNullOrWhiteSpace(admin.Password))
            {
                logger.LogError("Skipping administrator user {Email} because no password is configured.", admin.Email);
                return null;
            }

            logger.LogInformation("Creating administrator user {Email}.", admin.Email);

            var result = accounts.CreateAsync(new NewUserAccount(admin.Email, admin.FirstName, admin.LastName, admin.Password))
                .GetAwaiter().GetResult();

            if (!result.Succeeded)
            {
                logger.LogCritical("Failed to create administrator user {Email}. Errors: {Errors}", admin.Email, string.Join(", ", result.Result.Errors.Select(e => e.Description)));
                return null;
            }

            logger.LogInformation("Administrator user {Email} created successfully.", admin.Email);
            return result.User;
        }

        /// <summary>
        /// Administrators seeded before ADR 0006 have a separate user name (for example "DevelopmentAdministrator").
        /// Their user name is changed to their email, so they sign in with their email like every other user.
        /// </summary>
        private static bool EnsureUserNameIsEmail(UserManager<ApplicationUser> userManager, ApplicationUser user, ILogger logger)
        {
            if (string.Equals(user.UserName, user.Email, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            logger.LogInformation("Changing the user name of administrator {Email} from {OldUserName} to the email.", user.Email, user.UserName);
            var result = userManager.SetUserNameAsync(user, user.Email).GetAwaiter().GetResult();

            if (!result.Succeeded)
            {
                logger.LogCritical("Failed to change the user name of administrator {Email}. Errors: {Errors}", user.Email, string.Join(", ", result.Errors.Select(e => e.Description)));
            }

            return result.Succeeded;
        }

        private static void EnsureUserInRole(UserManager<ApplicationUser> userManager, ApplicationUser user, string roleName, ILogger logger)
        {
            if (userManager.IsInRoleAsync(user, roleName).GetAwaiter().GetResult())
            {
                return;
            }

            var result = userManager.AddToRoleAsync(user, roleName).GetAwaiter().GetResult();

            if (result.Succeeded)
            {
                logger.LogInformation("User {UserName} added to role {RoleName}.", user.UserName, roleName);
            }
            else
            {
                logger.LogCritical("Failed to add user {UserName} to role {RoleName}. Errors: {Errors}", user.UserName, roleName, string.Join(", ", result.Errors.Select(e => e.Description)));
            }
        }
    }
}
