using System.ComponentModel.DataAnnotations;
using GoatFarm.Domain.Enums;

namespace GoatFarm.Application.ViewModels.Vaccines;

public class VaccineViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public VaccineScope Scope { get; set; }
    public string ScopeDisplay { get; set; } = string.Empty;
    public VaccineRuleType RuleType { get; set; }
    public string RuleDisplay { get; set; } = string.Empty;
    public int? Days { get; set; }
    public int? Months { get; set; }
    public int? MinAgeDays { get; set; }
    public string? Note { get; set; }
}

public class CreateVaccineViewModel
{
    [Required(ErrorMessage = "Enter a vaccine name")]
    [StringLength(200)]
    public string Name { get; set; } = string.Empty;

    [Required]
    public VaccineScope Scope { get; set; } = VaccineScope.All;

    [Required]
    public VaccineRuleType RuleType { get; set; } = VaccineRuleType.Age;

    [Range(1, int.MaxValue, ErrorMessage = "Enter a number")]
    public int Value { get; set; }

    [Range(0, 3650, ErrorMessage = "Enter min age in days, or leave empty")]
    public int? MinAgeDays { get; set; }

    [StringLength(500)]
    public string? Note { get; set; }
}

public class VaccineDueRowViewModel
{
    public int VaccineId { get; set; }
    public string VaccineName { get; set; } = string.Empty;
    public string ScopeDisplay { get; set; } = string.Empty;
    public IReadOnlyList<string> GoatTags { get; set; } = [];
    public int DueCount { get; set; }
    /// <summary>A1 — herd goat missing any all-goats vaccine history.</summary>
    public bool PriorityNewArrival { get; set; }
}

public class VaccineUpcomingRowViewModel
{
    public string VaccineName { get; set; } = string.Empty;
    public string ScopeDisplay { get; set; } = string.Empty;
    public IReadOnlyList<string> GoatTags { get; set; } = [];
    public int Count { get; set; }
    public int FirstInDays { get; set; }
    public string FirstDate { get; set; } = string.Empty;
}

public class VaccinationLogViewModel
{
    public int VaccineId { get; set; }
    public DateOnly VaccinationDate { get; set; }
    public string Date => VaccinationDate.ToString("yyyy-MM-dd");
    public string VaccineName { get; set; } = string.Empty;
    public int GoatCount { get; set; }
}

public class VaccinationTagHistoryRowViewModel
{
    public DateOnly Date { get; set; }
    public string DateDisplay => Date.ToString("yyyy-MM-dd");
    public string GoatTag { get; set; } = string.Empty;
    public string VaccineName { get; set; } = string.Empty;
}

public class GiveVaccineViewModel
{
    [Required]
    public int VaccineId { get; set; }

    [Required]
    public string Target { get; set; } = "all";

    [Required]
    public DateOnly Date { get; set; }
}

public class UpdateVaccinationBatchViewModel
{
    [Required]
    public int VaccineId { get; set; }

    [Required]
    public DateOnly Date { get; set; }

    [Required]
    public DateOnly NewDate { get; set; }
}

public class VaccinePageViewModel
{
    public int VaccineCount { get; set; }
    public int DueNowCount { get; set; }
    public int DueNowDoseCount { get; set; }
    public string DueNowNote { get; set; } = string.Empty;
    public int UpcomingCount { get; set; }
    public string UpcomingNote { get; set; } = string.Empty;
    public int RemindDays { get; set; } = 30;
    public IReadOnlyList<VaccineDueRowViewModel> DueNow { get; set; } = [];
    public IReadOnlyList<VaccineUpcomingRowViewModel> Upcoming { get; set; } = [];
    public IReadOnlyList<VaccineViewModel> Schedule { get; set; } = [];
    public IReadOnlyList<VaccinationLogViewModel> History { get; set; } = [];
    public IReadOnlyList<VaccinationTagHistoryRowViewModel> TagHistory { get; set; } = [];
    public IReadOnlyList<VaccinePurchaseViewModel> VaccinePurchases { get; set; } = [];
    public decimal VaccineBoughtMonthTotal { get; set; }
    public string PurchaseMonth { get; set; } = string.Empty;
    public CreateVaccineViewModel NewVaccine { get; set; } = new();
    public IReadOnlyList<string> GoatGroups { get; set; } = [];
    public IReadOnlyList<VaccineMoneyAccountViewModel> MoneyAccounts { get; set; } = [];
}

public class VaccinePurchaseViewModel
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public string DateDisplay => Date.ToString("yyyy-MM-dd");
    public string Name { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public string Unit { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string? Comment { get; set; }
    public string PaymentStatus { get; set; } = "paid";
    public decimal PaidAmount { get; set; }
    public int? AccountId { get; set; }
    public string AccountName { get; set; } = "—";
    public string? Supplier { get; set; }
    public DateOnly? DueDate { get; set; }
    public string? DueDateDisplay => DueDate?.ToString("yyyy-MM-dd");
}

public class CreateVaccinePurchaseViewModel
{
    [Required]
    public DateOnly Date { get; set; }

    [Required]
    [StringLength(200)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [Range(0, double.MaxValue)]
    public decimal Qty { get; set; }

    [Required]
    public string Unit { get; set; } = "Box";

    [Required]
    [Range(0.01, double.MaxValue)]
    public decimal Amount { get; set; }

    [StringLength(500)]
    public string? Comment { get; set; }

    [StringLength(20)]
    public string PaymentStatus { get; set; } = "paid";

    public decimal PaidAmount { get; set; }

    public int? AccountId { get; set; }

    [StringLength(200)]
    public string? Supplier { get; set; }

    public DateOnly? DueDate { get; set; }

    public bool ConfirmPossibleDuplicate { get; set; }
}

public class VaccineMoneyAccountViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public decimal Balance { get; set; }
}
