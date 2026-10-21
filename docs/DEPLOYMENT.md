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
dotnet run --project src/BistQuant.API -c Release --no-launch-profile -- --migrate-only
dotnet run --project src/BistQuant.API -c Release --no-build --no-launch-profile -- --bootstrap-admin
unset BootstrapAdmin__Email BootstrapAdmin__Password
dotnet run --project src/BistQuant.API -c Release --no-build --no-launch-profile --urls http://localhost:5000
```

Migration komutu şemayı uygular; bootstrap ilk admin'i transaction içinde oluşturur ve HTTP host açmadan çıkar. Admin zaten varsa tekrar çalıştırma reddedilir; var olan bir kullanıcının rolü sessizce yükseltilmez. Production, demo kullanıcı/fiyat üretmez. Başlangıçta boş BIST market kaydı ilk resmî import sırasında oluşturulur.

## SQL Server ve migration'lar

`DatabaseProvider=SqlServer` için migration ayrı `--migrate-only` sürecinde uygulanır. Önce yedek alın; migration tamamlandıktan sonra runtime servislerini başlatın. Compose API ve worker için sınırlı `bistquant_app` hesabı kullanır; ayrıntılar aşağıdadır.

```bash
dotnet tool install --global dotnet-ef --version 10.0.11
dotnet ef migrations has-pending-model-changes --project src/BistQuant.Infrastructure --startup-project src/BistQuant.API
EF_PROVIDER=sqlserver dotnet ef migrations has-pending-model-changes --project src/BistQuant.Infrastructure --startup-project src/BistQuant.API
```

Design-time factory `EF_PROVIDER` ile sağlayıcıyı seçer ve ilgili `ConnectionStrings__...` env değerini okur. `database update` öncesinde hedef bağlantıyı mutlaka doğrulayın. Her sağlayıcının migration/snapshot dosyası ayrıdır; eski migration'ları silmeyin. Snapshot sınıf ve dosya adları artık sağlayıcıya özeldir; yine namespace/path diff'ini inceleyin ve iki model check'i çalıştırın.

## Docker

```bash
cp .env.example .env
# .env içindeki DB parolası ve JWT key için benzersiz değerler sağlayın.
docker compose --env-file .env config --quiet
docker compose --env-file .env -f docker-compose.prod.yml config --quiet
docker compose --env-file .env -f docker-compose.prod.yml up -d --build
```

Varsayılan HTTP portu loopback 8080'dir (`NGINX_PORT` ile değiştirilebilir). Veritabanı, Redis, API ve frontend host'a açılmaz. Yerel TLS için aşağıdaki `docker-compose.tls.yml` adımlarını uygulayın; genel domain sertifikası ayrıca sağlanır. Worker API liveness healthcheck geçtikten sonra başlar. Liveness migration'ın bittiğini gösterir; piyasa verisi readiness'ini garanti etmez.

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

## Yerel TLS ve sınırlı SQL hesabı (20 Ekim devam oturumu)

Canlı hedef henüz seçilmedi. Yerel staging için:

```bash
cp .env.example .env
# MSSQL_SA_PASSWORD, APP_DB_PASSWORD ve JWT_KEY için farklı rastgele değerler sağlayın.
# SQL bağlantı dizesi için örnek parola üretimi: Runtime1! + openssl rand -hex 24 çıktısı.
./scripts/create-local-tls.sh
# Yerel sertifikayı işletim sistemi/tarayıcı güven deposuna açıkça ekleyin.
docker compose --env-file .env -f docker-compose.prod.yml -f docker-compose.tls.yml up -d --build
curl --cacert .local/tls/fullchain.pem https://localhost:8443/health/live
```

`bistquant-migrate`, şemayı yönetici bağlantısıyla uygular ve `bistquant_app` login'ini oluşturur/günceller. API ve worker yalnızca `SELECT/INSERT/UPDATE/DELETE` yetkili bu hesabı kullanır; runtime'da şema değiştirilmez. SQL yönetici parolası yalnızca SQL container ve tek kullanımlık migration servisinde bulunur. Üretim API'si eksik migration bulursa başlamaz. Compose dışındaki ilk kurulumda önce `--migrate-only`, sonra `--bootstrap-admin`, sonra normal host çalıştırın. Development otomatik migration davranışı korunur.

Mevcut DB'yi yükseltmeden önce şu sorgunun boş sonuç verdiğini doğrulayın; eski yinelenen portföyleri bakiyelerini incelemeden silmeyin:

```sql
SELECT UserId, IsForwardTest, COUNT(*)
FROM PaperPortfolios GROUP BY UserId, IsForwardTest HAVING COUNT(*) > 1;
```

Browser JWT'si `HttpOnly`, `SameSite=Strict`, production'da `Secure` çerezdedir. `/api` aynı HTTPS origin'den sunulur; JavaScript yalnızca oturum-var işareti tutar ve `X-Bist-Browser: 1` gönderir. `localhost` ile `127.0.0.1` host adlarını frontend/API arasında karıştırmayın. Header olmadan cookie authentication reddedilir. Bearer API istemcileri desteklenir. `/api/auth/logout` bütün eski kullanıcı oturumlarını iptal eder; devre dışı hesap ve değişen rol her istekte kontrol edilir. Eski sürüm token'ları yükseltmede yeniden giriş gerektirir.

`docker-compose.tls.yml` TLS 1.2/1.3, sertifika mount'u ve loopback 8443 sağlar. Yerel self-signed sertifika 30 günlüktür; gerçek domain seçilince güvenilir CA sertifikası, yenileme ve domain yapılandırması gerekir. `NGINX_SSL_PORT` public bind'a ancak hedef ortam kararıyla değiştirilir. HTTP-only Compose, dış güvenilir TLS gateway arkasında kullanılabilir; Secure çerezler düz HTTP'de çalışmaz.

SQL yedeğini farklı bir DB'ye geri yükleyip doğrulamak için:

```bash
python3 scripts/verify-sql-backup.py -- --env-file .env -f docker-compose.prod.yml
```

Araç `COPY_ONLY`/`CHECKSUM`, `RESTORE VERIFYONLY`, benzersiz isimli DB'ye `RESTORE`, `DBCC CHECKDB` çalıştırır; kaynak DB'yi değiştirmez. `.local/backups` dışarıya ayrıca güvenli kopyalanmalıdır. Yedek gerçek kullanıcı verisi içerir; dizin 0700, dosya 0600'dür. Test restore DB'si inceleme için korunur; adı çıktıda gösterilir. Disk/retention planını belirleyin. Bülten arşivi için `bist_market_data` volume'ünü de yedekleyin; SQL yedeği ZIP arşivlerini içermez.

Kalıcı backfill kuyruğu Pending/Running işleri otomatik devralır; seçenek ve sonraki tarih DB'dedir. Bir API aktif tüketici olur. Pause/Cancel devam eden tek seans isteğinin tamamlanmasını bekleyebilir. Ani süreç kaybından sonra lease en çok yaklaşık 2 dakikada devralınabilir; import SHA idempotency replay'i korur. Worker aynı timeframe kilidini aldıktan sonra heartbeat'i yeniden okur. Sunucu saatlerini senkron tutun. Bu kontroller uzun süreli yük/çok bölge HA sertifikasyonu yerine geçmez.

Geliştirme bağımlılığı `braces` için GHSA-vfj7-8cjw-p6xm henüz upstream'de yayımlanmış düzeltme içermez. `npm ci` postinstall, SHA-256 ile tanınan parser'a 128 seviye nesting sınırı uygular ve normal/aşırı desenleri test eder. Audit kaydı saklanır; `--ignore-scripts` kullanılırsa ayrıca `node scripts/patch-braces.mjs` çalıştırılmalıdır. Upstream sürümü çıktığında yamayı kaldırıp bağımlılığı yükseltin. Runtime npm bağımlılıkları bu zinciri içermez.

Eski sürümle yapılan tarihçe yüklemesinden sonra, API/worker duruyken şu idempotent bakım komutu çalıştırılır:

```bash
docker compose --env-file .env -f docker-compose.prod.yml run --rm --no-deps bistquant-api --reconcile-market-data
```

Komut, son başarılı bültenin kayıtlarından aktif evreni ve hisse başına en son görülme tarihini düzeltir; yüklenmiş kurumsal işlem kodları için eksik inceleme uyarılarını oluşturur. Ham fiyatları değiştirmez, uyarıları onaylamaz ve işlem üretmez. Kurumsal işlem kodu varsa önceki kapanış eşit olsa bile inceleme gerekir. `CorporateActions:AutomaticAdjustmentEnabled=true` artık desteklenmeyen yalnızca-adjusted-close işlemi yapmak yerine açık hata verir; doğrulanmış tam OHLC faktörleri olmadan bu seçeneği açmayın.
