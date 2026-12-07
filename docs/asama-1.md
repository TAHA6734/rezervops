# Aşama 1: Uygulama v0.1 + docker compose (Dev)

Kapsam: **1a (reservations-api + Postgres + compose)**, **1b (mail-service-api + Mailpit)** ve
**1c (React frontend + nginx)** tamamlandı. Aşama 1 bitti; özet en sonda.

## Ne yaptık
- `services/reservations-api`: .NET 10 Web API, EF Core 10.0.15 + Npgsql 10.0.4, Swagger.
  Otel/oda listeleme, rezervasyon oluşturma/iptal/listeleme. Cevaplar record DTO'larla
  döner (`HotelDto`, `RoomDto`, `ReservationDto`); EF entity'leri dışarı sızmaz.
- Çakışan rezervasyon **uygulama kodunda değil, Postgres'te** engellenir: `btree_gist`
  exclusion constraint (`no_overlapping_reservations`). İhlal `23P01` hatası verir, API
  bunu HTTP 409'a çevirir. Böylece iki istek aynı anda gelse de çift rezervasyon olmaz.
- `Dockerfile` (multi-stage) ve kökte `docker-compose.yml` (postgres + api).
- Repo hazırlığı: `.gitignore`, `.env.example`, `.gitattributes`, repo-yerel `dotnet-ef` (10.0.15).

## DevOps dosyaları: ne yapıyor, neden var

### Dockerfile (videoda: Aşama 1, "uygulamayı konteynere koy")
- **Build aşaması** (SDK imajı): `csproj` ayrı kopyalanıp `dotnet restore` yapılır, sonra kaynak
  kopyalanır. Amaç katman cache'i: kod her değişir, paketler nadiren; restore katmanı cache'ten gelir.
- **Final aşaması** (`aspnet:10.0-alpine`): sadece yayınlanmış çıktı alınır. SDK ve kaynak kod
  imaja girmez, imaj küçük ve saldırı yüzeyi dar kalır.
- `USER app`: root olmayan kullanıcı; bu yüzden 1024 altı port yerine **8080** dinlenir.
- `.dockerignore`: `bin/obj/.git/.env` build bağlamına girmez, sırlar imaja sızmaz.

### docker-compose.yml (videoda: Dev ortamı, "tek komutla her şey")
- `postgres:17-alpine`: şifre/kullanıcı `.env`'den gelir (repoda yok, `.env.example` şablon).
  `pgdata` named volume: konteyner silinse de veri kalır.
- **Healthcheck + `condition: service_healthy`**: `depends_on` tek başına sadece "başladı"
  bekler, "hazır" beklemez. API, Postgres `pg_isready` verene kadar başlamaz.
- API için bağlantı dizesi ortam değişkeniyle verilir (`ConnectionStrings__Default`); host adı
  `postgres` = servis adı, compose ağında DNS ile çözülür.
- `ASPNETCORE_ENVIRONMENT: Development`: bu compose DTAP'in **D**'si. Belirtilmezse varsayılan
  Production olur (Swagger kapanır: kodda sadece Development'ta açılır).
- Portlar `127.0.0.1`'e bağlı: Postgres ve API sadece bu makineden erişilir. Compose'ta `POSTGRES_*` değişkenleri `:?` ile
  zorunlu: `.env` yoksa net bir hata verir, boş değerle sessizce ilerlemez.
- API healthcheck'i alpine'da `curl` olmadığı için busybox `wget` ile `/health`'e bakar.

## Ne gördük (çalışan stack'e karşı gerçek sonuçlar)
`docker compose ps`: `postgres` ve `reservations-api` ikisi de **healthy**.
API logunda `Hosting environment: Development`.

`GET /` **404** döner: kökte endpoint tanımlı değil, beklenen davranış (Swagger `/swagger`'da).

### Yakalanan hata: `IsFree` (tarihli arama 500 veriyordu)
Build temiz geçti, ama tarihli arama (`?checkIn=...&checkOut=...`) çalışırken **500** verdi. Sebep:
boşluk kontrolü bir C# metoduydu (`IsFree`) ve EF Core bunu SQL'e çeviremedi; çeviri hatası
derleme zamanında değil, sorgu çalışırken ortaya çıkar. Çözüm: koşulu `Where` içine satır içi yazmak
(bkz. `ApiEndpoints.cs`). Ders: "derleniyor" ≠ "çalışıyor". **Aşama 3'te CI'daki integration test
(gerçek Postgres'e karşı) bu sınıf hatayı otomatik yakalayacak.**

### Duman testi sonuçları
Not: Bu aşamada **otomatik test yoktur** (`tests/` Aşama 3/5'te gelecek). Aşağıdakiler
canlı API'ye `curl` ile atılan elle duman testidir. Test rezervasyonları sonda iptal edildi.

| # | İstek | Beklenen | Sonuç |
|---|-------|----------|-------|
| 1 | `GET /health` | 200 | 200 ✅ |
| 2 | `GET /` | 404 | 404 ✅ |
| 3 | `GET /swagger/v1/swagger.json` | 200 | 200 ✅ |
| 4 | `GET /api/cities` | 200 | 200 ✅ (Antalya, İstanbul, İzmir) |
| 5 | `GET /api/hotels` | 200 | 200 ✅ |
| 6 | `POST /api/reservations` 10–13 Mart 2027 | 201 | 201 ✅ |
| 7 | Aynı oda 12–15 Mart (çakışma) | 409 | 409 ✅ |
| 8 | Aynı oda 13–15 Mart (bitişik, çıkış=giriş günü) | 201 | 201 ✅ |
| 9 | Geçersiz e-posta | 400 | 400 ✅ |
| 10 | Çıkış ≤ giriş | 400 | 400 ✅ |
| 11 | Geçmiş tarih | 400 | 400 ✅ |
| 12 | Olmayan oda (99999) | 404 | 404 ✅ |
| 13 | `GET /api/reservations?email=...` | 200 | 200 ✅ |
| 14 | `POST /api/reservations/{id}/cancel` | 200 | 200 ✅ |
| 15 | İptalden sonra aynı tarihe yeniden rezervasyon | 201 | 201 ✅ |
| 16 | `GET /api/hotels?checkIn=2027-03-10&checkOut=2027-03-13` (oda 1 dolu) | 200, otel 1 listede | 200 ✅ (Akdeniz, Boğaz Palas, Ege Körfez) |
| 17 | `GET /api/hotels/1/rooms?checkIn=2027-03-10&checkOut=2027-03-13` | 200, oda 1 yok | 200 ✅ (oda 2, 3, 4) |
| 18 | `GET /api/hotels/1/rooms` (tarihsiz) | 200, oda 1 var | 200 ✅ (oda 1–4) |
| 19 | `GET /api/rooms/1` | 200 | 200 ✅ |
| 20 | `GET /api/rooms/999` | 404 | 404 ✅ |
| 21 | `docker compose logs reservations-api` → "Hosting environment" | Development | Development ✅ |

21/21 geçti. #16: Oda 1 dolu ama Boğaz Palas'ın 2, 3, 4 numaralı odaları boş; otel "en az bir boş odası var" koşuluyla
listede kalır. Otel ancak **tüm** odaları doluysa listeden düşer. #8 ve #15 önemli: kısıt `[giriş, çıkış)` aralığı kullanıyor, bitişik tarihler
çakışma sayılmıyor ve iptal edilen rezervasyon odayı serbest bırakıyor.

## Komutlar
```powershell
Copy-Item .env.example .env          # sonra .env içindeki şifreyi değiştir
docker compose up --build            # postgres + api'yi derleyip başlatır
docker compose ps                    # healthy mi?
docker compose logs reservations-api # "Hosting environment: Development"
docker compose down                  # durdur (veri volume'da kalır); -v ile volume da silinir
```
Swagger: http://localhost:5001/swagger

## Bilerek bozma deneyi
**Ana deney: healthcheck bağımlılığını kaldır.**
1. `docker-compose.yml`'de `reservations-api > depends_on > postgres` altındaki
   `condition: service_healthy` satırını sil (geriye `postgres:` kalır, yani sadece "başlasın").
2. `docker compose down -v` (volume da gider, Postgres sıfırdan kurulur, yavaş açılır)
3. `docker compose up --build`
4. Beklenen: API, Postgres hazır olmadan başlar, migration'da bağlantı hatasıyla düşer,
   `restart: unless-stopped` yüzünden **restart döngüsüne** girer.
   `docker compose logs reservations-api` ile bağlantı reddedildi hatalarını gör.
5. Satırı geri koy, tekrar `down -v` + `up --build` → temiz açılış.
Öğrendiğin: `depends_on` tek başına "hazır" demek değildir; healthcheck şart.

**Gerçek sonuç (Taha çalıştırdı):**
- `condition: service_started` ile ilk denemede API **çökmedi**: Postgres ~2 sn'de hazır oldu, API
  yarışı şansla kazandı. Bu bir **race condition**; yavaş bir CI makinesinde çökerdi. "Bende çalışıyor"
  güvence değildir.
- **Garantili deney:** `docker compose stop postgres` + `docker compose up --no-deps reservations-api`
  → DNS hatası (`Resource temporarily unavailable`, `Program.cs:20` `Migrate`) → `exited with code 139`
  (restarting) döngüsü → Postgres başlatılınca API **kendini toparladı**.
- **Ders:** `restart` belirtiyi örter (sonunda ayağa kalkar, sorun gizli kalır); **healthcheck sorunu
  çözer** (API, bağımlılık hazır olmadan hiç başlamaz).

**Yedek deney:** API bağlantı dizesindeki şifreyi yanlış yap → Postgres healthy, API kimlik doğrulama
hatasıyla düşer. Ya da `psql` ile exclusion constraint'i düşür, çakışan iki rezervasyon at → 409 yerine
201 gelir; kısıtın neden DB'de durması gerektiğini görürsün.

## Aşama 1b: mail-service-api + Mailpit

### Ne yaptık
- `services/mail-service-api`: .NET 10 minimal API. `POST /api/mail/reservation-confirmation` (MailKit 5.0.0,
  Türkçe HTML + düz metin), `/health`, Swagger sadece Development. SMTP ayarı `Smtp__Host/Port/From`
  ortam değişkenlerinden; biri eksikse açılışta hata verir.
- `reservations-api`: rezervasyon DB'ye **başarıyla** yazılınca `MailServiceClient` (typed client,
  `IHttpClientFactory`) mail servisini çağırır. Adres `MailService__BaseUrl`, timeout 3 sn. Mail hatası
  rezervasyonu bozmaz: yine 201, `warning` log'u rezervasyon id'siyle.
- Mail içeriğini (otel, oda, gece, toplam) reservations-api hesaplar; mail servisi DB'ye dokunmaz.

### DevOps dosyaları
- **`mail-service-api/Dockerfile`:** reservations-api kalıbının aynısı (multi-stage, alpine, `USER app`, 8080).
  Tek fark: `icu-libs icu-data-full` + `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false`. Alpine aspnet imajı
  ICU'suz gelir; olmazsa `tr-TR` biçimi çalışmaz (tarih İngilizce, para `¤`). `apk add` root iken, yani
  `USER app`'ten önce yapılmalı.
- **compose `mailpit`:** `axllent/mailpit:v1.34.1` (sabit). Web arayüzü `127.0.0.1:8025`; SMTP (1025)
  **host'a açılmaz**, sadece compose ağında `mailpit:1025`. Healthcheck `/mailpit readyz`.
- **compose `mail-service-api`:** `127.0.0.1:5002`, `Smtp__Host=mailpit`, `depends_on: mailpit: service_healthy`
  (Mailpit'siz işe yaramaz, sert bağ doğru).
- **`reservations-api` mail servisine `depends_on` ile BAĞLANMADI (bilerek):** mail yumuşak bağımlılık.
  `service_healthy` yazsaydık mail/Mailpit bozukken rezervasyon API'si hiç başlamazdı; isteğe bağlı bir özellik
  çekirdek işi kilitlerdi. Bağımlılığı **çalışma anında** timeout + try/catch yönetir, başlangıç sırası değil.

### Akış
Swagger → `reservations-api:8080` → Postgres'e yaz → `http://mail-service-api:8080` (Docker DNS, servis adı;
8080 konteyner iç portu, host'taki 5002 burada geçerli değil) → MailKit → `mailpit:1025` → `localhost:8025`.

### Gerçek sonuçlar (Taha çalıştırdı)
- `docker compose up --build -d` sonrası Swagger'dan rezervasyon → Mailpit'te mail göründü:
  rezervasyon #1, Boğaz Palas, 12-15 Ocak 2027, 3 gece, ₺10.500,00. Tarih ve para tr-TR biçiminde
  (ICU düzeltmesi çalışıyor).
- Mailpit HTML Check: %94,79 (`max-width` bazı mail istemcilerinde desteklenmiyor). v0.1 için sorun değil.

### Bilerek bozma deneyleri (gerçek sonuçlar)
1. **`docker compose stop mail-service-api`:** rezervasyon #2 yine **201**; log'da "onay maili gönderilemedi"
   warning'i. Servis geri gelince yeni rezervasyonun maili geldi, **#2'nin maili hiç gelmedi** (kayıp). Durdurulmuş
   servis Docker DNS'ten düştüğü için hata anında geldi.
   **Ders:** senkron çağrıda mail kaybolur; kalıcı çözüm outbox/kuyruk.
2. **`docker compose pause mail-service-api`:** rezervasyon #6 yaklaşık **3 sn gecikmeyle 201** (timeout),
   warning loglandı. `unpause` sonrası da mail gelmedi.
   **Ders:** timeout "işlem yapılmadı" garantisi değildir (istek karşıya ulaşmış olabilir). İleride retry
   eklenirse mail servisi **idempotent** olmalı, yoksa çift mail gider.

### Komutlar
```powershell
docker compose up --build -d
docker compose ps
docker compose logs reservations-api --tail 20
docker compose stop mail-service-api      # deney 1
docker compose start mail-service-api
docker compose pause mail-service-api     # deney 2
docker compose unpause mail-service-api
```

### Hata türleri: iki ayrı davranış (denetçi bulgusundan)
| Hata türü | Örnek | Davranış | Neden |
|---|---|---|---|
| **Yapılandırma hatası** | `MailService__BaseUrl` yok/bozuk, `Smtp__From` bozuk | **Fail-fast: açılışta patla** | Yanlış ayar her istekte tekrar eder; açılışta patlarsa deploy/healthcheck hemen fark eder. Önceki hali: bozuk adres ilk rezervasyonda `UriFormatException` → 500, kayıt yok. |
| **Çalışma anı arızası** | mail servisi kapalı/yavaş, SMTP düştü | **Yumuşak bağımlılık: log + devam** | Mail isteğe bağlı bir özellik; rezervasyon yine 201, warning rezervasyon id'siyle loglanır. |

### Denetçi düzeltmeleri
- **409 log gürültüsü:** EF, 23P01 hatasını `catch`'ten *önce* iki kez Error olarak (stack trace ile) loglar:
  `Database.Command/CommandError` ve `Update/SaveChangesFailed`. Kodda yakalamak engellemez, `appsettings`'te
  `Warning` seviyesi de yetmez (kayıt zaten Error). `ConfigureWarnings(... LogLevel.Information)` ile iki olay
  Information'a indirildi. Bedel: ayar global, gerçek DB hataları da EF tarafında Information'a iner; yakalanmayan
  hatalar ASP.NET tarafında yine Error loglanır. Aşama 6 alarmları "error sayısı"na bağlanırsa 409 alarm üretmez.
- **Swagger:** handler'lar `IResult` döndürdüğü için OpenAPI kodları çıkaramıyordu (POST 201 yerine 200 görünüyordu).
  Endpoint'lere `.Produces<T>()` / `.ProducesProblem(...)` eklendi.
- **404 tutarlılığı:** `GET /api/rooms/{id}` artık boş gövde yerine ProblemDetails döner.
- **Mail servisi iptal logu:** reservations-api 3 sn'de vazgeçince mail servisi bunu "mail gönderilemedi" diye
  Error loglamıyor (`when (!ct.IsCancellationRequested)`).
- **`Smtp__From`** açılışta doğrulanır (fail-fast).

### Senkron çağrının zayıflığı ve ileride çözüm
Senkron çağrı (a) yanıta en fazla +3 sn ekler, (b) mail kaybolur (retry ve "gönderilemedi" kaydı yok),
(c) reservations-api mail servisinin adresine/sürümüne bağlıdır. **Outbox:** rezervasyonla aynı transaction'da
`outbox` satırı yaz, arka plan işçisi gönderir ve başarısızsa tekrar dener (idempotency anahtarı = rezervasyon id).
Alternatif: mesaj kuyruğu (RabbitMQ vb.). Videoda karşılığı olmadığı için şimdi araç eklenmedi.

## Aşama 1c: React frontend + nginx

### Ne yaptık
- `frontend/`: Vite + React + TypeScript + Tailwind v4 + react-router. Tüm metinler Türkçe, tarih ve fiyat
  `Intl` ile tr-TR biçiminde. Sayfalar: arama (`/`), otel detayı (`/oteller/:id`), rezervasyon formu
  (`/rezervasyon`, gece sayısı ve toplam canlı hesaplanır), onay (`/rezervasyon/:id`), Rezervasyonlarım
  (`/rezervasyonlarim`, iptal öncesi onay sorar).
- Tüm API çağrıları tek modülde (`src/api.ts`) ve **sadece göreli yol** (`/api/...`) kullanıyor. Ağ hatası
  ve 502/503/504 "Sunucuya şu an ulaşılamıyor" mesajına çevriliyor: beyaz ekran yok. Diğer hatalarda gerçek status
  korunuyor (ör. `/rezervasyon/abc` → API'nin gövdesiz 404'ü → "Rezervasyon bulunamadı"; denetçi bulgusu).
- Form hataları: 400 → mesaj ilgili alanın altına, 409 → "Bu oda seçilen tarihlerde dolu", 404 → "Oda bulunamadı".
- Geliştirme için `vite.config.ts` içinde `/api` → `http://localhost:5001` proxy'si var (`npm run dev` + hot reload).
- Tasarım İznik çinisi temalı: çini mavisi, turkuaz, nar kırmızısı ve ana sayfada 8 köşeli yıldız deseni.

### DevOps dosyaları
- **`frontend/Dockerfile` (multi-stage):** `node:24.21.0-alpine` ile `npm ci` + `npm run build` yapılır, çıktı
  `nginxinc/nginx-unprivileged:1.30.6-alpine` ile sunulur. Son imajda Node ve kaynak kod yok; nginx root değil,
  `uid=101` ile 8080'de çalışıyor. Sürümler yama düzeyinde sabit, `package-lock.json` repoda.
- **`frontend/nginx.conf`:**
  - Statik dosyalar ve SPA fallback (`try_files ... /index.html`).
  - `/assets/` 1 yıl `immutable` cache alır (dosya adları hash'li). `index.html` `no-cache`.
  - `/api/` reverse proxy ile `reservations-api:8080`'e gider. Adres değişkende tutuluyor ve
    `resolver 127.0.0.11` var, yani ad her istekte Docker DNS'e sorulur.
  - `proxy_connect_timeout 3s` (aşağıda Hata B).
- **compose `frontend` servisi:** `127.0.0.1:${FRONTEND_HOST_PORT:-3000}:8080`, healthcheck,
  **`depends_on` yok.** Site API'siz de açılmalı ve anlaşılır bir hata göstermeli. `service_healthy` olsaydı API
  bozukken site hiç kalkmazdı.

### Neden böyle (kavramlar)
- **Vite env'leri build-time:** `import.meta.env.VITE_*` derleme sırasında JS dosyasının içine metin olarak gömülür.
  API adresi böyle verilseydi her ortam (Dev/Test/Prod) için ayrı imaj derlemek gerekirdi.
- **Reverse proxy = "aynı imaj her ortamda":** frontend sadece `/api/...` bilir. İsteği nereye yönlendireceğine
  ortamın nginx'i (Aşama 4'te Kubernetes ingress) karar verir. Test edilen imajın aynısı canlıya çıkar.
- **Resolver neden gerekli:** sabit `proxy_pass http://reservations-api:8080` yazılırsa nginx adı açılışta bir kez
  çözer. API yoksa nginx hiç açılmaz (deney 2). API yeniden başlayıp IP'si değişirse nginx eski IP'ye gitmeye devam eder.

### Uçtan uca sonuçlar (gerçek)
| Kontrol | Sonuç |
|---|---|
| `docker compose up --build -d` + `ps` | 5 servis `healthy`, tüm portlar `127.0.0.1`'e bağlı |
| Ara → Boğaz Palas → Standart Oda → form (10–13 Mayıs 2027) | 201, `/rezervasyon/11` onay sayfası, 3 gece, ₺7.500,00 |
| Mailpit `localhost:8025` | "Rezervasyon onayı #11 - Boğaz Palas Otel" geldi → **Aşama 1 bitiş kriteri sağlandı** |
| Aynı oda ve tarihle tekrar rezervasyon | 409 → "Bu oda seçilen tarihlerde dolu" (tarayıcı konsolunda 409 normal) |
| Rezervasyonlarım + iptal | Onay sorduktan sonra durum "İptal edildi" oldu |
| `/oteller/1?...` doğrudan açma / yenileme | 200, sayfa açılıyor (SPA fallback) |
| `/assets/index-*.js` | `Cache-Control: public, max-age=31536000, immutable` |
| `/index.html` ve `/oteller/1` | `Cache-Control: no-cache` |
| `/assets/yok.js` | 404 (index.html'e düşmüyor) |

Ekran görüntüleri:
- [Onay sayfası, masaüstü](screenshots/1c-onay-masaustu.png)
- [Onay sayfası, mobil](screenshots/1c-onay-mobil.png)
- [Ana sayfa, mobil](screenshots/1c-ana-sayfa-mobil.png)
- [İptal edilmiş rezervasyonun onay sayfası](screenshots/1c-onay-iptal-edildi.png)

### Bilerek bozma deneyleri (gerçek sonuçlar)
**Deney 1: `docker compose stop reservations-api`, site ne gösteriyor?**
- `localhost:3000/` 200 döndü, site açıldı. `localhost:3000/api/cities` ise 502 döndü (nginx API'ye ulaşamadı).
- Arama yapınca beyaz ekran yerine form yerinde kaldı ve "Sunucuya şu an ulaşılamıyor. Lütfen biraz sonra tekrar
  deneyin." uyarısı göründü. Bu uyarı Hata B düzeltmesinden sonra 3,0 sn'de geliyor.
  [API kapalı](screenshots/1c-bozma1-api-kapali.png) · [3 sn'de uyarı](screenshots/1c-bozma1-api-kapali-timeout.png)
- `docker compose start reservations-api` sonrası sayfa yenilenmeden aynı "Otel ara" sonuç getirdi (Hata A
  düzeltmesinden sonra). [API geri geldi](screenshots/1c-bozma1-api-geri-geldi.png)

**Deney 2: resolver olmasa ne olurdu?**
- API durdurulmuşken `resolver` ve `set` satırları silindi, `proxy_pass http://reservations-api:8080;` yazıldı.
- `docker compose up -d --build frontend` sonrası log'da şu satır çıktı:
  `[emerg] host not found in upstream "reservations-api" in /etc/nginx/conf.d/default.conf:15`.
- nginx açılamadı: `localhost:3000` cevap vermedi (HTTP 000) ve `restart: unless-stopped` konteyneri 3 kez yeniden
  başlattı. **Statik site bile sunulamadı.** Sonuç: sabit upstream yazmak, `depends_on` olmasa bile frontend'i
  API'ye gizlice bağlıyor.
- `git restore frontend/nginx.conf` + API'yi başlatma sonrası iki servis de `healthy` oldu, `/` ve `/api/cities`
  200 döndü.

### Yakalanan hatalar
**Hata A: API geri gelince aynı arama tekrar çalışmıyordu (`bd03183`)**
- *Belirti:* API kapalıyken arama yapıldı, uyarı çıktı. API açıldıktan sonra aynı "Otel ara" tıklandı ama uyarı
  ekranda kaldı ve hiç istek gitmedi.
- *Kök neden:* aramayı yapan `useEffect` sadece URL parametrelerine (`city`, `checkIn`, `checkOut`) bağlıydı. Aynı
  değerlerle `setParams` URL'yi değiştirmediği için effect yeniden çalışmadı. Yani "yeniden dene" diye bir yol yoktu.
- *Düzeltme:* her gönderimde artan bir `searchCount` sayacı effect'in bağımlılıklarına eklendi.

**Hata B: API durunca istek 60 sn asılı kalıyordu (`9d23dee`)**
- *Belirti:* API durdurulduktan hemen sonra yapılan aramada 10 sn beklense de uyarı gelmedi; "Oteller aranıyor…"
  asılı kaldı (istek gitmiş, cevap bekleniyor; Hata A'da ise istek hiç gitmiyordu).
  [Hatanın ekranı](screenshots/1c-bozma1-tekrar-istek-asili.png)
- *Kök neden:* `resolver ... valid=10s` cevabı 10 sn önbellekte tutuyor. API konteyneri durunca IP'si ağdan kalkıyor,
  ama nginx önbellekteki eski IP'ye bağlanmayı deniyor. O IP'de cevap veren (bağlantıyı reddeden) kimse olmadığı için
  nginx `proxy_connect_timeout`'un varsayılanı olan **60 sn** bekliyordu. DNS yeniden sorulunca isim bulunamıyor ve
  hemen 502 dönüyor; sorun sadece bu ara pencerede.
- *Düzeltme:* `/api/` bloğuna `proxy_connect_timeout 3s`. Aynı LAN'daki konteynere bağlanmak milisaniyeler sürer,
  3 sn bol bol yeter. Ölçüm: uyarı 3,0 sn'de geldi.
- *Ders:* "bağlantı reddedildi" anında görünür, "cevap yok" ise zaman aşımına kadar bekletir. Her proxy/istemci
  çağrısında zaman aşımı bilinçli seçilmeli (1b'de mail istemcisine 3 sn vermiştik, aynı mantık).

**Onay sayfası iptali göstermiyordu (`083c016`):** sayfa `status`'u okumuyordu. İptal edilmiş rezervasyonun linki
açılınca da yeşil tik ve "alındı" yazıyordu. Artık nar kırmızısı "Bu rezervasyon iptal edildi" görünüyor ve mail
notu gizleniyor.

### Denetçi düzeltmeleri (1c)
- `api.ts`: JSON olmayan her hata "ulaşılamıyor" sayılıyordu. API'nin gövdesiz 404'ü (`/api/rooms/abc`) yüzünden
  "bulunamadı" yerine "Sunucuya ulaşılamıyor" görünüyordu. Artık sadece 502/503/504 öyle sayılıyor.
- Tekrar aramada eski uyarı "aranıyor…" ile birlikte görünüyordu; arama başında temizleniyor.
- `fieldForDetail` içindeki `'ad'` parçası çok genişti ("bulunam**ad**ı"); sadece "misafir" kaldı.
- Onay notu "gönderildi" yerine "gönderilecek" diyor: mail yumuşak bağımlılık, 201 mailin gittiğini garanti etmez.
- Rezervasyonlarım: bir oda alınamazsa tüm liste düşmüyor (`Promise.allSettled`).
- `.dockerignore`: `.env*` dışlandı (Vite `.env`'deki `VITE_*` değerlerini JS'e gömerdi).
- Ekran görüntüleri sahte misafir verisiyle yeniden çekildi (repo public).

### Komutlar
```powershell
docker compose up -d --build            # frontend imajını da derler
docker compose ps                       # 5 servis healthy
curl.exe -I http://localhost:3000/assets/<dosya>.js   # immutable başlığı
docker compose stop reservations-api    # deney 1
docker compose logs frontend            # deney 2: host not found in upstream
git restore frontend/nginx.conf         # deney 2'yi geri al
cd frontend; npm run dev                # geliştirme: http://localhost:5173, /api → 5001
```

## Aşama 1 özeti
**Ne kurduk:** tek komutla (`docker compose up --build`) ayağa kalkan 5 servislik bir Dev ortamı kurduk:
- `postgres`
- `reservations-api` (.NET 10, EF Core)
- `mail-service-api` (.NET 10, MailKit)
- `mailpit` (sahte SMTP)
- `frontend` (React + nginx)

Tarayıcıdan yapılan rezervasyon veritabanına yazılıyor ve onay maili Mailpit'e düşüyor.

**Gördüğümüz DevOps kavramları:**
- **Konteyner imajı ve multi-stage build:** derleme ortamı ile çalışma ortamı ayrı, son imaj küçük. Root olmayan
  kullanıcı kullanılıyor ve imaj sürümleri sabit.
- **Compose ile Dev ortamı:** servis adı = DNS adı. İç port ile host portu ayrı. Portlar sadece `127.0.0.1`'e
  açılıyor. Sırlar `.env` dosyasında, repoda sadece `.env.example` var.
- **Healthcheck ve `depends_on`:** "başladı" ile "hazır" aynı şey değil. Sert bağımlılık (`service_healthy`) ile
  yumuşak bağımlılık (bağlama, hatayı yönet) arasındaki seçim.
- **Fail-fast ve dayanıklılık:** yapılandırma hatası açılışta patlar. Çalışma anındaki bağımlılık hatası ise
  zaman aşımı + anlaşılır mesajla yönetilir (mail 3 sn, nginx 3 sn).
- **Reverse proxy ve "aynı imaj her ortamda":** build-time env yerine göreli yol kullanılıyor. Çalışma anında
  DNS çözümü var (resolver).
- **Cache stratejisi:** hash'li asset'ler `immutable`, giriş dosyası `no-cache`.
- **Bilerek bozma:** her alt aşamada hata kasten üretildi ve gözlendi. Yakalanan gerçek hatalar: `IsFree` 500,
  aramayı yeniden deneme yok, 60 sn proxy beklemesi.

### Henüz yok (Aşama 1 sonu)
- Otomatik test yok (CI aşamasında eklenecek).
- **Kimlik doğrulama yok (bilinçli kısayol, `shortcut:` yorumu `ApiEndpoints.cs`'te):** e-postayı bilen herkes o kişinin
  rezervasyonlarını listeler; ID'ler ardışık olduğundan herkes herkesin rezervasyonunu iptal edebilir.
  Kalıcı çözüm: rezervasyonda tahmin edilemeyen Guid iptal token'ı + kimlik doğrulama.
- **Imaj sürümleri yama düzeyinde sabit değil** (`sdk:10.0`, `aspnet:10.0-alpine`, `postgres:17-alpine`):
  Aşama 3'te tekrarlanabilir build için yama sürümü veya `@sha256` özetine sabitlenecek.
- **`/health` sadece liveness:** veritabanına bakmıyor. Aşama 4'te (Kubernetes) DB'ye bakan ayrı bir readiness
  kontrolü eklenecek.
- Sonraya bırakılanlar (denetçi önerileri): `"Active"/"Cancelled"` sabitleri, `GuestName`/`Email` uzunluk ve tarih
  aralığı sınırları, `dotnet ef` için ortam değişkeni notu, `Down` migration'ında `btree_gist`.
- **Outbox/kuyruk + idempotency yok:** mail çağrısı senkron, kaybolan mail geri gelmez (deney 1 ve 2). Çözüm yönü
  yukarıda ("Senkron çağrının zayıflığı").
- **mail-service-api'de kimlik doğrulama yok (bilinçli kısayol):** sadece compose ağı ve `127.0.0.1:5002`
  koruyor; ağdaki herkes `POST` ile istediği adrese mail attırabilir. Kalıcı çözüm: servisler arası token/mTLS.
- **SMTP TLS/auth yok (Aşama 6):** `SecureSocketOptions.None`, sadece Mailpit için. Gerçek SMTP'de TLS + kimlik gerekir.
- Sonraya bırakılanlar (1b denetçisi): e-posta regex'i çok geniş (`"<>` geçer; MimeKit reddederse mail 502 olur),
  iki serviste ayrı `ReservationMailRequest` kopyası (Aşama 5'te sözleşme testi).
- **Frontend testi yok:** `fieldForDetail`, `nights` ve hata eşlemesi elle doğrulandı. Aşama 3'te birim testi
  (Vitest), Aşama 5'te uçtan uca test (Playwright) eklenecek.
- **Frontend healthcheck sadece nginx'e bakıyor:** API kapalıyken de `healthy` görünüyor. Bu bilinçli, çünkü
  sitenin kendisi ayakta.
- **Imajlar yama düzeyinde sabit ama `@sha256` özetine sabit değil** (`node:24.21.0-alpine`,
  `nginx-unprivileged:1.30.6-alpine`). Aşama 3'te diğer imajlarla birlikte ele alınacak.
- **Yeni araç sürümleri:** TypeScript 7.0.2 (native derleyici) ve react-router 7 (güncel sürüm 8). Uyumsuzluk
  çıkarsa TS 5.x'e düşülebilir.
- **nginx güvenlik başlıkları ve gzip yok** (`X-Content-Type-Options`, `Referrer-Policy`, `X-Frame-Options`/CSP).
  Aşama 5'te OWASP ZAP ile tespit edilip eklenecek. Not: `/assets/` ve `= /index.html` bloklarının kendi
  `add_header`'ı olduğu için server seviyesindeki başlıklar oralara miras geçmez, bloklarda tekrar yazılmalı.
- **`todayIso` tarayıcının yerel saatini kullanıyor, API ise UTC+3:** Türkiye dışındaki bir kullanıcıda gün
  sınırında istemci ile sunucu farklı "bugün" görebilir. Sunucu yine 400 döner, mesaj giriş alanına düşer
  (zararsız). Çözüm: `Intl` ile `timeZone: 'Europe/Istanbul'`.
- **Geri/ileri tuşunda form alanları URL ile eşitlenmiyor** (Ana sayfa ve otel detayı): sonuçlar doğru, sadece
  alanlarda eski değer kalabiliyor. Kozmetik.
- **Fast Refresh:** `fieldForDetail` bileşen dosyasından export ediliyor. Test yazılırken ayrı dosyaya taşınacak.
- **Bozuk tarihli URL (`/?checkIn=bozuk`):** API bağlama hatasında `text/plain` 400 dönüyor, frontend genel
  "İşlem tamamlanamadı." gösteriyor. Kullanıcı takvimle bu duruma düşemez; sadece elle yazılmış URL'de olur.
- **400 gövdesinde Development hata sayfası (stack trace) dönüyor:** `ASPNETCORE_ENVIRONMENT=Development` olduğu için
  Dev'de beklenen bir durum. Aşama 4'te Prod namespace'inde bu sayfanın **kapalı** olduğu test edilecek, Aşama 5'te
  OWASP ZAP ile de kontrol edilecek (stack trace sızıntısı = bilgi ifşası).
- Küçükler: favicon yok (konsolda 404), 409 tarayıcı konsolunda "hata" olarak görünüyor (beklenen davranış).
