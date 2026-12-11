using System.ComponentModel.DataAnnotations;
using FixCampus.Web.Contracts;

namespace FixCampus.Web.Models;

public sealed class ListingReportInput
{
    public const int MaxReasonLength = CreateComplaintRequest.MaxReasonLength;

    [Display(Name = "Bildirim nedeni")]
    [Required(ErrorMessage = "Bildirim nedenini yazın.")]
    [StringLength(MaxReasonLength, ErrorMessage = "Bildirim nedeni en fazla 1000 karakter olabilir.")]
    public string Neden { get; set; } = string.Empty;
}

public sealed record ListingReportViewModel(Guid IlanId, string? Baslik, bool AlreadyReported = false)
{
    public ListingReportInput Bildirim { get; init; } = new();
}
