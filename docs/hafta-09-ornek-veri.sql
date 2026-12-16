-- Hafta 9 — Final gösterimi için tekrar çalıştırılabilir örnek veri betiği (Berna Kalkan)
-- Mevcut kullanıcıları, şifreleri veya var olan ilanları silmez/değiştirmez.
-- Ön koşul: EF Core migration uygulanmış ve Supabase üzerinde en az 2 öğrenci profili açılmış olmalıdır.

-- 1. Tüm ilan türleri için kampüs kategorileri (Türkçe büyük/küçük harf duyarsız olarak varsa atlanır)
INSERT INTO public."Kategoriler" ("Id", "Ad", "Tur")
SELECT gen_random_uuid(), v."Ad", v."Tur"
FROM (
    VALUES
        ('Genel', 'Sosyal'),
        ('Ders Çalışma', 'Sosyal'),
        ('Spor & Etkinlik', 'Sosyal'),
        ('Kahve & Sohbet', 'Sosyal'),
        ('Genel', 'Kayip'),
        ('Elektronik', 'Kayip'),
        ('Kimlik & Kart', 'Kayip'),
        ('Genel', 'Buluntu'),
        ('Elektronik', 'Buluntu'),
        ('Kitap & Defter', 'Buluntu')
) AS v("Ad", "Tur")
WHERE NOT EXISTS (
    SELECT 1
    FROM public."Kategoriler" k
    WHERE k."Tur" = v."Tur"
      AND lower(replace(replace(btrim(k."Ad"), 'İ', 'i'), 'I', 'ı')) =
          lower(replace(replace(btrim(v."Ad"), 'İ', 'i'), 'I', 'ı'))
)
ON CONFLICT ("Ad", "Tur") DO NOTHING;

-- 2. Final gösterimi için örnek ilanlar, 1 örnek katılım ve 1 örnek bekleyen şikâyet
--    (en az 2 öğrenci profili varsa ve [Final Demo] kayıtları yoksa eklenir)
DO $$
DECLARE
    v_owner uuid;
    v_participant uuid;
    v_social_cat uuid;
    v_lost_cat uuid;
    v_found_cat uuid;
    v_social_id uuid;
    v_lost_id uuid;
BEGIN
    SELECT "Id" INTO v_owner
    FROM public."Profiller"
    WHERE "Rol" = 'Ogrenci'
    ORDER BY "OlusturulmaTarihi"
    LIMIT 1;

    IF v_owner IS NULL THEN
        RAISE NOTICE 'Örnek ilan eklenmedi: Profiller tablosunda en az bir Ogrenci kaydı gerekli.';
        RETURN;
    END IF;

    SELECT "Id" INTO v_participant
    FROM public."Profiller"
    WHERE "Rol" = 'Ogrenci' AND "Id" <> v_owner
    ORDER BY "OlusturulmaTarihi"
    LIMIT 1;

    SELECT "Id" INTO v_social_cat FROM public."Kategoriler"
    WHERE "Tur" = 'Sosyal'
      AND lower(replace(replace(btrim("Ad"), 'İ', 'i'), 'I', 'ı')) = 'ders çalışma'
    LIMIT 1;
    SELECT "Id" INTO v_lost_cat FROM public."Kategoriler"
    WHERE "Tur" = 'Kayip'
      AND lower(replace(replace(btrim("Ad"), 'İ', 'i'), 'I', 'ı')) = 'elektronik'
    LIMIT 1;
    SELECT "Id" INTO v_found_cat FROM public."Kategoriler"
    WHERE "Tur" = 'Buluntu'
      AND lower(replace(replace(btrim("Ad"), 'İ', 'i'), 'I', 'ı')) = 'kitap & defter'
    LIMIT 1;

    -- Aktif gelecek tarihli Sosyal Radar buluşması
    SELECT "Id" INTO v_social_id FROM public."Ilanlar" WHERE "Baslik" = '[Final Demo] Final Haftası Kütüphane Çalışması' LIMIT 1;
    IF v_social_id IS NULL AND v_social_cat IS NOT NULL THEN
        v_social_id := gen_random_uuid();
        INSERT INTO public."Ilanlar"
            ("Id", "SahipId", "KategoriId", "Baslik", "Aciklama", "Tur", "Yer", "BulusmaTarihi", "Durum", "OlusturulmaTarihi")
        VALUES
            (v_social_id, v_owner, v_social_cat,
             '[Final Demo] Final Haftası Kütüphane Çalışması',
             'Merkez kütüphane 2. katta birlikte ders çalışıyoruz. Katılmak isteyenler Geliyorum butonuna basabilir.',
             'Sosyal', 'Merkez Kütüphane 2. Kat', NOW() + INTERVAL '5 days', 'Aktif', NOW());
    END IF;

    IF v_social_id IS NOT NULL AND v_participant IS NOT NULL THEN
        INSERT INTO public."Katilimlar" ("Id", "IlanId", "ProfilId", "KatilimTarihi")
        VALUES (gen_random_uuid(), v_social_id, v_participant, NOW())
        ON CONFLICT ("IlanId", "ProfilId") DO NOTHING;
    END IF;

    -- Aktif Kayıp Eşya ilanı
    SELECT "Id" INTO v_lost_id FROM public."Ilanlar" WHERE "Baslik" = '[Final Demo] Siyah Kablosuz Kulaklık Kayıp' LIMIT 1;
    IF v_lost_id IS NULL AND v_lost_cat IS NOT NULL THEN
        v_lost_id := gen_random_uuid();
        INSERT INTO public."Ilanlar"
            ("Id", "SahipId", "KategoriId", "Baslik", "Aciklama", "Tur", "Yer", "BulusmaTarihi", "Durum", "OlusturulmaTarihi")
        VALUES
            (v_lost_id, v_owner, v_lost_cat,
             '[Final Demo] Siyah Kablosuz Kulaklık Kayıp',
             'Mühendislik Fakültesi B Blok 104 nolu derslik civarında siyah kutulu kablosuz kulaklığımı düşürdüm.',
             'Kayip', 'Mühendislik B Blok', NULL, 'Aktif', NOW());
    END IF;

    -- Yönetici paneli final provası için 1 örnek bekleyen şikâyet (ikinci öğrenci profili varsa)
    IF v_lost_id IS NOT NULL AND v_participant IS NOT NULL THEN
        INSERT INTO public."Sikayetler" ("Id", "IlanId", "BildirenId", "Neden", "Durum", "OlusturulmaTarihi")
        VALUES (
            gen_random_uuid(),
            v_lost_id,
            v_participant,
            '[Final Demo] Yönetici paneli inceleme provası için örnek bildirim kaydı.',
            'Bekliyor',
            NOW()
        )
        ON CONFLICT ("IlanId", "BildirenId") DO NOTHING;
    END IF;

    -- Çözüldü durumundaki Buluntu Eşya ilanı
    IF NOT EXISTS (SELECT 1 FROM public."Ilanlar" WHERE "Baslik" = '[Final Demo] Algoritmalar Ders Notu Bulundu') AND v_found_cat IS NOT NULL THEN
        INSERT INTO public."Ilanlar"
            ("Id", "SahipId", "KategoriId", "Baslik", "Aciklama", "Tur", "Yer", "BulusmaTarihi", "Durum", "OlusturulmaTarihi")
        VALUES
            (gen_random_uuid(), COALESCE(v_participant, v_owner), v_found_cat,
             '[Final Demo] Algoritmalar Ders Notu Bulundu',
             'Kantin masasında unutulan spiral defter sahibine teslim edildi.',
             'Buluntu', 'Merkez Kantin', NULL, 'Cozuldu', NOW());
    END IF;
END $$;
