if (args.Contains("--help"))
{
    Console.WriteLine("Kullanım: dotnet run --project tests/FixCampus.LiveChecks -- [http://127.0.0.1:5168] [--swagger-only | --full]");
    Console.WriteLine("--swagger-only  Hesap kullanmadan durum ve Swagger denetimi yapar.");
    Console.WriteLine("Varsayılan      İki öğrenciyle profil, arama, sayfalama, ilan, katılım, durum ve şikâyet akışını dener.");
    Console.WriteLine("--full          Ayrıca fotoğraf, yönetici şikâyet incelemesi ve kategori CRUD işlemlerini dener.");
    return;
}

var options = args.Where(x => x.StartsWith('-')).ToArray();
var addresses = args.Where(x => !x.StartsWith('-')).ToArray();
if (options.Length > 1 || options.Any(x => x is not ("--swagger-only" or "--full")) || addresses.Length > 1)
    throw new ArgumentException("Geçersiz seçenek. Kullanım için --help yazın.");
var address = addresses.FirstOrDefault() ?? "http://127.0.0.1:5168";
if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || !uri.IsLoopback || uri.Scheme != "http" ||
    uri.UserInfo.Length != 0 || uri.PathAndQuery != "/" || uri.Fragment.Length != 0)
    throw new InvalidOperationException("Bu kontrol yalnızca yerel HTTP uygulaması içindir.");

using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false })
{
    BaseAddress = uri, Timeout = TimeSpan.FromSeconds(30)
};
var checks = new LiveApiChecks(http);
await checks.CheckSwaggerAsync();
if (args.Contains("--swagger-only")) return;

var full = args.Contains("--full");
Console.WriteLine(full
    ? "Tam kontrol için iki öğrenci, bir yönetici test hesabı ve Storage bağlantısı gerekir."
    : "İki öğrenci test hesabı gerekir. Fotoğraf ve yönetici işlemleri için --full kullanın.");
Console.WriteLine("İlk öğrencinin adı geçici olarak değiştirilip geri yüklenir. Yalnızca test hesapları kullanın.");
Console.WriteLine("Şifreler ve tokenlar kaydedilmez. İşlem bitene kadar terminali kapatmayın.");
await checks.RunAsync(ReadAccount, full);

static (string Email, string Password) ReadAccount(string account)
{
    Console.Write($"{account} test hesabı e-posta: ");
    var email = Console.ReadLine()?.Trim() ?? "";
    Console.Write("Şifre (ekranda görünmez): ");
    return (email, Password());
}

static string Password()
{
    if (Console.IsInputRedirected) throw new InvalidOperationException("Şifre girişi için normal Terminal kullanın.");
    var chars = new List<char>();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace) { if (chars.Count > 0) chars.RemoveAt(chars.Count - 1); }
        else if (!char.IsControl(key.KeyChar)) chars.Add(key.KeyChar);
    }
    Console.WriteLine();
    return new string(chars.ToArray());
}
