# EOD ileri test işletim kılavuzu

## İcra modelinin kesin tanımı

Kaynak günlük kapanıştan sonra yayımlanan resmî BIST bültenidir. Emir fiyatı **T+1 OPENING PRICE** alanıdır; T+1 kapanış veya ağırlıklı ortalama fiyatı değildir. Açılış fiyatı ancak T+1 bülteninde öğrenildiği için işlem açılış anında yapılmış gibi kaydedilmez.

1. T bülteni indirilir ve doğrulanır.
2. T kapanışına dayalı karar, miktar ve T+1 hedef seansı T+1 açılışından **önce** kaydedilir.
3. Açılışta servis gelecekteki bülteni kullanarak fill üretmez.
4. T+1 bülteni geldikten sonra önceden kaydedilmiş emir, resmî OPEN ile muhasebeleştirilir. Gerçek mutabakat anı `FilledAt`/`ExecutedAt`, hedef gün `ExecutedSessionDate` alanına yazılır.
5. Açılıştan sonra oluşturulmuş emir iptal edilir. Askıya alınmış veya geçerli açılışı olmayan hedef gün emri expire olur; T+2'ye taşınmaz. Nakit/pozisyon yetersizliği iptal üretir.

Bu model gerçek zamanlı veya gerçek para icrası değildir; gecikmeli kâğıt simülasyonudur. Gerçek zamanlı alım satım yapılabilirliği/kârlılık iddiası taşımaz.

## Günlük akış (Europe/Istanbul)

| Aşama | Normal gün | Yarım gün |
|---|---|---|
| Yapılandırılmış seans açılışı | 10:00 | 10:00 |
| Yayım bekleme eşiği | 18:25 | 13:25 |
| Worker kontrolü | 15 saniyelik scheduler; HTTP retry sağlayıcının NextAttemptAt değerine tabidir | Aynı |
| Sinyal ve sonraki açılışa emir | Başarılı import/uzlaştırma sonrası | Aynı |

Yayım eşiği gerçek yayın garantisi değildir. 429 `Retry-After`, yayımlanmama ve servis kesintisi farklı retry kararları üretir. Health endpoint'i, import/fetch attempt ve worker heartbeat kayıtları birlikte incelenir. 2026 dışı resmî tatiller deploy öncesinde güncellenmelidir.

## Giriş ve çıkış koşulları

Forward hesap kullanıcıya özeldir; manuel portföyden ayrıdır ve manuel emir kabul etmez. Giriş için aktif evrende en az %95 günlük bar kapsaması, hisse başına 220 günlük tarihçe, taze veri, BUY/STRONG_BUY sinyali, likidite (>100 bin adet, >10 milyon TL), corporate-action uyarısı bulunmaması gerekir. En fazla 10 açık/pending alış ve pozisyon başına en fazla %10 tahsis uygulanır.

%3 kayıp eşiği **başlangıç bakiyesine göredir**, günlük resetlenen zarar limiti değildir. Çıkışlar alış kapılarından önce değerlendirilir: kapanış stop altında veya target üstündeyse sonraki açılışa satış önceden kaydedilir. İntraday high/low sırası ileri testte tahmin edilmez. Komisyon alış maliyetine eklenir; satış P&L'sinde yeniden iki kez çıkarılmaz. Zararlı kapanmış işlem yoksa profit factor null/“—”; holding süresi gerçek eşleşmiş miktarların FIFO sürelerinden hesaplanır.

## İlk yükleme ve geçmiş veri

Önce [DEPLOYMENT](DEPLOYMENT.md) ile boş production DB ve admin oluşturun. Demo fiyat DB'sini ileri testte kullanmayın. Yönetici token'ıyla:

```bash
curl -X POST http://localhost:5000/api/admin/market-data/import-session   -H "Authorization: Bearer $BIST_ADMIN_TOKEN" -H 'Content-Type: application/json'   -d '{"sessionDate":"2026-10-16","force":false}'

curl -X POST http://localhost:5000/api/admin/market-data/backfill   -H "Authorization: Bearer $BIST_ADMIN_TOKEN" -H 'Content-Type: application/json'   -d '{"startDate":"2026-10-14","endDate":"2026-10-16","forceRevisionCheck":false}'
```

Alternatif `/admin/backfill` ekranıdır. İş ID'siyle GET `.../backfill/{id}`, POST `.../{id}/pause`, `resume`, `cancel` kullanılır. Pause/resume son kaydedilen sonraki tarihten devam eder. API restart sonrasında Running/Pending işler kalıcı checkpoint üzerinden otomatik devralınır; force-revision seçimi korunur. Ani süreç kaybında lease süresi yaklaşık 2 dakikadır. Ağ istekleri sıralı ve aralarında en az 2 saniyedir.

Coverage: GET `/api/admin/market-data/coverage`; hisse boşlukları: `/coverage/{symbol}/gaps`. 242 seanslık tarihçe yüklemesi tamamlandı; en az 220 bar hazır olma durumunu hisse bazında kontrol edin ve kurumsal işlem uyarılarını inceleyin. Daha eski yıllar için takvim ve kaynak URL erişimini ayrıca doğrulayın.

## Restart ve olay müdahalesi

- Worker API migration'ları bitince aynı DB ile başlatılır. Başarılı heartbeat varsa aynı seansı tekrar taramaz. Son yayımlanmış seansa yetişir; geçmişe yeni emir oluşturmaz.
- Kesinti öncesinden kalan pending emirler kendi hedef gününün bülteniyle, tarih sırasıyla uzlaştırılır. Genel tarihçe boşlukları için backfill gerekir.
- Revision yeni SHA ile işlenir. Eski snapshot/sinyaller geçersiz, bu sinyallere bağlı pending emirler iptal edilir. Önceden tamamlanmış işlemler yeniden yazılmaz; araştırma sonuçları yeniden çalıştırılmalıdır.
- Corporate-action uyarısı otomatik fiyat düzeltmesi yapıldığı anlamına gelmez. KAP/kurumsal işlem kontrolü ve seri değerlendirmesi gerektirir.
- Telegram göndermek için gerçek kullanıcı/config bilgileri gerekir. Denetimde dış mesaj gönderimi sınanmadı. `SimulationMode` mesaj teslimi kanıtı değildir.

## Doğrulama ve sınırlar

21 Ekim kontrolü:243 resmî seans,147642 bar,631 aktif hisse,588 aktif hissede>=220 bar ve duplicate anahtar0.250 hisse için320 kurumsal işlem uyarısı inceleme bekler. Gap sınıfları, SIGKILL sonrası backfill devamı, SQL kesintisi ve iki worker sonuçları [FINAL_SYSTEM_AUDIT](FINAL_SYSTEM_AUDIT.md) içindedir. Bu sonuçlar gerçek uzun dönem forward getirisi veya borsa icrası kanıtı değildir.
