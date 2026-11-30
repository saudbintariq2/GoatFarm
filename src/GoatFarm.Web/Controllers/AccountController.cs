using GoatFarm.Domain.Constants;
using GoatFarm.Infrastructure.Identity;
using GoatFarm.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace GoatFarm.Web.Controllers;

[AllowAnonymous]
public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IHostEnvironment _environment;
    private readonly IConfiguration _configuration;

    public AccountController(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        IHostEnvironment environment,
        IConfiguration configuration)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _environment = environment;
        _configuration = configuration;
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToLocal(returnUrl);

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View(model);

        var email = model.Email.Trim().ToLowerInvariant();
        if (await IsSeedAdminLoginBlockedAsync(email, cancellationToken))
        {
            ModelState.AddModelError(string.Empty,
                "The default development administrator is disabled on this server. Sign in with the farm owner account from Settings.");
            return View(model);
        }

        var user = await _userManager.FindByEmailAsync(email);
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(model);
        }

        if (await _userManager.IsLockedOutAsync(user))
        {
            ModelState.AddModelError(string.Empty, "This account is locked. Contact an administrator.");
            return View(model);
        }

        // A4 — lockoutOnFailure: true so Identity enforces MaxFailedAccessAttempts / DefaultLockoutTimeSpan.
        var result = await _signInManager.PasswordSignInAsync(
            user.UserName!, model.Password, model.RememberMe, lockoutOnFailure: true);

        if (result.Succeeded)
            return RedirectToLocal(model.ReturnUrl);

        if (result.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty, "Too many failed attempts. Try again in 15 minutes or ask an administrator.");
            return View(model);
        }

        ModelState.AddModelError(string.Empty, "Invalid email or password.");
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult AccessDenied()
    {
        ViewData["BodyClass"] = "auth-page";
        return View();
    }

    private async Task<bool> IsSeedAdminLoginBlockedAsync(string email, CancellationToken cancellationToken)
    {
        if (_environment.IsDevelopment()) return false;
        if (!string.Equals(email, IdentitySeedHelper.DevAdminEmail, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!_configuration.GetValue("Security:AllowSeedAdminLogin", false))
            return true;

        var configuredOwner = _configuration[IdentitySeedHelper.AdminEmailKey]?.Trim();
        if (!string.IsNullOrEmpty(configuredOwner)
            && !string.Equals(configuredOwner, IdentitySeedHelper.DevAdminEmail, StringComparison.OrdinalIgnoreCase))
            return true;

        var admins = await _userManager.GetUsersInRoleAsync(FarmRoles.Admin);
        return admins.Any(a => !string.Equals(a.Email, IdentitySeedHelper.DevAdminEmail, StringComparison.OrdinalIgnoreCase));
    }

    private IActionResult RedirectToLocal(string? returnUrl)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);
        return RedirectToAction("Index", "Dashboard");
    }
}
