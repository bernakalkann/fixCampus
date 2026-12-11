namespace FixCampus.Models;

public sealed record ErrorViewModel(string Title, string Message)
{
    public static ErrorViewModel ForStatus(int status) => status switch
    {
        400 => new("İstek doğrulanamadı", "Formun süresi dolmuş olabilir. Sayfayı yeniden açıp bilgilerinizi kontrol edin."),
        401 => new("Giriş gerekli", "Oturumunuz sona ermiş olabilir. Tekrar giriş yapıp işleminizi yeniden başlatın."),
        403 => new("Erişim izniniz yok", "Bu işlem için hesabınızın yetkisi yeterli değil. İlan listesine dönebilirsiniz."),
        404 => new("Sayfa bulunamadı", "Bağlantı hatalı olabilir veya ilan yayından kaldırılmış olabilir. Güncel ilanları kontrol edin."),
        405 => new("İşlem bu bağlantıdan yapılamıyor", "İlgili sayfayı açıp işlem düğmesini kullanın."),
        409 => new("Kayıt değişti", "Güncel bilgileri kontrol edip tekrar deneyin."),
        413 => new("Dosya çok büyük", "En fazla 5 MB boyutunda tek bir JPEG, PNG veya WebP fotoğrafı seçin."),
        429 => new("Çok fazla istek gönderildi", "Bir süre bekleyip tekrar deneyin."),
        502 or 503 or 504 => new("Hizmete şu anda ulaşılamıyor", "Bağlantınızı kontrol edip biraz sonra tekrar deneyin."),
        _ => new("İşlem tamamlanamadı", "Biraz sonra tekrar deneyin. Sorun sürerse destek ekibine bildirin.")
    };
}
