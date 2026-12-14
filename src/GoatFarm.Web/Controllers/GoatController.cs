using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoatFarm.Application.Common;
using GoatFarm.Application.Interfaces;
using GoatFarm.Application.ViewModels.Goats;
using GoatFarm.Domain.Constants;
using GoatFarm.Infrastructure.Services;
using GoatFarm.Web.Helpers;
using Microsoft.AspNetCore.Mvc;

namespace GoatFarm.Web.Controllers;

public class GoatController : Controller
{
    private static readonly JsonSerializerOptions GoatJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IGoatService _goatService;
    private readonly ILookupService _lookupService;
    private readonly IApprovalService _approvalService;
    private readonly IPermissionService _permissionService;
    private readonly ITreatmentService _treatmentService;
    private readonly ISearchService _searchService;
    private readonly DuplicateMoneyCheck _duplicateMoney;

    public GoatController(
        IGoatService goatService,
        ILookupService lookupService,
        IApprovalService approvalService,
        IPermissionService permissionService,
        ITreatmentService treatmentService,
        ISearchService searchService,
        DuplicateMoneyCheck duplicateMoney)
    {
        _goatService = goatService;
        _lookupService = lookupService;
        _approvalService = approvalService;
        _permissionService = permissionService;
        _treatmentService = treatmentService;
        _searchService = searchService;
        _duplicateMoney = duplicateMoney;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private string UserDisplay => User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "";

    [HttpGet]
    public async Task<IActionResult> Index(
        string? filter,
        int page = 1,
        string? editTag = null,
        int? editId = null,
        string? q = null,
        CancellationToken cancellationToken = default)
    {
        ViewData["ActiveTab"] = "herd";
        var model = await _goatService.GetHerdPageAsync(filter, page, search: q, cancellationToken: cancellationToken);
        ViewBag.Breeds = await _lookupService.GetListAsync(LookupSettingKeys.Breeds, cancellationToken);

        GoatViewModel? editGoat = null;
        if (editId.HasValue)
            editGoat = await _goatService.GetByIdAsync(editId.Value, cancellationToken);
        else if (!string.IsNullOrWhiteSpace(editTag))
            editGoat = await _goatService.GetByTagAsync(editTag, cancellationToken);

        ViewBag.EditGoatJson = editGoat is null
            ? "null"
            : JsonSerializer.Serialize(editGoat, GoatJsonOptions);

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(string? filter, int page = 1, string? q = null, CancellationToken cancellationToken = default) =>
        Json(await _goatService.GetHerdPageAsync(filter, page, search: q, cancellationToken: cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Card(int? id, string? tag, CancellationToken cancellationToken)
    {
        if (id.HasValue)
        {
            var byId = await _searchService.GetGoatCardByIdAsync(id.Value, cancellationToken);
            return byId is null ? NotFound(new { error = "Goat not found." }) : Json(byId);
        }

        if (string.IsNullOrWhiteSpace(tag))
            return BadRequest(new { error = "Enter a tag or id." });

        var byTag = await _searchService.GetGoatCardByTagAsync(tag, cancellationToken);
        return byTag is null
            ? NotFound(new { error = $"No goat found with tag \"{tag.Trim()}\"." })
            : Json(byTag);
    }

    [HttpGet]
    public async Task<IActionResult> GetByTag(string tag, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return BadRequest(new { error = "Enter a tag / RFID ID." });

        var goat = await _goatService.GetByTagAsync(tag, cancellationToken);
        return goat is null
            ? new JsonResult(new { error = $"No goat found with tag \"{tag.Trim()}\"." }) { StatusCode = StatusCodes.Status404NotFound }
            : Json(goat);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateGoatViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        try
        {
            return Json(await _goatService.CreateAsync(model, cancellationToken));
        }
        catch (FarmAccountOverdraftException ex)
        {
            return StatusCode(StatusCodes.Status409Conflict, new
            {
                error = ex.Message,
                requiresOverdraftConfirmation = true,
                projectedBalance = ex.ProjectedBalance
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPut]
    public async Task<IActionResult> Update(int id, [FromBody] CreateGoatViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        try
        {
            var result = await _goatService.UpdateAsync(id, model, cancellationToken);
            return result is null ? NotFound() : Json(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> BulkMove([FromBody] BulkMoveViewModel model, CancellationToken cancellationToken)
    {
        try
        {
            await _goatService.BulkMoveAsync(model, cancellationToken);
            return Ok(new { success = true });
        }
        catch (ConfirmationRequiredException ex)
        {
            return Conflict(new { error = ex.Message, warnings = ex.Warnings, requiresConfirmation = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> CreateGroup([FromBody] CreateGroupRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { error = "Group name required" });
        var name = await _goatService.CreateGroupAsync(request.Name, cancellationToken);
        return Json(new { name });
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        try
        {
            var role = await _permissionService.GetCurrentUserRoleAsync(cancellationToken) ?? FarmRoles.Staff;
            if (await _approvalService.NeedsApprovalAsync(UserId, role, FarmActions.Delete, cancellationToken))
            {
                var payload = JsonSerializer.Serialize(new { entity = "Goat", action = "Delete", id });
                await _approvalService.SubmitAsync(FarmTabs.Herd, "Delete", payload, UserId, UserDisplay, cancellationToken);
                return StatusCode(StatusCodes.Status202Accepted, new
                {
                    pendingApproval = true,
                    message = "Delete submitted for manager approval."
                });
            }

            var ok = await _goatService.DeleteAsync(id, cancellationToken);
            return ok ? Ok(new { success = true }) : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet]
    public async Task<IActionResult> ParentOptions(CancellationToken cancellationToken) =>
        Json(await _goatService.GetParentOptionsAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> RecordWeight([FromBody] RecordWeightViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        return Json(await _goatService.RecordWeightAsync(model, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> RecordDeath([FromBody] RecordDeathViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        return Json(await _goatService.RecordDeathAsync(model, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> SaleFormData(CancellationToken cancellationToken) =>
        Json(await _goatService.GetSaleFormDataAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> RecordSale([FromBody] RecordSaleViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var dupConflict = await DuplicateMoneyGate.ConflictIfDuplicateAsync(
            _duplicateMoney, model.ConfirmPossibleDuplicate, model.Date, model.Price, model.Buyer,
            MoneyDuplicateTabs.GoatSale, null, cancellationToken);
        if (dupConflict is not null) return dupConflict;
        return Json(await _goatService.RecordSaleAsync(model, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> ImportCsv(IFormFile file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { error = "Choose a CSV file to import." });
        await using var stream = file.OpenReadStream();
        using var reader = new StreamReader(stream);
        var text = await reader.ReadToEndAsync(cancellationToken);
        var breeds = await _lookupService.GetListAsync(LookupSettingKeys.Breeds, cancellationToken);
        var defaultBreed = breeds.FirstOrDefault() ?? "Beetal";
        var result = await _goatService.ImportHerdCsvAsync(text, defaultBreed, cancellationToken);
        return Json(result);
    }

    [HttpPost]
    public async Task<IActionResult> RecordBcs([FromBody] RecordBcsViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            await _goatService.RecordBcsAsync(model, cancellationToken);
            return Ok(new { success = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> SetKiddingsBeforePurchase(
        [FromBody] SetKiddingsBeforePurchaseViewModel model,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            await _goatService.SetKiddingsBeforePurchaseAsync(model, cancellationToken);
            return Ok(new { success = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> RecordHeat([FromBody] RecordHeatViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            await _goatService.RecordHeatAsync(model, cancellationToken);
            return Ok(new { success = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> RecoverTreatment(int id, CancellationToken cancellationToken)
    {
        if (!await _treatmentService.RecoverAsync(id, cancellationToken))
            return NotFound(new { error = "Treatment not found." });
        return Json(new { success = true });
    }

    public record CreateGroupRequest(string Name);
}
