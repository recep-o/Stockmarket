# Codex çalışma kaydı

Son güncelleme: **20 Ekim 2026 UTC**. Genel durum **KISMEN ÇALIŞIR**, üretim onayı yok. Ayrıntılı bulgu/test/sınırlar: [FINAL_SYSTEM_AUDIT](docs/FINAL_SYSTEM_AUDIT.md).

## Amaç ve geri kazanılan bağlam

BIST resmî Daily bültenlerinden analiz, tarama, backtest ve sanal işlem üreten .NET 10 API/worker + Next.js 16 uygulamasını denetlemek, onarmak ve doğrulamak. EF Core SQLite/SQL Server, isteğe bağlı Redis ve Nginx mevcut mimaridir. Gerçek para/emir kapsam dışıdır.

Başlangıç main: `dcdc397f8ec3569ef564eff370a8075229fa0af1`. Branch: `fix/full-system-audit-production-readiness`. Kullanım limiti kesintilerinden sonra aynı checkout, commit ve değişiklikler korundu. Reset/clean yapılmadı. Erişilemeyen konuşma geçmişi varsayılmadı; dosyalar/Git/loglar ve yüklenen görevle bağlam kuruldu.

## Tamamlanan işler

- `0f9a5d2`: kullanıcı/portföy/backtest izolasyonu, emir doğrulama/idempotency/concurrency, nedensel EOD zamanı, komisyon/holding muhasebesi, backtest açılış tahsisi/warm-up/son bar, ADX/RSI, JWT/bootstrap, worker catch-up ve iki sağlayıcı migration'ı.
- `0461469`: boş production DB ilk import, başarısız aynı SHA retry/rollback onarımı, gerçek chart indicator API.
- `0337f08`: frontend auth sözleşmeleri, chart cleanup, gerçek strateji formu, yüzde/TL ayrımı, auth expiry ve E2E.
- `1fc26ec`: revizyon/geçmiş import sonrası eski snapshot/sinyal/pending emir geçersizleştirme; son bar analiz kontrolü; backfill sayaç/checkpoint; desteklenmeyen manuel stop emri reddi.
- `0767e6d`: Docker artifact ownership/startup, Nginx health, CA secret, CI typecheck/audit/tarayıcı job'u.
- README, architecture, DEPLOYMENT, FORWARD_TEST_RUNBOOK gerçek davranışa göre yenilendi; FINAL_SYSTEM_AUDIT oluşturuldu.
- Cloud onboarding install/start taslağı güncellendi. Mevcut BIST domain'i korunarak `centralus.data.mcr.microsoft.com` ve `api.github.com` gereksinimleri eklendi. Taslak saved; publish yapılmadı.

## Son yarım iş ve bu oturumda tamamlananlar

Frontend Docker açılış kontrolü tamamlandı: HTTP 200. Nginx test bağlantısı düzeltildi; frontend 200 ve production API readiness Healthy.

Worker gerçek 19 Ekim bültenini işledi. Restart sonrası başarılı seans tekrarlanmadı (2 heartbeat sabit). 14–16 Ekim backfill tekrarında 3 skipped, 0 inserted, 0 failed; checkpoint 17 Ekim. Önceki karışmış Playwright logu nihai kanıt sayılmadı; production frontend konteyneri ve ayrı demo API üzerinden temiz koşu alındı.

## Son doğrulanan sonuçlar

- 19 Ekim son kaynak Release build: 0 hata / 0 uyarı.
- .NET deterministik: **177 geçti (3 Domain + 100 Application + 74 Integration), 0 başarısız/atlandı**.
- Ayrı resmî 2026-09-07 fixture: **1 geçti**, 0 başarısız/atlandı.
- İki EF sağlayıcısı model check: fark yok. SQL Server migration apply değildir.
- npm ci, typecheck, production build başarılı. Lint 0 hata / 79 uyarı.
- 20 Ekim konteyner üzerinden E2E: **4 geçti**, 0 başarısız/atlandı, 10.7 saniye.
- NuGet ve npm runtime audit sıfır; npm geliştirme araç zincirinde 5 high kalıyor.
- İki Compose config PASS. Frontend Docker build/runtime, ayrı Nginx gateway ve Redis PONG PASS.
- Gerçek production SQLite: 631 symbol, 2511 bar, 4 import, duplicate bar anahtarı 0, bootstrap admin 1. Seanslar 14, 15, 16, 19 Ekim; demo DB ayrı.
- Gerçek worker 0 sembol değerlendirdi: dört seans warm-up için yetersiz. Gerçek uzun dönem sinyal/fill/getiri doğrulanmış değildir.

## Teknik kararlar ve bilinen sorunlar

Daily EOD kaynağında T+1 emir açılıştan önce kaydedilir; hedef bülten yayımlandığında OPEN ile gecikmeli muhasebe yapılır. FilledAt gerçek zamandır. Forward stop/target kapanış kararı → sonraki açılış; backtest OHLC modeli farklıdır. %3 kayıp sınırı günlük reset değil başlangıç bakiyesidir.

Production demo seed yok; gerçek/demo DB karıştırılmaz. Corporate action adjustment kapalı; survivor bias tamamen giderilmedi. En az 220 seans gerçek tarihçe gerekli.

Çoklu worker lease/yük/kesinti testleri eksik. Backfill crash sonrası manuel pause/resume; forceRevisionCheck resume'a kalıcı taşınmıyor. Varsayılan portfolio ilk oluşturma yarışı için unique constraint yok. JWT localStorage; disable mevcut token'ı anında revoke etmez. TLS, sınırlı SQL login ve backup/restore tatbikatı üretim öncesi gerekli.

SQL Server ve .NET Docker image Microsoft CDN Forbidden nedeniyle BLOCKED. Windows, gerçek Telegram, tüm UI dalları ve uzaktaki CI NOT TESTED. Kesin açık iş listesi denetim raporunda.

## Dosyalar ve teslim

Application servis/DTO/indicator'ları, API controller/auth/bootstrap, Infrastructure import/backfill/EF/migration, Worker/scheduler, frontend auth/chart/form/metric ve testler değişti. Son düzenlenenler: Dockerfile/Compose/Nginx/CI, README, architecture, docs runbook/audit ve bu kayıt. Kesin liste: `git diff --stat dcdc397..HEAD`.

Önceki push `0461469` seviyesinde doğrulanmıştı. Son commit'lerin push/PR girişimi bu kaydın hazırlanması sırasında devam ediyordu; aşağıdaki teslim güncellemesini esas alın.

## Bir sonraki oturum için devam

1. Git status, son commit'ler ve bu dosyayı okuyun; tamamlanan onarımları tekrarlamayın. Process'ler yaşıyor varsaymayın.
2. Taslak ayarları kaydedilip publish edildiyse MCR CDN/GitHub API erişimini yeniden kontrol edin. SQL Server migration, backend image ve tam Compose staging testleri önceliklidir.
3. Gerçek 220+ seans, corporate-action/takvim kontrolleri sonrası birkaç seans forward gözlemleyin. Kısa veriyle kârlılık iddiası üretmeyin.
4. Üretim hedefi için rapordaki HA/TLS/backup/auth sınırlarını ele alın.

SDK: `source /workspace/.setup/activate.sh`. .NET NuGet mutex kısıtında desteklenen `require_escalated`; auto-review reddi bypass edilmez. npm cache `/workspace/.setup/npm`, Chromium `/usr/bin/chromium`.

Kanıt/state `/workspace/.audit` içindedir; başka ortamda bulunmayabilir. `runtime-env.json` credential içerir: **çıktıya/Git'e eklemeyin**. `official.db`/`official-marketdata` gerçek; `demo.db` sentetik. API5000 demo / API5001 production; frontend konteyner3002; gateway8088 production / 8089 demo. Bunlar kalıcı yayın değildir.

Next dev/build süreçlerini aynı `.next` üzerinde paralel çalıştırmayın. Frontend değişikliklerinde `frontend/AGENTS.md` gereği kurulu Next belgelerini okuyun.
