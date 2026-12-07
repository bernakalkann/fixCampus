# Hafta 7 — Yönetim API’si (Berna Kalkan)

Yönetim işlemleri Flutter istemcisinden gelen Supabase Bearer belirteciyle
çalışır. API, profil rolünü sunucuda denetler ve öğrenci rolündeki hesaplara
`403 Forbidden` döndürür. İstemcideki yönetici ekranı kontrolü tek başına
yetkilendirme sayılmaz.

## Kategori işlemleri

| İşlem | Uç | Sonuç |
|---|---|---|
| Listeleme | `GET /api/kategoriler?tur=Sosyal` | Tüm oturumlu kullanıcılar; tür filtresi isteğe bağlıdır. |
| Ekleme | `POST /api/kategoriler` | Yönetici; `{ "ad": "Kampüs Yaşamı", "tur": "Sosyal" }`; `201`. |
| Düzenleme | `PUT /api/kategoriler/{id}` | Yönetici; aynı alanlar; `200`. |
| Silme | `DELETE /api/kategoriler/{id}` | Yönetici; yalnızca kullanılmayan kategori; `204`. |

Kategori adı 2–80 karakterdir, tür `Sosyal`, `Kayip` veya `Buluntu` olmalıdır.
Aynı türde yinelenen ad, ilanı bulunan kategorinin türünü değiştirme ve
kullanılan kategoriyi silme `409 Conflict` döndürür. İlanı olan kategorinin adı
düzenlenebilir.

## Şikâyet inceleme

| İşlem | Uç | Sonuç |
|---|---|---|
| Bekleyenleri listeleme | `GET /api/yonetim/sikayetler?durum=Bekliyor` | Yönetici; ilan, ilan sahibi, bildiren ve neden bilgileri. |
| İncelemeyi kapatma | `PUT /api/yonetim/sikayetler/{id}` | `{ "gizle": false }`; şikâyeti incelendi yapar. |
| İlanı gizleme | Aynı uç, `{ "gizle": true }` | Şikâyeti kapatır ve ilanı `Gizli` yapar. |

Sadece `Bekliyor` durumundaki kayıt incelenebilir; daha önce kapatılmış kayıt
`409 Conflict`, bulunmayan kayıt `404 Not Found` verir. İlan durumu güncellenirken
eşzamanlı değişiklik fark edilirse `409 Conflict` döner. Gizlenen ilanlar mevcut
ortak liste ve detay uçlarında görünmez.
