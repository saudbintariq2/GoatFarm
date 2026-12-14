using System.ComponentModel.DataAnnotations;
using GoatFarm.Application.ViewModels.Breeding;
using GoatFarm.Domain.Enums;

namespace GoatFarm.Application.ViewModels.Goats;

public class GoatViewModel
{
    public int Id { get; set; }
    public string Tag { get; set; } = string.Empty;
    public string? Name { get; set; }
    public string? Comment { get; set; }
    public string Breed { get; set; } = string.Empty;
    public GoatGender Gender { get; set; }
    public GoatStatus Status { get; set; }
    public string StatusKey => Status.ToString().ToLowerInvariant();
    public GoatSource Source { get; set; }
    public decimal PurchasePrice { get; set; }
    public DateOnly EventDate { get; set; }
    public string EventDateDisplay => EventDate.ToString("yyyy-MM-dd");
    public int? GroupId { get; set; }
    public string? GroupName { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? DateOfBirthDisplay => DateOfBirth?.ToString("yyyy-MM-dd");
    public bool DateOfBirthIsEstimated { get; set; }
    /// <summary>Null when the age is unknown (bought goat without a date of birth).</summary>
    public int? AgeDays { get; set; }
    public bool AgeIsEstimated { get; set; }
    public string AgeLabel { get; set; } = string.Empty;
    public string StatusDisplay { get; set; } = string.Empty;
    public string StatusCssClass { get; set; } = string.Empty;
    public string PriceDisplay { get; set; } = string.Empty;
    public DateOnly? PrepCrossDate { get; set; }
    public string? PrepCrossDateDisplay => PrepCrossDate?.ToString("yyyy-MM-dd");
    public DateOnly? MatedDate { get; set; }
    public string? MatedDateDisplay => MatedDate?.ToString("yyyy-MM-dd");
    public string? BuckTag { get; set; }
    public int? KidsCount { get; set; }
    public DateOnly? UltrasoundDate { get; set; }
    public string? UltrasoundDateDisplay => UltrasoundDate?.ToString("yyyy-MM-dd");
    public string? BreedingHint { get; set; }
    public string? BreedingHintColor { get; set; }
    public string? Owner { get; set; }
    public GoatHealthState HealthState { get; set; }
    public string HealthDisplay { get; set; } = string.Empty;
    public BreedingStage BreedingStage { get; set; }
    public string BreedingStageDisplay { get; set; } = string.Empty;
    public string? SireTag { get; set; }
    public string? DamTag { get; set; }
    public bool IsTemporaryTag { get; set; }
    public DateOnly? WeanDate { get; set; }
    public string? WeanDateDisplay => WeanDate?.ToString("yyyy-MM-dd");
    public YoungGoatClass YoungClass { get; set; }
    public string YoungClassDisplay { get; set; } = string.Empty;
    public string? BirthBatchName { get; set; }
    public DateOnly? NextCrossDate { get; set; }
    public string? FeedingGroupName { get; set; }
    public string? KidStageHint { get; set; }
    public string? KidStageLine { get; set; }
    public string? KidStageColor { get; set; }
    public bool KidStageWeanLink { get; set; }
    public string? NextStepAction { get; set; }
    public string? NextStepLabel { get; set; }
    public string? NextStepPermTab { get; set; }
    public string? NextStepPermAction { get; set; }
    public int? NextStepKidsCount { get; set; }
    public bool IsArchived { get; set; }
    public string? ArchivedReason { get; set; }
    public string? ArchivedDateDisplay { get; set; }
    public int KiddingsBeforePurchase { get; set; }
  public bool NewArrivalVaccinate { get; set; }
    public string? HerdBreedingStatus { get; set; }
    public string? HerdBreedingStatusCss { get; set; }
    public string? HerdNextJob { get; set; }
    /// <summary>False while the doe is nursing, crossed, waiting scan, pregnant or on the cull list.</summary>
    public bool HerdCanBePicked { get; set; }
    public string? HerdPregnantText { get; set; }
    public int? TimesPregnant { get; set; }
    public int? KiddingsTotal { get; set; }
    public string? LastKiddingDate { get; set; }
    public string? LastLitterDisplay { get; set; }
    public int? KidsBornTotal { get; set; }
    public int? KidsAliveTotal { get; set; }
    public string? MotherScoreHtml { get; set; }
    public int? LatestBcs { get; set; }
    public string? DamAfterKiddingHealth { get; set; }
    public string? KeepDecision { get; set; }
    public string? MotherGroupName { get; set; }
    public string? MotherGroupColor { get; set; }
    public string? KidMotherTag { get; set; }
    public string? KidMilkTypeDisplay { get; set; }
    public string? KidMilkStatus { get; set; }
    public string? KidWeanDateDisplay { get; set; }
}

public class SetKiddingsBeforePurchaseViewModel
{
    public int GoatId { get; set; }
    public int KiddingsBeforePurchase { get; set; }
}

public class RecordBcsViewModel
{
    public int GoatId { get; set; }
    public DateOnly Date { get; set; }
    public int Score { get; set; }
}

public class RecordHeatViewModel
{
    public int GoatId { get; set; }
    public DateOnly Date { get; set; }
    public string? Note { get; set; }
}

public class ParentOptionsViewModel
{
    public IReadOnlyList<string> Sires { get; set; } = [];
    public IReadOnlyList<string> Dams { get; set; } = [];
}

public class CreateGoatViewModel
{
    [Required(ErrorMessage = "Please enter a Tag / RFID ID")]
    [StringLength(50)]
    public string Tag { get; set; } = string.Empty;

    [StringLength(100)]
    public string? Name { get; set; }

    [StringLength(500)]
    public string? Comment { get; set; }

    [Required]
    public string Breed { get; set; } = "Beetal";

    [Required]
    public GoatGender Gender { get; set; } = GoatGender.Female;

    [Required]
    public GoatSource Source { get; set; } = GoatSource.Bought;

    [Range(0, double.MaxValue)]
    public decimal PurchasePrice { get; set; }

    /// <summary>§1.3 — transport / commission (capital, not monthly expense).</summary>
    [Range(0, double.MaxValue)]
    public decimal PurchaseExtraCost { get; set; }

    [Required(ErrorMessage = "Please pick the date")]
    public DateOnly EventDate { get; set; }

    /// <summary>Optional for bought goats; ignored for home-born goats (EventDate is their birth date).</summary>
    public DateOnly? DateOfBirth { get; set; }

    public bool DateOfBirthIsEstimated { get; set; }

    [Required]
    public GoatStatus Status { get; set; } = GoatStatus.Kid;

    [StringLength(100)]
    public string? Owner { get; set; }

    public GoatHealthState HealthState { get; set; } = GoatHealthState.Healthy;

    /// <summary>Linked to a herd goat when the tag matches; otherwise stored as text.</summary>
    [StringLength(50)]
    public string? SireTag { get; set; }

    [StringLength(50)]
    public string? DamTag { get; set; }

    /// <summary>B2 — when adding a born kid with a dam, also create/update her kidding record.</summary>
    public bool CreateKiddingRecord { get; set; }

    public int? PaidFromAccountId { get; set; }

    /// <summary>farm_account | partner | credit — required when Source=Bought and PurchasePrice &gt; 0.</summary>
    [StringLength(20)]
    public string? PurchasePayment { get; set; }

    [StringLength(100)]
    public string? PurchasePartnerName { get; set; }

    [StringLength(100)]
    public string? PurchaseSupplierName { get; set; }

    /// <summary>§1.4 — receipt / invoice shared by several goats in one payment.</summary>
    [StringLength(80)]
    public string? PurchaseReceiptRef { get; set; }

    /// <summary>Total cash/credit for the whole receipt (first goat on the receipt only).</summary>
    [Range(0, double.MaxValue)]
    public decimal PurchaseBatchPaymentTotal { get; set; }

    public bool ConfirmOverdraft { get; set; }

    [StringLength(300)]
    public string? OverdraftReason { get; set; }

    /// <summary>Optional opening doses when adding a goat (vaccine name → date).</summary>
    public IReadOnlyDictionary<string, DateOnly>? OpeningVaccinations { get; set; }

    /// <summary>Bought doe marked pregnant on intake — cross and scan details.</summary>
    public DateOnly? IntakeMatedDate { get; set; }
    public string? IntakeBuckTag { get; set; }
    public int? IntakeKidsCount { get; set; }
    public DateOnly? IntakeUltrasoundDate { get; set; }
}

public class BulkMoveViewModel
{
    public IReadOnlyList<int> GoatIds { get; set; } = [];
    public string MoveTarget { get; set; } = string.Empty;
    public DateOnly? PrepCrossDate { get; set; }
    public DateOnly? MatedDate { get; set; }
    public string? BuckTag { get; set; }
    public bool ConfirmWarnings { get; set; }
    public string? Owner { get; set; }
    public GoatHealthState? HealthState { get; set; }
    public string? BirthBatchName { get; set; }
    public int? CustomFeedingGroupId { get; set; }
    public DateOnly? WeanDate { get; set; }
    public DateOnly? NextCrossDate { get; set; }
}

public class HerdFilterChipViewModel
{
    public string Value { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Color { get; set; } = "var(--green)";
    public int Count { get; set; }
    public bool Active { get; set; }
}

public class HerdFilterRowViewModel
{
    public string Label { get; set; } = string.Empty;
    public IReadOnlyList<HerdFilterChipViewModel> Chips { get; set; } = [];
}

public class HerdFilterOptionsViewModel
{
    public IReadOnlyList<string> BirthBatches { get; set; } = [];
    public IReadOnlyList<string> SireTags { get; set; } = [];
    public IReadOnlyList<string> Owners { get; set; } = [];
    public IReadOnlyList<HerdFilterChipViewModel> Chips { get; set; } = [];
    public IReadOnlyList<HerdFilterRowViewModel> Rows { get; set; } = [];
}

public class HerdCsvImportResultViewModel
{
    public int Imported { get; set; }
    public IReadOnlyList<string> Errors { get; set; } = [];
    public IReadOnlyList<string> SkippedTags { get; set; } = [];
}

public class HerdStatsViewModel
{
    public int Total { get; set; }
    public int Kids { get; set; }
    public int Milking { get; set; }
    public int Pregnant { get; set; }
    public int Dry { get; set; }
    public int Bucks { get; set; }
    public int Meat { get; set; }
}

public class HerdPageViewModel
{
    public HerdStatsViewModel Stats { get; set; } = new();
    public IReadOnlyList<GoatViewModel> Goats { get; set; } = [];
    public IReadOnlyList<HerdTreatmentRowViewModel> UnderTreatment { get; set; } = [];
    public IReadOnlyList<string> Groups { get; set; } = [];
    public IReadOnlyList<string> BirthBatches { get; set; } = [];
    public IReadOnlyList<string> SireFilterTags { get; set; } = [];
    public IReadOnlyList<string> OwnerFilters { get; set; } = [];
    public IReadOnlyList<(int Id, string Name)> FeedingGroups { get; set; } = [];
    public HerdFilterOptionsViewModel FilterOptions { get; set; } = new();
    public IReadOnlyList<MotherGroupDto> MotherGroups { get; set; } = [];
    public string? Filter { get; set; }
    public string? Search { get; set; }
    public PaginationViewModel Pagination { get; set; } = new();
    public CreateGoatViewModel NewGoat { get; set; } = new() { EventDate = DateOnly.FromDateTime(DateTime.Today) };
    /// <summary>Repeat “All goats” vaccines — optional last-dose dates on add-goat.</summary>
    public IReadOnlyList<string> OpeningVaccineNames { get; set; } = [];
}

public class HerdTreatmentRowViewModel
{
    public int TreatmentId { get; set; }
    public int GoatId { get; set; }
    public string Tag { get; set; } = string.Empty;
    public string StatusDisplay { get; set; } = string.Empty;
    public string HealthDisplay { get; set; } = string.Empty;
    public string Diagnosis { get; set; } = string.Empty;
    public string Medicine { get; set; } = string.Empty;
    public int DaysInTreatment { get; set; }
    public int? WithdrawalDays { get; set; }
    public int? WithdrawalDaysLeft { get; set; }
}

public class PaginationViewModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int TotalItems { get; set; }
    public int TotalPages => TotalItems == 0 ? 1 : (int)Math.Ceiling(TotalItems / (double)PageSize);
    public bool HasPrevious => Page > 1;
    public bool HasNext => Page < TotalPages;
    public int StartItem => TotalItems == 0 ? 0 : (Page - 1) * PageSize + 1;
    public int EndItem => TotalItems == 0 ? 0 : Math.Min(Page * PageSize, TotalItems);
}
