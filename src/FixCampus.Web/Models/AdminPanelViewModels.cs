namespace FixCampus.Web.Models;

public sealed record AdminCategoryItemViewModel(
    Guid Id,
    string Ad,
    string Tur,
    int IlanSayisi);

public sealed record AdminComplaintItemViewModel(
    Guid Id,
    Guid IlanId,
    string IlanBaslik,
    string IlanTur,
    string IlanDurum,
    string IlanSahibi,
    string BildirenAdSoyad,
    string Neden,
    string Durum,
    DateTimeOffset OlusturulmaTarihi);

public sealed class AdminPanelViewModel
{
    public int TotalVisibleListings { get; set; }
    public int ActiveSocialCount { get; set; }
    public int LostFoundCount { get; set; }
    public int HiddenListingsCount { get; set; }
    public int PendingComplaintsCount { get; set; }
    public int ReviewedComplaintsCount { get; set; }
    public int TotalCategoriesCount { get; set; }

    public string SelectedComplaintStatus { get; set; } = "Bekliyor";
    public string? SelectedCategoryTur { get; set; }

    public IReadOnlyList<AdminComplaintItemViewModel> Complaints { get; set; } = [];
    public IReadOnlyList<AdminCategoryItemViewModel> Categories { get; set; } = [];
    public string? ErrorMessage { get; set; }
}

public sealed record AdminOperationResult(
    bool Success,
    string? Message = null,
    bool IsNotFound = false,
    bool IsConflict = false);
