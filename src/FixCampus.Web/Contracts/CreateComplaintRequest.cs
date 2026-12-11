using System.ComponentModel.DataAnnotations;

namespace FixCampus.Web.Contracts;

public sealed class CreateComplaintRequest
{
    public const int MaxReasonLength = 1000;

    public Guid IlanId { get; set; }

    [Required(ErrorMessage = "Bildirim nedenini yazın.")]
    [StringLength(MaxReasonLength, ErrorMessage = "Bildirim nedeni en fazla 1000 karakter olabilir.")]
    public string Neden { get; set; } = string.Empty;
}
