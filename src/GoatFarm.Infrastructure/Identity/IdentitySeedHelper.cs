using GoatFarm.Domain.Constants;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace GoatFarm.Infrastructure.Identity;

public static class IdentitySeedHelper
{
    /// <summary>Local-dev administrator. Created only in the Development environment, never on a live server.</summary>
    public const string DevAdminEmail = "admin@goatfarm.local";
    public const string DevAdminPassword = "Admin1234!";

    /// <summary>Secondary local-dev administrator (Development seed only).</summary>
    public const string DevUserEmail = "dev@goatfarm.local";
    public const string DevUserPassword = "DevFarm1234!";

    public const string AdminEmailKey = "ADMIN_EMAIL";
    public const string AdminPasswordKey = "ADMIN_PASSWORD";
    public const string Admin2EmailKey = "ADMIN2_EMAIL";
    public const string Admin2PasswordKey = "ADMIN2_PASSWORD";
    public const string Admin2NameKey = "ADMIN2_NAME";

    /// <summary>Railway empty env vars override appsettings — prefer the first non-empty source.</summary>
    private static string? ReadSetting(IConfiguration configuration, string key)
    {
        var env = Environment.GetEnvironmentVariable(key);
        if (!string.IsNullOrWhiteSpace(env))
            return env.Trim();
        var file = configuration[key];
        return string.IsNullOrWhiteSpace(file) ? null : file.Trim();
    }

    /// <summary>
    /// Live servers: admins come from ADMIN_EMAIL / ADMIN_PASSWORD and optional ADMIN2_*.
    /// With no users at all and no variables set, startup stops instead of creating a guessable account.
    /// Development: the local placeholder admin is created as before.
    /// </summary>
    public static async Task SeedAdminAsync(
        UserManager<ApplicationUser> userManager,
        IConfiguration configuration,
        bool isDevelopment,
        bool resetAdminPassword = false,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var email = ReadSetting(configuration, AdminEmailKey);
        var password = ReadSetting(configuration, AdminPasswordKey);
        var configured = !string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password);

        var email2 = ReadSetting(configuration, Admin2EmailKey);
        var password2 = ReadSetting(configuration, Admin2PasswordKey);
        logger?.LogInformation(
            "Admin seed config: primary email={HasEmail}, password length={PwdLen}; secondary email={HasEmail2}, password length={PwdLen2}; reset={Reset}.",
            !string.IsNullOrWhiteSpace(email),
            password?.Length ?? 0,
            !string.IsNullOrWhiteSpace(email2),
            password2?.Length ?? 0,
            resetAdminPassword);
        var configured2 = !string.IsNullOrWhiteSpace(email2) && !string.IsNullOrWhiteSpace(password2);
        var name2 = ReadSetting(configuration, Admin2NameKey);

        if (configured)
        {
            await EnsureAdminAsync(userManager, email!, password!, "Administrator", resetAdminPassword, logger);
            logger?.LogInformation("Owner admin ready: {Email}.", email);
        }
        else if (!isDevelopment && !string.IsNullOrWhiteSpace(email))
            logger?.LogCritical(
                "{EmailKey} is set but {PasswordKey} is missing — admin account will not be created or updated.",
                AdminEmailKey, AdminPasswordKey);
        else if (isDevelopment)
            await EnsureAdminAsync(userManager, DevAdminEmail, DevAdminPassword, "Administrator", resetAdminPassword, logger);
        else if (!configured2 && !await userManager.Users.AnyAsync(cancellationToken))
            throw new InvalidOperationException(
                $"No users exist. Set {AdminEmailKey}+{AdminPasswordKey} and/or {Admin2EmailKey}+{Admin2PasswordKey} on the server (Railway) and redeploy.");

        if (configured2)
        {
            if (configured && string.Equals(email, email2, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{Admin2EmailKey} must differ from {AdminEmailKey}.");
            await EnsureAdminAsync(userManager, email2!, password2!, name2 ?? "Farm administrator", resetAdminPassword, logger);
        }
        else if (!isDevelopment && !configured2 && (!string.IsNullOrWhiteSpace(email2) || !string.IsNullOrWhiteSpace(password2)))
            logger?.LogWarning("Ignored partial {EmailKey}/{PasswordKey} — set both to create the second admin.", Admin2EmailKey, Admin2PasswordKey);

        if (isDevelopment) return;
        await LockPlaceholderWhenSupersededAsync(userManager, logger, cancellationToken);
        if (configured || configured2)
            await LockPlaceholderInProductionAsync(userManager, logger);
        else if (await userManager.FindByEmailAsync(DevAdminEmail) is not null)
            logger?.LogCritical(
                "The placeholder admin {Email} exists on this server. Set {EmailKey} and {PasswordKey} and restart: farm admins are created and the placeholder is locked.",
                DevAdminEmail, AdminEmailKey, AdminPasswordKey);
    }

    /// <summary>G6 — lock seed admin whenever another admin account exists (owner created in Settings).</summary>
    public static async Task LockPlaceholderWhenSupersededAsync(
        UserManager<ApplicationUser> userManager,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var admins = await userManager.GetUsersInRoleAsync(FarmRoles.Admin);
        var owner = admins.FirstOrDefault(a =>
            !string.Equals(a.Email, DevAdminEmail, StringComparison.OrdinalIgnoreCase));
        if (owner is null) return;
        await LockPlaceholderAdminAsync(userManager, owner.Email!, logger);
    }

    private static async Task EnsureAdminAsync(
        UserManager<ApplicationUser> userManager,
        string email,
        string password,
        string fullName,
        bool resetPassword,
        ILogger? logger)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = fullName,
                EmailConfirmed = true
            };

            var result = await userManager.CreateAsync(user, password);
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Could not create admin user {email}: {string.Join("; ", result.Errors.Select(e => e.Description))}");

            logger?.LogInformation("Created admin user {Email}.", email);
        }

        if (!await userManager.IsInRoleAsync(user, FarmRoles.Admin))
        {
            await userManager.AddToRoleAsync(user, FarmRoles.Admin);
            logger?.LogInformation("Assigned Admin role to {Email}.", email);
        }

        if (resetPassword)
        {
            if (await userManager.IsLockedOutAsync(user))
            {
                await userManager.SetLockoutEndDateAsync(user, null);
                logger?.LogWarning("Cleared lockout for {Email} during admin password reset.", email);
            }

            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var reset = await userManager.ResetPasswordAsync(user, token, password);
            if (reset.Succeeded)
            {
                await userManager.UpdateSecurityStampAsync(user);
                logger?.LogInformation("Set admin password for {Email} (ResetAdminPassword=true).", email);
            }
            else
                logger?.LogError(
                    "Failed to set admin password for {Email}: {Errors}",
                    email,
                    string.Join("; ", reset.Errors.Select(e => e.Description)));
        }
    }

    /// <summary>G6 — on live servers with default security, lock the development placeholder so only ADMIN_EMAIL can sign in.</summary>
    public static async Task LockPlaceholderInProductionAsync(
        UserManager<ApplicationUser> userManager,
        ILogger? logger = null)
    {
        var placeholder = await userManager.FindByEmailAsync(DevAdminEmail);
        if (placeholder is null) return;

        if (placeholder.LockoutEnd is { } end && end >= DateTimeOffset.MaxValue.AddYears(-1)) return;
        await userManager.SetLockoutEnabledAsync(placeholder, true);
        await userManager.SetLockoutEndDateAsync(placeholder, DateTimeOffset.MaxValue);
        await userManager.UpdateSecurityStampAsync(placeholder);
        logger?.LogWarning(
            "Locked the placeholder admin {Email}. Set {EmailKey} and {PasswordKey} on the server for the farm owner account.",
            DevAdminEmail, AdminEmailKey, AdminPasswordKey);
    }

    private static async Task LockPlaceholderAdminAsync(UserManager<ApplicationUser> userManager, string ownerEmail, ILogger? logger)
    {
        if (string.Equals(ownerEmail, DevAdminEmail, StringComparison.OrdinalIgnoreCase)) return;
        await LockPlaceholderInProductionAsync(userManager, logger);
    }

    public static async Task SeedDevUserAsync(
        UserManager<ApplicationUser> userManager,
        bool resetPassword = true,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var user = await userManager.FindByEmailAsync(DevUserEmail);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = DevUserEmail,
                Email = DevUserEmail,
                FullName = "Dev Administrator",
                EmailConfirmed = true,
                UsesRolePermissions = true
            };

            var result = await userManager.CreateAsync(user, DevUserPassword);
            if (!result.Succeeded)
            {
                logger?.LogError(
                    "Failed to create dev user {Email}: {Errors}",
                    DevUserEmail,
                    string.Join("; ", result.Errors.Select(e => e.Description)));
                return;
            }

            logger?.LogInformation("Created dev user {Email}.", DevUserEmail);
        }

        if (!await userManager.IsInRoleAsync(user, FarmRoles.Admin))
        {
            await userManager.AddToRoleAsync(user, FarmRoles.Admin);
            logger?.LogInformation("Assigned Admin role to {Email}.", DevUserEmail);
        }

        user.UsesRolePermissions = true;
        user.PermissionsJson = null;
        await userManager.UpdateAsync(user);

        if (resetPassword)
        {
            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var reset = await userManager.ResetPasswordAsync(user, token, DevUserPassword);
            if (reset.Succeeded)
                logger?.LogInformation("Set dev user password for {Email}.", DevUserEmail);
        }
    }
}
