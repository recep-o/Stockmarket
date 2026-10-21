# Mimari ve veri akışı

Bu belge 20 Ekim 2026 kaynak koduna göre hazırlanmıştır. Sistem bir EOD analiz ve simülasyon uygulamasıdır; canlı işlem terminali değildir.

## Katmanlar

| Proje | Sorumluluk / bağımlılıklar |
|---|---|
| Domain | Entity, enum ve ortak türler |
| Application | Domain üzerinde gösterge, scoring, strateji, backtest, paper, seans takvimi, DTO ve servis arayüzleri; EF sorgu arayüzlerine de bağımlıdır |
| Infrastructure | EF DbContext ve iki migration seti, BIST HTTP/ZIP/CSV import, Redis, JWT ve bildirim sağlayıcıları |
| API | Controller, auth, CORS, limiter, sağlık kontrolleri, ayrı migration komutu ve açık admin bootstrap |
| Worker | BackgroundService; seans sonrası import, uzlaştırma, tarama, auto-trade ve raporlama |
| frontend | Next.js App Router, React client ekranları, typed API istemcisi ve lightweight-charts |

Uygulama servis tabanlıdır; Hangfire, CQRS message bus, refresh-token servisi, websocket bildirimleri veya çalışan AI servisi bulunduğu varsayılmaz. Redis bir emir kuyruğu değildir. Bildirimler API üzerinden sorgulanır; Telegram isteğe bağlıdır.

```mermaid
flowchart LR
  BIST[Resmî günlük ZIP] --> Import[İndir / doğrula / import]
  Import --> DB[(SQLite veya SQL Server)]
  Worker[Worker + seans takvimi] --> Import
  Worker --> Scan[Gösterge / strateji / sinyal]
  Scan --> DB
  Worker --> Paper[Önceden kayıtlı paper emirlerini uzlaştır]
  Paper --> DB
  UI[Next.js] --> Proxy[Nginx]
  Proxy --> API[ASP.NET API]
  API --> DB
  API --> Cache[Redis / memory cache]
```

## Zamansal doğruluk

Seans kimliği `DateOnly`, günlük fiyat barı seans tarihinin UTC gece yarısıdır. Seans açılış/yayım saatleri Europe/Istanbul takviminden UTC'ye çevrilir. 2026 tatil/yarım günler gömülüdür; yeni yıllar yapılandırılmalıdır.

Worker son yayımlanmış seansı bulur; restart sırasında başarılı heartbeat'i yükler. Güncel import yoksa tarama/ileri emir hattını durdurur. Kesintiden kalan önceden taahhütlü emirleri hedef seansları için tarih sırasıyla uzlaştırır. Geçmişe yeni emir üretmez. Genel tarihçe boşlukları admin backfill ile kapatılır; worker tüm eksik yılları kendiliğinden doldurmaz.

Forward OPEN, önceden sabitlenmiş miktar ve hedef günle EOD'de muhasebeleştirilir. `CreatedAt < targetOpen`, `FilledAt >= publication`; `FilledAt` gerçek çalışma anı, `ExecutedSessionDate` hedef seans. Bu bir gecikmeli kâğıt simülasyonudur. Manuel paper emirleri en son bilinen günlük kapanış fiyatını kullanır.

Backtest yalnızca önceki barın sinyaliyle sonraki mevcut bar açılışında giriş yapar. Tahsis hesabı açılış fiyatlarını kullanır; günün kapanışını giriş büyüklüğüne sızdırmaz. 220 önceki bar warm-up için yüklenir. Her sembol kendi son barında kapatılır. Günlük OHLC içinde iki eşik birden görülürse stop önceliklidir. Güncel aktif evren ve otomatik düzeltilmeyen seriler nedeniyle survivorship/corporate-action riskleri devam eder.

## Kalıcılık ve izolasyon

`ProviderSpecificMigrationsAssembly`, aynı DbContext'in SQLite ve SQL Server namespace'lerini ayırır. Her sağlayıcının snapshot ve migration'ları korunur. Yeni nullable `BacktestRun.UserId`, eski sahipliği bilinmeyen sonuçları kullanıcılara açmadan izolasyon sağlar.

Paper hesaplarında nakit ve emir durumu concurrency token'dır. Tek SaveChanges transaction'ı stale yazmayı reddeder; API 409 döner. ClientOrderId aynı portföyde aynı payload için tekrar kullanılabilir; farklı miktar/sembol/yön reddedilir. Otomatik emir ID'si deterministiktir. Birden çok worker için dağıtık lider seçimi yoktur; operasyonel öneri tek worker'dır.

Import kimliği `(Provider, SessionDate, Sha256)` unique'dir; bar anahtarı sembol/timeframe/timestamp'tir. Revision transaction'ı fiyatları, önceki current durumunu, snapshot geçersizliğini ve etkilenen pending emir iptalini birlikte işler. Sonradan gelen geçmiş veriler sonraki gösterge seed'lerini geçersiz kılar. Tamamlanmış paper işlemleri geçmişe dönük sessizce yeniden yazılmaz.

Backfill job DB'de ilerleme saklar; yürütücü API sürecindedir. Pause/resume/cancel desteklenir. API yeniden başladığında kalıcı işler lease süresi sonunda otomatik devralınır; force-revision seçimi korunur. Checkpoint sonraki tarihi gösterir; cached import yeni eklenen bar sayısına eklenmez.

## Güvenlik ve operasyon sınırları

JWT doğrulama issuer/audience/signature/lifetime kontrolleri yapar. Üretimde en az 32 byte benzersiz key gerekir. Yönetici bootstrap açık CLI komutudur; var olan admin varsa reddedilir. API rol/sahiplik kontrolleri asıl güvenlik sınırıdır; istemci görünürlüğü tek başına yetkilendirme değildir.

JWT tarayıcıda HttpOnly çerezdedir; localStorage yalnızca gizli olmayan oturum işareti tutar. Hesap aktifliği, rol ve token sürümü her istekte doğrulanır. Anonim limiter IP'ye, kimliği doğrulanmış limiter kullanıcıya göre 120/dakika çalışır. Nginx arkasında anonim istemciler proxy IP bütçesini paylaşır; trusted-proxy ayarı deploy ortamına göre ayrıca tasarlanmalıdır.

Readiness, DB/cache/veri/worker kontrollerini içerir; liveness yalnızca host yaşamını belirtir. `200 /health/live` yeterli tarihçe veya doğru sinyal üretilmesini kanıtlamaz. Büyük evrenin yük/performance ve çoklu instance kesinti testleri tamamlanmış değildir.


## 21 Ekim dayanıklılık ve oturum güncellemesi

API BackfillDispatcher, DB'deki Pending/Running kuyruğunu yenilenen ExecutionLease altında tüketir. ForceRevisionCheck ve sonraki tarih kalıcıdır; importer ayrı context kullanır. Worker ve manuel scanner aynı timeframe lease'ini paylaşır. Worker lease aldıktan sonra başarılı heartbeat'i tekrar sorgular. Lease TTL 2 dakika, yenileme TTL/3; renewal kaybı iş token'ını iptal eder. Kalıcı emir idempotency/concurrency kontrolleri korunur. Bu düzen çok bölge konsensüs veya sonsuz process-pause altında tam exactly-once iddiası taşımaz.

Tarayıcı HttpOnly/Secure/SameSite Strict cookie kullanır; custom header ve açık CORS origins CSRF sınırıdır. User.TokenVersion, aktiflik ve rol her istekte doğrulanır. Logout token version'ı artırır. Bearer API istemcileri desteklenir. Portföy owner/kind unique index ilk oluşturma yarışını arbitre eder.

Üretim migration ayrı süreçtir; runtime SQL hesabı DML yetkilidir. TLS overlay ve ayrı DB restore kontrol betiği DEPLOYMENT'te belgelenmiştir. Tarihçe importu güncel evreni geçmişe taşımaz; kapsam yüzdesi istenen aralığı kullanır. Kurumsal işlem kodları, önceki fiyatlar eşit olsa bile ham seride inceleme uyarısı üretir; otomatik fiyat düzeltmesi uygulanmaz.
