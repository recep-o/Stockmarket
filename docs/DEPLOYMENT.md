# Kurulum, dağıtım ve bakım

20 Ekim 2026 denetimi: yerel SQLite API ve worker, gerçek BIST importu, frontend üretim derlemesi ve tarayıcı akışları çalıştırıldı. Son devam oturumunda Microsoft imaj erişimi çalıştı; SQL Server migration, tam Compose, gerçek import, paper emir ve yeniden başlatma doğrulandı. Windows adımları yapılandırma tarifidir; Windows üzerinde çalıştırılmış sayılmaz. Üretim kararı için [denetim raporunu](FINAL_SYSTEM_AUDIT.md) okuyun.

## Gereksinimler ve yerel Windows kurulumu

.NET 10 SDK, Node 22+, Git; Docker için Compose v2 ve SQL Server'a yeterli bellek. PowerShell'de repo kökünden:

```powershell
dotnet restore BistQuant.slnx
dotnet build BistQuant.slnx -c Release
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:DatabaseProvider = "Sqlite"
$env:ConnectionStrings__SqliteConnection = "Data Source=$PWD/bistquant-demo.db;Cache=Shared;Default Timeout=30;"
$env:ConnectionStrings__Redis = ""
dotnet run --project src/BistQuant.API -c Release --no-build --no-launch-profile --urls http://localhost:5000
```

Başka terminalde `cd frontend; npm ci; npm run dev`. Development API demo hesap/fiyat oluşturur; bu DB resmî üretim/ileri test DB'sinden ayrı tutulmalıdır. Üretim frontend'i Nginx ile aynı origin `/api` üzerinden çalışır. Nginx olmadan yerel production frontend testi için build anında `NEXT_PUBLIC_API_URL=http://localhost:5000/api` verilir; `NEXT_PUBLIC_*` değişkenleri runtime'da yeniden yazılmaz.

## Gerekli yapılandırma

| Değişken | Açıklama |
|---|---|
| `ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT` | API / worker için Production veya Development |
| `DatabaseProvider` | `Sqlite` veya `SqlServer`; API ve worker aynı sağlayıcıyı kullanmalı |
| `ConnectionStrings__SqliteConnection` | API ve worker için aynı mutlak SQLite dosya yolu |
| `ConnectionStrings__DefaultConnection` | SQL Server bağlantısı; gerçek credential'ı secret/env ile verin |
| `ConnectionStrings__Redis` | İsteğe bağlı Redis; boşsa memory cache |
| `Redis__Required` | Cache yokluğunun readiness hatası olması isteniyorsa true |
| `Jwt__Key` | Production için benzersiz, en az 32 byte rastgele değer |
| `Jwt__Issuer`, `Jwt__Audience` | API JWT doğrulamasıyla eşleşmeli |
| `Cors__AllowedOrigins__0` | Ayrı origin istemcisi varsa açık origin; wildcard kullanmayın |
| `BistBulletin__StoragePath` | API/worker yazabilir ve ortak bülten dizini |
| `BistBulletin__AutomaticDownloadEnabled` | Resmî arşiv erişimi açık/kapalı |
| `BootstrapAdmin__Email`, `BootstrapAdmin__Password` | Yalnızca tek kullanımlık yönetici oluşturma; parola en az 16 karakter, büyük/küçük harf ve rakam |
| `Telegram__BotToken`, `Telegram__DefaultChatId` | İsteğe bağlı; gerçek mesaj gönderimi bu denetimde yapılmadı |

Shell history ve loglara gerçek credential yazmayın. Secret manager veya gizli giriş kullanın; `.env` Git dışında tutulur. `.env.example` değerleri yalnızca Compose şema kontrolü için örnektir; üretimde aynen kullanılmaz.

## Boş Production SQLite ve ilk yönetici

Linux örneği; secret değerlerinin mevcut süreç ortamında güvenli olarak sağlandığı varsayılır:

```bash
export ASPNETCORE_ENVIRONMENT=Production
export DatabaseProvider=Sqlite
export ConnectionStrings__SqliteConnection='Data Source=/absolute/path/bistquant-official.db;Cache=Shared;Default Timeout=30;'
export ConnectionStrings__Redis=''
export BistBulletin__StoragePath=/absolute/path/marketdata
# Jwt__Key, BootstrapAdmin__Email ve BootstrapAdmin__Password secret kaynağından sağlanır.
dotnet run --project src/BistQuant.API -c Release --no-launch-profile -- --bootstrap-admin
unset BootstrapAdmin__Email BootstrapAdmin__Password
dotnet run --project src/BistQuant.API -c Release --no-build --no-launch-profile --urls http://localhost:5000
```

Bootstrap migration'ları uygular, ilk admin'i transaction içinde oluşturur ve HTTP host açmadan çıkar. Admin zaten varsa tekrar çalıştırma reddedilir; var olan bir kullanıcının rolü sessizce yükseltilmez. Production, demo kullanıcı/fiyat üretmez. Başlangıçta boş BIST market kaydı ilk resmî import sırasında oluşturulur.

## SQL Server ve migration'lar

`DatabaseProvider=SqlServer` ile API startup migration uygular. Önce yedek alın; tek API migration uygulayıcısı çalıştırın, sonra worker ve diğer API instance'larını açın. SQL Server uygulama kullanıcısına kalıcı `sa` yerine gerekli en az yetkileri veren ayrı login oluşturmak önerilir; mevcut Compose başlangıç kolaylığı için `sa` kullanmaktadır.

```bash
dotnet tool install --global dotnet-ef --version 10.0.11
dotnet ef migrations has-pending-model-changes --project src/BistQuant.Infrastructure --startup-project src/BistQuant.API
EF_PROVIDER=sqlserver dotnet ef migrations has-pending-model-changes --project src/BistQuant.Infrastructure --startup-project src/BistQuant.API
```

Design-time factory `EF_PROVIDER` ile sağlayıcıyı seçer ve ilgili `ConnectionStrings__...` env değerini okur. `database update` öncesinde hedef bağlantıyı mutlaka doğrulayın. Her sağlayıcının migration/snapshot dosyası ayrıdır; eski migration'ları silmeyin. EF scaffolder iki snapshot bulunan assembly'de yanlış dosyayı güncelleyebilir: namespace/path diff'ini inceleyin ve iki model check'i de çalıştırın.

## Docker

```bash
cp .env.example .env
# .env içindeki DB parolası ve JWT key için benzersiz değerler sağlayın.
docker compose --env-file .env config --quiet
docker compose --env-file .env -f docker-compose.prod.yml config --quiet
docker compose --env-file .env -f docker-compose.prod.yml up -d --build
```

Varsayılan dış port yalnızca Nginx HTTP 80'dir (`NGINX_PORT` ile değiştirilebilir). Veritabanı, Redis, API ve frontend host'a açılmaz. **443 dinleyicisi/TLS sertifikası hazır değildir**; dış TLS gateway veya gerçek Nginx TLS yapılandırmasını ayrıca kurun. Worker API liveness healthcheck geçtikten sonra başlar. Liveness migration'ın bittiğini gösterir; piyasa verisi readiness'ini garanti etmez.

İlk admin için, API imajı ve DB hazırken secret ortam değişkenlerini yalnızca tek komuta aktarın:

```bash
docker compose --env-file .env -f docker-compose.prod.yml run --rm \
  -e BootstrapAdmin__Email -e BootstrapAdmin__Password bistquant-api --bootstrap-admin
```

API/worker `app`, frontend `node` kullanıcısıyla çalışır. Eski bind-mount dizinleriniz varsa bu kullanıcılara yazma yetkisi verin. Bültenler `bist_market_data`, DB `mssql_data` volume'ünde kalır. `docker compose down -v` veri siler; güncelleme için kullanmayın.

Yönetilen cloud proxy'si CA gerektiriyorsa Docker build'de mevcut CA bundle'ı **secret mount** olarak `proxy_ca` adıyla geçirin; CA veya credential'ı imaja kopyalamayın. Örnek:

```bash
BUILDX_CONFIG=/workspace/.setup/buildx docker build \
  --secret id=proxy_ca,src=/etc/ssl/certs/ca-certificates.crt \
  -f frontend/Dockerfile -t bistquant-frontend frontend
```

Proxy isteyen API/worker runtime için de doğrulanmış CA trust/env gerekir. TLS doğrulamasını kapatmayın. İlk MCR erişim engeli sonraki oturumda kalktı. API, worker ve frontend imajları build edilip tam SQL Server Compose çalıştırıldı. Cloud runtime için host CA bundle read-only mount edildi ve API/worker üzerinde SSL_CERT_FILE bu dosyaya yöneltildi. Worker, Infrastructure bağımlılığı nedeniyle Microsoft.AspNetCore.App gerektirir; tabanı aspnet:10.0 olmalıdır. VFS depolamalı 32 GB ortamda build cache diski doldurabildiği için imajlar sırayla build edildi; kullanılmayan build cache temizlendi. Volume veya DB silinmedi.

## İlk veri ve worker

Yöneticiyle `/admin/backfill` ekranını veya [runbook API'lerini](FORWARD_TEST_RUNBOOK.md) kullanın. Önce kısa aralığı, ardından gereken gerçek tarihçeyi yükleyin. API'nin `success` zarfı tek başına import başarısı değildir; `data.status`, accepted/bar sayıları ve import hatasını inceleyin. Forward giriş için en az 220 günlük bar gerekir.

Worker'ı ayrı terminalde, API'yle aynı mutlak DB/storage yolu ile başlatın:

```bash
DOTNET_ENVIRONMENT=Production DatabaseProvider=Sqlite \
ConnectionStrings__SqliteConnection='Data Source=/absolute/path/bistquant-official.db;Cache=Shared;Default Timeout=30;' \
ConnectionStrings__Redis='' BistBulletin__StoragePath=/absolute/path/marketdata \
dotnet run --project src/BistQuant.Worker -c Release --no-launch-profile
```

## Sağlık, sorun giderme ve yedekleme

- `/health/live`: host çalışıyor. `/health/ready`: DB, cache, veri ve worker kriterleri; eksiklikte 503. `/health` degraded için 200 dönebilir.
- İlk gün boş grafik/işlemsiz forward normal olabilir; imports, tarihçe, continuity warning, freshness ve heartbeat kontrol edin. Sahte heartbeat eklemeyin veya gate kapatmayın.
- 401: tekrar giriş; 403: rol/sahiplik; 409: stale işlem, bakiyeyi yeniden okuyup aynı idempotency anahtarıyla kontrollü tekrar; 429: limiter penceresini bekleyin.
- Geliştirmede `127.0.0.1` asset engeli için Next `allowedDevOrigins`; uzak preview origin'i ortamınıza göre açıkça ekleyin. Development server'ı genel internete güvenlik sınırı olmadan açmayın.
- SQLite için tutarlı backup API/SQLite backup komutunu kullanın veya API/worker'ı durdurup DB+WAL state'ini güvenli kopyalayın. SQL Server için `BACKUP DATABASE` ve test edilmiş restore prosedürü gerekir.
- Güncelleme öncesi DB ve bülten volume yedeği, release image/commit kaydı alın. Migration sonrası rollback her zaman otomatik değildir; yeni kolon ekleyen migration'lar bile önce staging'de uygulanmalıdır.
- .NET günlükleri döndürülür; Docker log büyümesini deployment log-driver limitleriyle yönetin. Çoklu worker, yük ve SQL bağlantı kesinti testleri bu raporda tamamlanmış değildir.

SQL Server error 1785 onarımı: PaperTrades → PaperOrders ilişkisi SQL Server üzerinde NO ACTION kullanır. İlk kurulumun ilerleyebilmesi için eski uygulanamayan FinalHardeningUpdates adımı düzeltildi; RestrictPaperOrderTradeDeletion migration'ı mevcut DB'leri aynı kurala getirir. SQLite SET NULL davranışı korunur. İlişkili trade varken SQL Server'da order silme işlemi açıkça yönetilmelidir.
