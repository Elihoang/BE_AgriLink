using AgriLink_DH.Core.Services;
using Quartz;

namespace AgriLink_DH.Api.Jobs;

/// <summary>
/// Quartz.NET background job tự động cào giá cà phê/hồ tiêu từ chocaphe.vn
/// và đẩy vào Redis vào khung giờ 9h - 10h30 sáng (giờ Việt Nam) mỗi ngày.
/// Nhờ đó người dùng truy cập sẽ đọc ngay từ Redis mà không phải chờ cào web.
/// </summary>
[DisallowConcurrentExecution]
public class CoffeePriceCrawlJob : IJob
{
    public const string JobName = nameof(CoffeePriceCrawlJob);
    public const string OnlyIfCacheEmptyKey = "OnlyIfCacheEmpty";

    private readonly MarketPriceService _marketPriceService;
    private readonly ILogger<CoffeePriceCrawlJob> _logger;

    public CoffeePriceCrawlJob(
        MarketPriceService marketPriceService,
        ILogger<CoffeePriceCrawlJob> logger)
    {
        _marketPriceService = marketPriceService;
        _logger = logger;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        var onlyIfCacheEmpty = context.MergedJobDataMap.ContainsKey(OnlyIfCacheEmptyKey)
                               && context.MergedJobDataMap.GetBoolean(OnlyIfCacheEmptyKey);

        if (onlyIfCacheEmpty && await _marketPriceService.HasScrapedCacheAsync())
        {
            _logger.LogInformation("[Quartz:{Job}] Redis cache already populated. Skipping startup warm-up crawl.", JobName);
            return;
        }

        _logger.LogInformation(
            "[Quartz:{Job}] Starting scheduled coffee price crawl (Trigger={Trigger}, FireTimeUtc={FireTime})",
            JobName,
            context.Trigger.Key.Name,
            context.FireTimeUtc);

        try
        {
            var result = await _marketPriceService.CrawlAndCacheScrapedPricesAsync();
            if (result != null && result.Commodities.Any())
            {
                var robusta = result.Commodities.FirstOrDefault(c => c.Code == "ROBUSTA_VN");
                _logger.LogInformation(
                    "[Quartz:{Job}] Crawl succeeded & cached to Redis. Robusta VN = {Price} VND/kg (Source={Source})",
                    JobName,
                    robusta?.CurrentPrice ?? 0,
                    robusta?.Source ?? "unknown");
            }
            else
            {
                _logger.LogWarning("[Quartz:{Job}] Crawl completed but returned empty data.", JobName);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Quartz:{Job}] Error while crawling coffee prices.", JobName);
        }
    }
}
