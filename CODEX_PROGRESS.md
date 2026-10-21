# Codex çalışma kaydı

Son güncelleme: **21 Ekim 2026**. Kullanıcı talimatı: canlı hedef henüz yok; yerelde kalan düzeltmeleri tamamla ve dağıtım yapılandırmasını hazır bırak. Kod, yerel runtime ve dağıtım hazırlığı tamamlandı. Son uygulama commit'i `e883b6f` için CI **6/6 PASS**: https://github.com/recep-ui/Stockmarket/actions/runs/39590107379 . Genel üretim veya gerçek para işlemi onayı yok.

## Amaç ve mevcut bağlam

BIST resmî Daily bülteninden analiz, scanner, backtest ve sanal işlem üreten mevcut .NET 10 / Next.js 16 uygulaması. EF SQLite/SQL Server, Redis, ayrı worker ve Nginx. Repo `/workspace/Stockmarket`, branch `fix/full-system-audit-production-readiness`, PR https://github.com/recep-ui/Stockmarket/pull/1 . Başlangıç main `dcdc397f8ec3569ef564eff370a8075229fa0af1`; önceki teslim HEAD `5ac82cf124c2b68edecec08e1b106e74f7e10f7b`.

Önceki kaynak ve kullanıcı çalışması korundu. Reset/clean veya volume silme yapılmadı. Eski konuşmaların erişilemeyen bölümleri hakkında varsayım yapılmadı. Güncel HEAD/çalışma farkı için `git status`, `git log -3`, `git diff --stat` kullanın.

## Önceki tamamlanan işler

`0f9a5d2`, `0461469`, `0337f08`, `1fc26ec`: ownership, EOD causality, muhasebe, warm-up, ADX/RSI, gerçek import/retry/revision, frontend auth/chart/form, stale snapshot/sinyal onarımları.
`0767e6d`, `cd72dcd`, `8cf460f`, `531dbdc`, `2477224`, `73a2496`: Docker/CI, checksum doğrulamalı Gitleaks, gerçek SQL cascade-path migration hatası, SDK katman boyutu, SQL CI restore ve ASP.NET worker runtime.
Önceki CI 6/6 PASS: https://github.com/recep-ui/Stockmarket/actions/runs/39407636860 . Bu sonuç yeni kodun CI sonucu yerine kullanılmaz.

## Bu devam oturumunda tamamlanan kod

- Backfill Task.Run yerine DB Pending/Running kuyruğu ve hosted dispatcher. ForceRevisionCheck kalıcı; sonraki tarih checkpoint'i, ayrı import context, pause/cancel durumunu ezmeyen atomik güncellemeler.
- Yenilenen DB lease; worker ve manuel API scan aynı timeframe kilidini paylaşır. Worker kilitten sonra heartbeat'i yeniden okur. Lease kaybı/TTL iş token'ını iptal eder.
- User/kind unique portfolio index ve eşzamanlı ilk oluşturma yarışı yönetimi.
- HttpOnly/Secure/SameSite Strict browser cookie, custom-header/CORS kontrolü, per-request aktiflik/rol/token-version denetimi; logout eski oturumları iptal eder. localStorage JWT kaldırıldı.
- Nullable CAGR: decimal(10,4) dışı/aşırı kısa sonuçta null, tam kayıpta -100. Overflow regression testleri.
- Tarihçe importu isim/LastSeen bilgisini geriye taşımaz; tarihsel-only semboller güncel aktif evreni bozmaz. Son bülten aktif üyeliği belirler.
- Coverage istenen aralığı sayar; sorgular toplu gruplanır. Admin API hataları boş sonuç veya “eksik yok” diye gösterilmez.
- Kurumsal işlem kodu önceki fiyat eşit olsa da uyarı üretir. Replay/reconcile idempotent. Yalnızca adjusted-close değiştiren güvensiz seçenek yerine AutomaticAdjustmentEnabled=true açık hata verir.
- `--reconcile-market-data` eski metadata/eksik kurumsal işlem uyarılarını kaynak stats'tan onarır; fiyat veya emir değiştirmez.
- SQLite/SQL Server migration'ları. EF aynı adlı snapshot'ı yanlış dosyaya yazdı; generated ve eski içerikler `/workspace/.audit/snapshot-generation-backup` altında korundu, sağlayıcıya özgü sınıf/dosya adlarıyla düzeltildi. İlk otomatik onay reddi, Git farkı ve yedek kanıtıyla çözüldü.
- Ayrı `--migrate-only` / Compose migration servisi; runtime SQL hesabı `bistquant_app` DML-only. Yerel TLS overlay, sertifika üretme ve güvenli ayrı DB restore kontrol betikleri.
- Upstream braces fix yok: SHA doğrulamalı 128 nesting sınırı postinstall yaması + normal/aşırı desen testi. npm dev advisory kaydı gizlenmedi.

## Son doğrulama

- Son .NET regresyon: **193 geçti (3 Domain + 109 Application + 81 Integration), 0 başarısız/atlandı**. Ayrı resmî fixture: **1 geçti**.
- SQLite/SQL Server model check: fark yok. Gerçek SQL mevcut DB yükseltmesi: **9 migration**.
- SQL runtime hesabı: sysadmin=0, SELECT/INSERT=1, ALTER/CREATE TABLE=0. Yeni API bu hesapla başladı.
- Son üç Dockerfile build PASS. Son production frontend konteyneri + ayrı demo API: **4 Playwright geçti, 13.4 saniye**; cookie özellikleri ve admin 403 hata görünürlüğü dahil.
- ESM düzeltmesi dahil son frontend imajı `sha256:8cc2df54deed8d6b7f1901dd993adcdca5edc4eb73eb73e034ddcd07d8181953` yeniden derlendi ve yerel stack'te çalışıyor. Önceki disk doluluğu yalnızca kullanılmayan builder cache temizliğiyle çözüldü; DB/storage volume'leri korundu. Yeniden oluşturma sonrası CA/hostname doğrulamalı TLS: login HTTP200, readiness Healthy; diskte4.8GB boş alan.
- Typecheck/build PASS; lint 0 hata / 79 uyarı. NuGet ve npm runtime audit temiz. npm dev 5 high, geçici mitigation mevcut.
- TLS CA/hostname doğrulaması, Secure/HttpOnly/Strict cookie, custom-header eksikliğinde401 PASS.
- Gerçek SQL'de 16 eşzamanlı ilk portföy isteği → tek portföy PASS. İki eşzamanlı scan →200/409, **628 taranan sembol**.
- Son backup COPY_ONLY/CHECKSUM + VERIFYONLY + ayrı DB RESTORE + CHECKDB PASS:147642 bar/9migration. Kaynak DB değiştirilmedi.
- API SIGKILL sonrası25cached seans otomatik tamamlandı;0 hata/0 yeni bar. SQL stop live200/ready503, restart ready200.
- Ayrı gerçek SQL DB'sinde iki worker →1 toplam/1 başarılı heartbeat,627bar,duplicate0. Test worker container'ları kaldırıldı; test DB korundu.
- Gerçek THYAO 1–20Ekim backtest Completed/0trade; bu kârlılık kanıtı değildir.
- Temel kod commit'i: `a3f2ade`.

## Gerçek veri durumu

Backfill #2: 2025-11-03–2026-10-19, 242 seans; 238 tamamlandı, 4 cached skip, 0 hata, 144504 yeni bar. Ardından worker 20 Ekim'i de ithal etti.
Son SQL: **243 seans, 147642 bar, 631 güncel aktif hisse, 588 aktif hissede >=220 bar, duplicate anahtar0**. Tarihsel toplam669symbol korunur.
Tam aralık coverage %95.97, 6178 eksik symbol-session: 5423 ilk gözlenen bülten öncesi,289 suspended,466 no-trade. Kaynak bültenler içinde başka missing-OHLC sınıfı tespit edilmedi; ilk gözlem resmî IPO tarihi olduğu varsayılmaz.
**320 kurumsal işlem uyarısı /250 hisse** inceleme için korunur. Uyarılar otomatik onaylanmadı, ham fiyatlar değiştirilmedi. Gerçek uzun süreli forward getiri/fill gözlemi henüz yok.

## Teslim ve sonraki oturum

- Yerel runtime kontrolleri tamamlandı; `runtime-final-success.json` ve `two-workers-success.json` mevcut.
- `a3f2ade`: temel kod; `1a2bacf`: TLS/least-privilege/restore/deployment belgeleri; `e883b6f`: CommonJS lint hatası için ESM postinstall ve TLS overlay CI config kontrolü.
- 21 Ekim ilk yeni CI koşusu frontend'de postinstall dosyasındaki require-import lint hatasını yakaladı. ESM düzeltmesi sonrası temiz `npm ci` ve lint yeniden doğrulandı. `e883b6f` CI koşusu **39590107379: backend, frontend, browser, EF integrity, SQL migration ve secret/vulnerability işleri 6/6 başarılı**. Belge güncellemeleri dahil güncel branch için https://github.com/recep-ui/Stockmarket/pull/1/checks kullanılmalıdır.
- Onboarding install/start taslağı yeni cookie/TLS/migration kurallarıyla kaydedildi; mevcut ağ/repo üyeliği korundu. **Taslak kaydı publish değildir**; ortam ayarlarında incele/kaydet ve publish gerekir.
- Yeni oturumda tamamlanan bu işleri tekrarlama: önce git status/progress/PRchecks ve yerel readiness'i doğrula. Sonraki ayrı çalışma kullanıcı canlı hedefi seçerse dış domain/sertifika/secret entegrasyonu; aksi halde kurumsal işlem incelemesi ve zaman içinde forward gözlemidir.

## Teknik kararlar ve bilinen sınırlar

Daily EOD T+1 emir açılıştan önce kaydedilir, hedef bülten sonrası OPEN ile gecikmeli muhasebeleştirilir. FilledAt gerçek zamandır. Forward close-stop/target sonraki açılışa çıkar; backtest OHLC modeli farklıdır. %3 gate başlangıç bakiyesine göredir.
Kurumsal işlem adjustment/survivor bias ve resmî takvim güncellemesi araştırma sınırlarıdır. 2026 takvimi dışında yeni yıl kuralları doğrulanmalıdır. Lease UTC saat senkronizasyonuna bağlıdır; uzun process-pause/çok bölge konsensüs veya kapsamlı HA sertifikasyonu iddia edilmez. Windows, gerçek Telegram, bütün UI dalları ve uzun dönem forward gözlemi NOT TESTED. Canlı hedef/domain yok; public sertifika ve dış deployment yapılmadı.

## Ortam ve devam talimatları

`source /workspace/.setup/activate.sh`; .NET IPC mutex için desteklenen `require_escalated`. npm cache `/workspace/.setup/npm`, Chromium `/usr/bin/chromium`. Frontend değişikliklerinde `frontend/AGENTS.md` ve uygun Next docs okunur.

Yerel gerçek stack: Compose project `bistquant-audit`, `docker-compose.prod.yml` + `/workspace/.audit/compose.override.json` + `docker-compose.tls.yml`, TLS gateway localhost8443. Sertifika `/workspace/.audit/tls/fullchain.pem`; TLS doğrulamasını kapatmayın. API/worker/frontend imaj tag'leri `bistquant-audit-*:remaining`. E2E gateway127.0.0.1:8089 ayrı demo API5005'e gider; gerçek SQL API ile karıştırmayın.

`/workspace/.audit/compose.env`, `runtime-env.json` credential içerir; **çıktıya/Git'e eklemeyin**. Loglar, testDB'leri ve kanıtlar bu ortamda kalır; başka ortamda varlığı garanti değildir. Kaynak DB ve bülten volume'leri korunmuştur. Silinenler yalnızca tamamlanmış eski uygulama test container/imajları ve kullanılmayan build cache'dir.

Docker çağrıları managed unix socket'e gider; inherited endpoint/context/TLS seçicileri temizlenir, proxy/auth config korunur. `BUILDX_CONFIG=/workspace/.setup/buildx`; CA build secret `proxy_ca`; API/worker runtime host CA read-only mount +SSL_CERT_FILE. 32GB VFS ortamında build'leri sırala ve her build sonrası kullanılmayan builder cache'i temizle. DB/storage volume silerek alan açma. Süreçlerin sonraki oturumda sürdüğünü varsayma; git ve readiness ile doğrula.
