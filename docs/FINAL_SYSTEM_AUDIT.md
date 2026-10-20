# BIST Quant Scanner — nihai sistem denetimi

Tarih: 19–20 Ekim 2026. Karar: **KISMEN ÇALIŞIR; genel üretim onayı yok.**

Başlangıç `main`: `dcdc397f8ec3569ef564eff370a8075229fa0af1`. Çalışma branch'i: `fix/full-system-audit-production-readiness`. Önceki geliştirme korunarak mevcut mimari içinde onarımlar yapıldı. Bu rapor yalnızca çalıştırılan kontrolleri doğrulanmış sayar; geçmiş README iddiaları kanıt olarak kullanılmadı.

## 1. Amaç, mimari ve başlangıç durumu

Uygulama BIST resmî Daily bülteninden teknik analiz, tarama, strateji, backtest ve sanal işlem üretir. Gerçek borsaya emir göndermez. ASP.NET Core API, Application/Domain servisleri, EF Core Infrastructure, ayrı BackgroundService worker ve Next.js arayüzünden oluşur. SQLite geliştirme/yerel kullanım, SQL Server Compose hedefidir; Redis isteğe bağlıdır. Ayrıntı: [mimari](../architecture.md).

Başlangıçta bu bileşenler zaten vardı; proje yeniden kurulmadı. Buna karşın kullanıcı izolasyonu, EOD emir zamanı, komisyon hesabı, ilk gerçek import, UI sözleşmeleri ve grafiğin yaşam döngüsünde somut hatalar bulundu. Eski belgelerde uygulamada olmayan özellikler ve doğrulanmamış üretim iddiaları vardı. Onarımdan sonra yerel SQLite API/worker ve gerçek import çalıştı; üretim frontend konteyneri gerçek demo API ile tarayıcı testlerini geçti.

Doğrulanan araçlar: .NET SDK 10.0.402, EF Core/tool 10.0.11, Next.js 16.3.8, React 19.2.8, Playwright 1.64.1. Host Node 24.19; frontend konteyneri Node 22 Alpine. Windows komutları belgelendi ancak Windows üzerinde çalıştırılmadı.

## 2. Hatalar ve düzeltmeler

Dosyalar repo köküne göredir. PASS burada belirtilen kontrolün sonucudur; her olası dalın doğrulandığı anlamına gelmez.

| Dosya / alan | Hata ve önem | Düzeltme | Kanıt |
|---|---|---|---|
| `src/BistQuant.Application/Services/PaperTradingService.cs` | Kritik: forward portföyünde kullanıcı 1 fallback, varsayılan/forward karışması | Sahiplik zorunlu; forward ayrı; manuel forward emirleri engelli | Ownership/API ve forward testleri PASS |
| `src/BistQuant.API/Controllers/BacktestController.cs`, backtest entity/DTO | Kritik: backtest sonuçlarında kullanıcı izolasyonu | Auth, UserId, sahiplik, özel strateji kontrolü; iki sağlayıcı migration'ı | Security/ownership integration PASS |
| `src/BistQuant.Application/Services/PaperTradingService.cs` | Yüksek: geç karardan geçmiş açılışa fill; yetersiz emir doğrulama | Açılıştan önce taahhüt; yayın sonrası mutabakat; gerçek FilledAt; tam lot ve idempotency payload kontrolü; desteklenmeyen manuel StopLoss reddi | Forward/paper testleri PASS; intraday stop çalışması iddia edilmiyor |
| Aynı servis, EF portfolio/order configuration | Yüksek: komisyon, nakit ve eşzamanlı emir muhasebesi | Maliyete komisyon; CashBalance/Status concurrency token; çatışmada 409 | Accounting/concurrency testleri PASS; çoklu worker yük testi yapılmadı |
| Aynı servis | Yüksek: forward çıkış koşulları ve yanlış “daily loss” etiketi | Önceki kapanış stop/target → sonraki açılış satışı; %3 sınırının başlangıç bakiyesine göre olduğu açıklandı | Forward operasyon testleri PASS |
| `src/BistQuant.Application/Services/BacktestEngine.cs` | Kritik: açılış tahsisinde aynı günün gelecekteki kapanışı | Açılış fiyatıyla tahsis; 220 bar warm-up; eksik bar bekleme; son bar tasfiyesi | Gerçek engine üzerinde iki sembollü gelecekteki kapanış perturbation testi ve muhasebe testi PASS |
| Indicator calculator'ları | Yüksek: ADX Wilder seed hizası; düz seride RSI 100 | Wilder indeks düzeltmesi, düz RSI 50, pozitif periyot kontrolü | Referans RSI 70.46, ADX/warm-up ve causality testleri PASS |
| `src/BistQuant.Application/Services/ForwardTestPerformanceService.cs`, backtest DTO | Yüksek: çift komisyon, sahte holding süresi, lossless profit factor | Kapalı işlem muhasebesi, miktar ağırlıklı FIFO süre; kayıp yoksa null profit factor | Performance/accounting testleri PASS |
| `src/BistQuant.Infrastructure/Providers/MarketData/BistDailyBulletinMarketDataProvider.cs` | Yüksek: boş production DB'de market FK hatası | İlk gerçek BIST market oluşturma | Boş production SQLite üzerinde gerçek HTTP import PASS |
| Aynı sağlayıcı | Yüksek: başarısız aynı SHA retry unique hatası, rollback tracked state | Başarısız kayıt yeniden kullanımı; rollback sonrası tracker temizliği; başarılı aynı SHA skip | Regresyonlar ve tekrar import PASS |
| Aynı sağlayıcı | Yüksek: revizyon/backfill sonrası eski gösterge ve sinyaller | Etkilenen günlük snapshot'ları sil; sonraki sinyalleri supersede et; bağlı bekleyen emirleri iptal et | Revision integration testi PASS; tüm cancellation yarışları fault-injection ile sınanmadı |
| `SignalEngine.cs`, `TechnicalAnalysisService.cs` | Yüksek: yeni bar varken eski analiz/sinyal yanıtı | Son bar tarihi kontrolü ve yeniden hesap; expired/superseded sinyal filtreleri | İlgili integration suite PASS |
| Bülten sağlayıcısı | Orta: sınırsız indirme ve boş kabul edilen veri | 50 MB sınırı, streaming, timeout/dispose; sıfır kabul edilen satır reddi | HTTP/parser integration PASS |
| `src/BistQuant.Infrastructure/Services/MarketData/BistBulletinBackfillService.cs` | Orta: cached import tekrar “inserted”; resume son günü tekrar sayıyor | Aynı SHA skipped; checkpoint sonraki takvim gününe | Gerçek tekrar job: 3 skipped, 0 inserted, 0 failed |
| `src/BistQuant.Worker/Worker.cs`, scheduler | Yüksek: kesinti sonrası EOD yakalama ve mükerrer başlangıç | Son yayımlanan seans; heartbeat preload; mevcut emirleri tarih sırasıyla mutabakat | Scheduler testleri ve gerçek worker restart PASS |
| API JWT/bootstrap/middleware, `Infrastructure.csproj` | Yüksek: production varsayılan anahtar, hatalı startup ve vulnerable Pkcs | Güçlü production key şartı, fatal startup, ilk admin bootstrap; Pkcs 10.0.13 | Auth/security testleri, production bootstrap, NuGet audit PASS |
| API rate limiter | Orta: ortak proxy altında tüm authenticated kullanıcıların bütçesi ortak | Authenticated kullanıcı / anonymous IP partition | Tarayıcı akışları PASS |
| Chart history DTO/API, `frontend/src/components/charts/StockChart.tsx` | Yüksek: sahte RSI/MACD; chart double-remove ile sayfa çökmesi | Gerçek indikatör serileri ve warm-up null; cleanup ref sıfırlama | Chart API testi ve EMA toggle/gezinme E2E PASS |
| Frontend auth, Navbar, API/types, strateji formu | Yüksek: register/profile sözleşmesi yanlış; boş strateji rules; 401 toparlanmıyor | displayName/flat auth DTO, gerçek giriş kuralı, expired auth temizliği; bildirim okundu kaydı | 4 E2E senaryosu PASS |
| `frontend/src/app/backtests/page.tsx` | Yüksek: yüzdeyi TL gibi gösterme | Run sermayesi × yüzde / 100 ve ayrı yüzde gösterimi | Form üzerinden backtest metric E2E PASS |
| Dockerfile'lar, Compose, Nginx, CI | Orta: nonroot dosya okuma hatası; worker startup sırası; eksik CI tarayıcı kontrolü | Artifact ownership, API health bağımlılığı, CA secret desteği, ignore, typecheck/E2E | API/worker/frontend build, SQL Server tam Compose ve restart PASS |
| SQL Server migration/model | Kritik: PaperTrades → PaperOrders SET NULL, portfolio cascade yolu ile error 1785 | SQL Server NO ACTION; eski uygulanamayan adım + mevcut DB normalizasyon migration'ı; SQLite korundu | Gerçek SQL apply/repeat ve CI smoke PASS |
| `src/BistQuant.Worker/Dockerfile` | Yüksek: temel runtime imajında Microsoft.AspNetCore.App yok; worker başlayamıyor | aspnet:10.0 runtime tabanı | Worker SQL Server üzerinde başarılı heartbeat ve restart PASS |
| CI security | Gitleaks action işi başarısız; ayrıntılı log erişimi engelliydi | Checksum doğrulamalı resmî Gitleaks CLI ile tam geçmiş taraması | Yerel sızıntı yok; GitHub security işi PASS |

## 3. Modül bazlı sonuç

| Modül | Sonuç | Doğrulanan kapsam / sınır |
|---|---|---|
| Frontend | PASS | Production konteyneri, 4 E2E akışı; tüm admin/form/filtre dalları değil |
| API | PASS | SQLite/SQL Server gerçek HTTP, auth/contract/integration; yük/HA testi değil |
| Database — SQLite | PASS | Migration, import, kalıcılık, duplicate kontrolü |
| Database — SQL Server | PASS | Gerçek migration zinciri ve tekrar uygulama, import/backfill, paper/idempotency/ownership, restart; HA/kesinti yarışları değil |
| Worker | PASS | 19 Ekim bültenini işledi; restart tekrar heartbeat üretmedi; tek instance |
| Market Data | PASS | Resmî ZIP/CSV, import/retry/revision testleri, 4 gerçek seans, kısa backfill |
| Scanner | PASS | Deterministik karar/parity testleri; gerçek 4 günlük DB warm-up nedeniyle 0 sembol değerlendirdi |
| Backtest | PASS | Sentetik kontrollü serilerle causality/muhasebe ve tarayıcı formu; gerçek uzun tarihçe performansı NOT TESTED |
| Forward Testing | PASS | Zaman/ownership/accounting regresyonları; gerçek uzun dönem fill/getiri NOT TESTED |
| Paper Trading | PASS | Manuel alım/kalıcılık E2E, servis muhasebe testleri; gerçek emir yok |
| Authentication | PASS | Kayıt/login/expired token, ownership/roller, production bootstrap; token revocation sınırı aşağıda |
| Docker tam Compose | PASS | Ayrı yerel test volume'leri; SQL Server + Redis + API + worker + frontend + Nginx; TLS/public production dağıtımı değil |
| CI | PASS | Backend, frontend, browser, EF model, gerçek SQL migration ve Gitleaks: 6 iş geçti |
| Telegram / Windows | NOT TESTED | Gerçek mesaj gönderilmedi; Windows üzerinde çalıştırılmadı |

## 4. Testler ve çalıştırma kanıtı

20 Ekim SQL düzeltmesi dahil son kaynak üzerinde Release build: **0 hata, 0 uyarı**. Deterministik testler **177 geçti, 0 başarısız, 0 atlandı**: Domain 3, Application 100, Integration 74. Resmî fixture ayrı koşuda **1 geçti, 0 başarısız, 0 atlandı**.

```bash
source /workspace/.setup/activate.sh
dotnet restore BistQuant.slnx
dotnet build BistQuant.slnx -c Release --no-restore
dotnet test BistQuant.slnx -c Release --no-build --filter 'Category!=OfficialSmokeTest'
BIST_OFFICIAL_BULLETIN_SAMPLE_PATH=/workspace/.audit/official-thb202609071.zip \
  dotnet test tests/BistQuant.IntegrationTests -c Release --no-build --filter 'Category=OfficialSmokeTest'
dotnet list BistQuant.slnx package --vulnerable --include-transitive
dotnet ef migrations has-pending-model-changes --project src/BistQuant.Infrastructure --startup-project src/BistQuant.API
EF_PROVIDER=sqlserver dotnet ef migrations has-pending-model-changes --project src/BistQuant.Infrastructure --startup-project src/BistQuant.API
```

İki EF model kontrolünde fark yok. Bu kontrol SQL Server'a bağlanıp migration uygulamaz. NuGet vulnerability sonucu sıfır.

Frontend: `npm ci`, `npm run lint`, `npm run typecheck`, `npm run build` başarılı. Lint **0 hata / 79 uyarı**. `npm audit --omit=dev`: sıfır; tam audit: geliştirme araç zincirinde braces/micromatch/fast-glob/Next ESLint üzerinden **5 high**, kullanılabilir fix bildirilmedi.

20 Ekim tek, temiz E2E koşusu:

```bash
cd frontend
CHROMIUM_PATH=/usr/bin/chromium E2E_BASE_URL=http://127.0.0.1:8089 \
  npm run test:e2e -- --output=/workspace/.audit/e2e-final-artifacts
```

**4 geçti, 0 başarısız, 0 atlandı; 10.7 saniye.** Nginx → production frontend konteyneri ve ayrı Development/demo API kullanıldı. Kayıt/gezinme/chart toggle/watchlist/manuel emir kalıcılığı, yanlış/expired auth, mobil login, strateji/backtest/in-app alarm kapsandı. Önceki karışmış tarayıcı logu nihai kanıt olarak kullanılmadı. Development ve production Next süreçleri aynı `.next` çıktısı üzerinde paralel çalıştırılmamalı.

Her iki Compose dosyasında `.env.example` ile `config --quiet` geçti. Frontend imajı BuildKit CA secret ile build edildi, `node` kullanıcısıyla HTTP 200 verdi. Ayrı Nginx gateway frontend 200 ve API `/health/ready` Healthy verdi; Redis PONG. Bu ilk kontrol host API ileydi. Aşağıdaki son kontrol ayrıca tam SQL Server Compose üzerinde yapıldı.

### Resmî veri

16 Ekim ZIP: 268666 byte, SHA256 `6b54bdfd7a60bac38e8151ca2ec4eb6e321de36809123a5cf0d719d310d39f24`; CSV 2244228 byte. 631 kabul edilen hisse satırı, 10450 dışlanan satır (uygun olmayan enstrümanlar dahil), 628 günlük bar. İkinci force import aynı kaydı döndürdü.

| Seans | Bar sayısı |
|---|---:|
| 2026-10-14 | 628 |
| 2026-10-15 | 627 |
| 2026-10-16 | 628 |
| 2026-10-19 | 628 |
| Toplam | 2511 |

Production SQLite: 1 market, 631 symbol, 4 import, 0 duplicate `(SymbolId, Timeframe, Timestamp)`, 1 bootstrap admin. Demo DB ayrıdır. 16 Ekim ASELS O/H/L/C: 347 / 348.25 / 334.75 / 340.25; hacim 38813398. THYAO: 273 / 274.75 / 270.75 / 273.5; hacim 26398761. 7 Eylül fixture ayrıca sabit ASELS/THYAO referanslarını doğruladı.

14–16 Ekim ilk gerçek backfill tamamlandı. Son kodla tekrar job #2: **Completed, 3 skipped, 0 inserted, 0 failed**, checkpoint 17 Ekim. 20 Ekim worker 19 Ekim bültenini işleyerek ikinci başarılı heartbeat'i yazdı. Restart sonrasında heartbeat sayısı 2 kaldı. Veri yalnızca 4 seans olduğundan taranabilir sembol sayısı 0; bu başarılı boru hattı çalışması gerçek forward kârlılık kanıtı değildir.

Yerel kanıtlar `/workspace/.audit` altındadır: `release-tests.log`, `official-smoke-final.log`, `build-final.log`, `model-sqlite.log`, `model-sqlserver.log`, `e2e-container-final.log`, `database-evidence-final.json`, `backfill-repeat.json`, `worker-resumed.log`, `worker-restart.log`. Bu dizin Git'e dahil değildir ve başka ortamda bulunmayabilir. Yerel credential/DB dosyaları paylaşılmamalıdır.

## Son Docker / SQL Server doğrulaması (20 Ekim)

Önceki registry erişim hatası sonraki oturumda tekrarlanmadı. SQL Server 2022 indirildi. VFS builder'da disk ve katman hazırlama sorunları için restore/publish tek SDK katmanına alındı; kullanılmayan cache temizlendi. API, worker ve frontend kaynak Dockerfile'larından build edildi. SQL Server'da gerçek migration error 1785 ve worker'da eksik ASP.NET runtime bulundu ve düzeltildi.

`docker-compose.prod.yml`, cloud CA mount/SSL_CERT_FILE ve yerel imaj/container adları için repo dışı override ile başlatıldı. Gateway yalnızca loopback 8090'a bağlandı. SQL Server, Redis, API, worker, frontend ve Nginx birlikte çalıştı. Secret'lar repo dışı test env dosyasındadır. Bu test üretim ortamına yayın değildir.

- Sekiz SQL Server migration uygulandı; FK `NO_ACTION`. GitHub'da boş SQL Server'a tüm zincir ve ikinci no-op uygulama geçti.
- Production admin bootstrap PASS. 19 Ekim resmî import: 628 bar; force tekrar aynı import ID. 14–16 Ekim backfill: 3 tamamlandı, 1883 yeni bar, 0 hata.
- SQL Server toplamı: 631 symbol, 2511 bar, 4 import, 0 duplicate bar anahtarı.
- Aynı ClientOrderId iki kez gönderildi: 1 paper trade ve 1 hisselik pozisyon. Başka kullanıcının pozisyon erişimi 403.
- Worker başarılı Daily heartbeat oluşturdu; warm-up eksikliği nedeniyle 0 sembol değerlendirdi.
- SQL Server, API ve worker yeniden başlatıldı. 2511 bar, 1 trade, 4 import ve **1 başarılı heartbeat** korundu; tarama tekrarlanmadı. Frontend HTTP 200; API `/health/ready` 200 Healthy.
- `2477224` CI koşusu: [6 iş PASS](https://github.com/recep-ui/Stockmarket/actions/runs/39406725351). Önceki SQL CI job'undaki eksik restore adımı düzeltildi. Eski Gitleaks action yerine resmî CLI checksum doğrulamasıyla çalıştırılır; tarama devre dışı bırakılmadı.

Kanıtlar: `/workspace/.audit/sql-runtime-evidence.json`, `sql-migration-apply.log`, `sql-database-evidence.log`, `stack-restart.log`, `sql-after-restart.log`, `docker-api-sql-fix.log`, `docker-worker-runtime-fix.log`, `tests-sql-fix.log`, `build-sql-fix.log`. Model-check PASS tek başına SQL runtime kanıtı değildi; bu iki hata gerçek container çalıştırılarak bulundu.

## 5. Git teslimi ve kurulum

- `0f9a5d2`: kullanıcı izolasyonu, EOD emir modeli, muhasebe, indikatörler, migration'lar ve regresyonlar.
- `0461469`: ilk import/retry ve gerçek chart indicator API.
- `0337f08`: frontend auth/form/chart/metric onarımları ve tarayıcı testleri.
- `1fc26ec`: tarihçe geçersizleştirme, güncel analiz, backfill checkpoint/sayaç.
- `0767e6d`: Docker ownership/startup ve CI kontrolleri.
- `c3a7055`: ilk nihai rapor; `cd72dcd`: doğrudan Gitleaks CLI; `8cf460f`: SQL cascade düzeltmesi ve gerçek migration CI; `531dbdc`: VFS build katmanları; `2477224`: SQL CI restore; `73a2496`: worker ASP.NET runtime.
- Dokümantasyon teslim commit'i bu raporu ve `CODEX_PROGRESS.md` dosyasını içerir; kesin son SHA için `git log -1` kullanın.

Git HTTPS proxy ile branch push doğrulandı; [PR #1](https://github.com/recep-ui/Stockmarket/pull/1) açık. Önceki GitHub erişim engeli sonraki oturumda kalktı. Güncel teslim ve commit kaydı [CODEX_PROGRESS](../CODEX_PROGRESS.md) içindedir.

Kurulum ve komutlar: [README](../README.md), [DEPLOYMENT](DEPLOYMENT.md), [FORWARD_TEST_RUNBOOK](FORWARD_TEST_RUNBOOK.md). Cloud için SDK aktivasyonu `/workspace/.setup/activate.sh`; sonraki ortamda süreçler yeniden başlatılmalıdır. Onboarding install/start taslağı güncellendi; mevcut `www.borsaistanbul.com` kuralı korunup `centralus.data.mcr.microsoft.com` ve `api.github.com` erişim gereksinimleri eklendi. Taslağın kaydedilmesi ağ politikasını uygulamaz veya ortamı yayımlamaz; ayarlarda incele/kaydet ve publish gerekir.

## 6. Açık işler ve üretim kararı

1. **Dağıtım kapsamı:** yerel izole SQL Server Compose doğrulandı. Gerçek hedef sunucudaki ağ, sertifika, kaynak limitleri ve yedek geri yükleme işlemleri ayrıca doğrulanmalı; buradaki test dış üretim yayını değildir.
2. **Gerçek tarihçe:** en az 220 seans yüklenip coverage, missing-session ve corporate-action incelemesi tamamlanmalı. 4 günlük yükleme uzun dönem veri doğruluğunu veya forward performansını ispatlamaz.
3. **Fiyat/model sınırları:** otomatik corporate-action adjustment kapalı; backtest survivor bias tamamen giderilmedi. Forward OPEN fill slippage/likidite modeli değildir. EOD stop/target ile backtest OHLC stop modeli farklıdır. Aşırı kısa/yüksek getirili aralıklarda annualized-return sayısal sınırları ayrıca test edilmelidir.
4. **İşletim dayanıklılığı:** çoklu worker lease yok; yüksek eşzamanlılık ve bağlantı kesintileri sınanmadı. Backfill process içinde çalışır; crash sonrası Running job için manuel pause/resume gerekir. `forceRevisionCheck` resume'a kalıcı taşınmaz. Varsayılan portfolio ilk oluşturma yarışı için DB unique constraint bulunmaması açık bir HA riskidir.
5. **Güvenlik/deployment:** TLS gateway hazır değil; Compose `sa` yerine sınırlı uygulama login'i, backup/restore tatbikatı ve secret yönetimi gerekir. JWT localStorage'dadır; kullanıcı disable edildiğinde mevcut token anında revoke olmaz. Runtime paket audit'i temizdir; geliştirme zincirindeki 5 high ve 79 lint uyarısı kalır.
6. **Kapsam:** bütün UI hata/filtre/admin dalları, gerçek Telegram, Windows, yük/HA, uzun süreli forward sonuçları doğrulanmadı. Bunlar için PASS verilmedi.

Yerel geliştirme ve kontrollü araştırma/sanal işlem için doğrulanmış bir temel vardır. **Genel internete açık, gözetimsiz üretim kullanımı için güvenli olduğu henüz söylenemez.** Öncelik yeterli resmî tarihçe, TLS/secret/backup ve dayanıklılık kontrolleridir. Bu sistem gerçek para işlem altyapısı olarak onaylanmamıştır.
