# Hafta 8 & 9 — Temiz Kurulum, Migration, Yapılandırma ve Final Gösterimi Rehberi (Berna Kalkan)

Bu belge, **fixCampus** (ASP.NET Core MVC + Web API) projesini farklı bir bilgisayarda sıfırdan kurmak, ortak Supabase PostgreSQL şemasını ve Storage alanını hazırlamak, örnek verileri yüklemek ve 23 Aralık final gösteriminin provasını yapmak için hazırlanmıştır.

> **Güvenlik kuralı:** Hiçbir şifre, veritabanı bağlantı metni, `StorageSecretKey` veya kullanıcı parolası Git deposuna, ekran görüntülerine veya videolara eklenmez.

---

## 1. Ön Gereksinimler

- **.NET 10 SDK** (`global.json` sürümü: `10.0.100`, `latestFeature` — CI’da `10.0.113` doğrulanır)
- **Git**
- Ortak **Supabase** projesinin bağlantı bilgileri (PostgreSQL bağlantısı + Auth URL + Publishable Key + Storage Secret Key)
- İsteğe bağlı: Yerel izole PostgreSQL testi için **Docker** veya **PostgreSQL 16**

---

## 2. Sıfırdan Kurulum ve Gizli Ayarlar (`User Secrets`)

```sh
git clone https://github.com/bernakalkann/fixCampus.git
cd fixCampus
dotnet tool restore --tool-manifest dotnet-tools.json
dotnet restore fixCampus.slnx
dotnet build fixCampus.slnx --no-restore
```

Gerekli yapılandırma anahtarlarını (`UserSecretsId = fixcampus-local-development`) yerel User Secrets deposuna ekleyin:

```sh
dotnet user-secrets set "ConnectionStrings:Supabase" "Host=<HOST>;Port=<PORT>;Database=postgres;Username=<USER>;Password=<PASSWORD>;SSL Mode=VerifyFull" --project src/FixCampus.Web
dotnet user-secrets set "Supabase:Url" "https://<PROJE>.supabase.co" --project src/FixCampus.Web
dotnet user-secrets set "Supabase:PublishableKey" "<PUBLISHABLE_KEY>" --project src/FixCampus.Web
dotnet user-secrets set "Supabase:StorageSecretKey" "<STORAGE_SECRET_KEY>" --project src/FixCampus.Web
```

| Yapılandırma Adı | Ortam Değişkeni Karşılığı | Kullanım |
|---|---|---|
| `ConnectionStrings:Supabase` | `ConnectionStrings__Supabase` | EF Core / Npgsql ortak PostgreSQL bağlantısı |
| `Supabase:Url` | `Supabase__Url` | Supabase Auth & Storage proje adresi |
| `Supabase:PublishableKey` | `Supabase__PublishableKey` | Supabase Auth istekleri |
| `Supabase:StorageSecretKey` | `Supabase__StorageSecretKey` | Private `ilan-fotograflari` bucket yükleme/okuma/silme |
| `Supabase:PhotoBucket` | `Supabase__PhotoBucket` | Opsiyonel; varsayılan `ilan-fotograflari` |

### Supabase Ayarları (Gösterim Ortamı)
1. **Authentication → Providers → Email:** Gösterim ortamında *Confirm email* kapalı tutulur (hesaplar e-posta onayı beklemeden giriş yapabilir).
2. **Storage:** `ilan-fotograflari` adlı **private** bucket oluşturulur; dosya boyut sınırı **5 MiB**, izinli MIME türleri `image/jpeg`, `image/png`, `image/webp` olarak ayarlanır.

---

## 3. EF Core Migration Doğrulama ve Uygulama

```sh
dotnet ef migrations has-pending-model-changes --project src/FixCampus.Web
dotnet ef database update --project src/FixCampus.Web
```

- Ortak Supabase veritabanında migration bir kez uygulanmışsa diğer bilgisayarlarda tekrar çalıştırmak güvenlidir (uygulanmış migration’lar atlanır).
- Migration için Supabase’de doğrudan bağlantı veya **Session Pooler** kullanın (**Transaction Pooler** kullanmayın).

---

## 4. Örnek Hesap, Rol ve Final Verisi Hazırlama (Hafta 9)

1. Uygulamayı başlatın:
   ```sh
   dotnet run --project src/FixCampus.Web --launch-profile http
   ```
   - Web Portalı: `http://localhost:5168/`
   - Swagger UI: `http://localhost:5168/swagger`
   - Sağlık Kontrolü: `http://localhost:5168/api/durum`
2. Web arayüzünden **Kayıt Ol** ile en az 3 test hesabı hazır tutun: **Öğrenci 1**, **Öğrenci 2** ve **Yönetici**.
3. Supabase **Table Editor → `Profiller`** tablosunda yalnızca yönetici hesabının `Rol` sütununu `Yonetici` olarak ayarlayın (diğerleri `Ogrenci` kalır).
4. Örnek kategorileri, `[Final Demo]` ilanlarını, 1 örnek katılımı ve yönetici paneli için 1 bekleyen örnek şikâyeti yüklemek için [hafta-09-ornek-veri.sql](hafta-09-ornek-veri.sql) dosyasını Supabase **SQL Editor**’da çalıştırın (idempotenttir; mevcut kayıtları silmez veya çoğaltmaz).
5. **Örnek fotoğraflı ilan (Storage):** SQL betiği yalnızca veritabanı satırlarını ekler; final gösteriminden önce Öğrenci 1 hesabıyla Web veya Mobil arayüzden en az bir Kayıp/Buluntu ilanına örnek fotoğraf yükleyerek `ilan-fotograflari` Storage akışını hazır tutun.
6. **Swagger Bearer yetkilendirme:** `/swagger` üzerinde korumalı uçları test etmek için önce `POST /api/auth/giris` ile giriş yapın, dönen `access_token` değerini sağ üstteki **Authorize** penceresine yapıştırıp doğrulayın.

---

## 5. Otomatik Testler (Canlı Veriye Dokunmadan)

```sh
dotnet run --project tests/FixCampus.AuthChecks
dotnet run --project tests/FixCampus.AuthorizationChecks
dotnet run --project tests/FixCampus.ListingChecks
dotnet run --project tests/FixCampus.DatabaseChecks -- --model-only
```

Tek kullanımlık yerel PostgreSQL ile tam veritabanı doğrulaması (canlı Supabase’e yönlendirmeyin):

```sh
docker run --rm -d --name fixcampus-pg -e POSTGRES_DB=fixcampus_test -e POSTGRES_USER=test -e POSTGRES_PASSWORD=disposable-test-password -p 5432:5432 postgres:16
FIXCAMPUS_TEST_DATABASE="Host=localhost;Port=5432;Database=fixcampus_test;Username=test;Password=disposable-test-password" dotnet run --project tests/FixCampus.DatabaseChecks
docker stop fixcampus-pg
```

---

## 6. Final Gösterimi (23 Aralık) Prova Kontrol Listesi

- [ ] `GET /api/durum` ve `/swagger` açılıyor; Bearer Authorize ile korunan uçlar çalışıyor.
- [ ] Öğrenci 1 ile Sosyal buluşma + fotoğraflı Kayıp/Buluntu ilanı açma, düzenleme, çözüldü/aktif geçişi ve silme çalışıyor.
- [ ] Öğrenci 2 ile arama/kategori/sayfalama, Sosyal buluşmaya **Geliyorum / Geri Al**, ilanı **Bildir** (`204`, tekrarda `409`) ve `/Admin` yetki reddi (`403`) çalışıyor.
- [ ] Öğrenci 1 kendi buluşmasında katılımcı listesini görüyor; Öğrenci 2 göremiyor (`403`).
- [ ] Yönetici ile `/Admin` ve `/api/yonetim/*` üzerinden bekleyen şikâyeti kapatma, uygunsuz ilanı gizleme ve kategori ekleme/düzenleme/silme (`409` kuralları dahil) çalışıyor.
- [ ] Web’de yapılan ilan/katılım/gizleme/kategori değişiklikleri Flutter mobil uygulamasında anlık tutarlı görünüyor.
