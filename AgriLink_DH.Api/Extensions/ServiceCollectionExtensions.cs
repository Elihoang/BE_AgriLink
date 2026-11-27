using AgriLink_DH.Api.Jobs;
using AgriLink_DH.Core.Services;
using AgriLink_DH.Domain.Interface;
using AgriLink_DH.Domain.Interface.IRepositories;
using AgriLink_DH.Infrastructure.Repositories;
using AgriLink_DH.Core.Interfaces;
using AgriLink_DH.Core.Validations;
using Quartz;

namespace AgriLink_DH.Api.Extensions;


/// Extension methods để đăng ký Dependency Injection

public static class ServiceCollectionExtensions
{
    
    /// Đăng ký các Repository
    
    public static IServiceCollection AddRepositories(this IServiceCollection services)
    {
        // Register UnitOfWork (from Infrastructure)
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        
        // Register Repositories (from Infrastructure)
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IFarmRepository, FarmRepository>();
        services.AddScoped<ICropSeasonRepository, CropSeasonRepository>();
        services.AddScoped<IWorkerRepository, WorkerRepository>();
        services.AddScoped<ITaskTypeRepository, TaskTypeRepository>();
        services.AddScoped<IDailyWorkLogRepository, DailyWorkLogRepository>();
        services.AddScoped<IWorkAssignmentRepository, WorkAssignmentRepository>();
        services.AddScoped<IWorkerAdvanceRepository, WorkerAdvanceRepository>();
        services.AddScoped<IMaterialUsageRepository, MaterialUsageRepository>();
        services.AddScoped<IHarvestSessionRepository, HarvestSessionRepository>();
        services.AddScoped<IHarvestBagDetailRepository, HarvestBagDetailRepository>();
        services.AddScoped<IFarmSaleRepository, FarmSaleRepository>();
        services.AddScoped<IWeatherLogRepository, WeatherLogRepository>();
        services.AddScoped<IUserLoginLogRepository, UserLoginLogRepository>();
        services.AddScoped<IPlantPositionRepository, PlantPositionRepository>();
        services.AddScoped<IMaterialRepository, MaterialRepository>();
        services.AddScoped<ISalaryPaymentRepository, SalaryPaymentRepository>();
        services.AddScoped<IMarketPriceRepository, MarketPriceRepository>();
        
        // Article System Repositories
        services.AddScoped<IArticleRepository, ArticleRepository>();
        services.AddScoped<IArticleCategoryRepository, ArticleCategoryRepository>();
        services.AddScoped<IArticleAuthorRepository, ArticleAuthorRepository>();
        services.AddScoped<IArticleCommentRepository, ArticleCommentRepository>();
        services.AddScoped<IArticleLikeRepository, ArticleLikeRepository>();
        
        return services;
    }

    
    /// Đăng ký các Service
    
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<ProductService>();
        services.AddScoped<AuthService>();
        services.AddScoped<FarmService>();
        services.AddScoped<CropSeasonService>();
        // Register Redis as ICacheService (interface binding)
        services.AddScoped<ICacheService, RedisService>();
        services.AddScoped<Core.Helpers.JwtHelper>();
        services.AddScoped<ITokenGenerator, Core.Helpers.JwtHelper>();
        services.AddScoped<IPasswordHasher, Core.Helpers.PasswordHasher>();
        services.AddScoped<WorkerService>();
        services.AddScoped<TaskTypeService>();
        services.AddScoped<DailyWorkLogService>();
        services.AddScoped<WorkerAdvanceService>();
        services.AddScoped<MaterialUsageService>();
        services.AddScoped<HarvestSessionService>();
        services.AddScoped<HarvestBagDetailService>();
        services.AddScoped<FarmSaleService>();
        services.AddScoped<WeatherLogService>();
        services.AddScoped<UserService>();
        services.AddScoped<PlantPositionService>();
        services.AddScoped<MaterialService>();
        
        // Weather Service - Gọi OpenWeather API
        services.AddHttpClient<WeatherService>();
        services.AddScoped<WeatherService>();
        
        // Market Price Service - Quản lý giá nông sản (Database)
        services.AddScoped<MarketPriceDbService>();
        services.AddHttpClient<MarketPriceService>();
        services.AddScoped<MarketPriceService>();
        
        // Article System Services
        services.AddScoped<ArticleService>();
        services.AddScoped<ArticleCategoryService>();
        services.AddScoped<ArticleAuthorService>();
        services.AddScoped<ArticleCommentService>();
        services.AddScoped<ArticleLikeService>();
        
        // Cloudinary - Upload ảnh
        services.AddSingleton<ICloudinaryService, CloudinaryService>();
        

        // Salary Payment and Momo Services
        services.AddScoped<SalaryPaymentService>();
        services.AddHttpClient<RealMomoService>(); // inject HttpClient qua factory
        services.AddScoped<IMomoService, RealMomoService>();

        // Diagnose AI (Roboflow)
        services.AddHttpClient(); // IHttpClientFactory cho DiagnoseController

        // Gemini AI Service
        services.AddHttpClient("Gemini");
        services.AddScoped<IAiService, GeminiAiService>();

        // Validations
        services.AddScoped<MaterialValidator>();
        services.AddScoped<ArticleCategoryValidator>();
        services.AddScoped<WorkerAdvanceValidator>();
        services.AddScoped<ArticleValidator>();
        services.AddScoped<FarmValidator>();
        services.AddScoped<CropSeasonValidator>();
        services.AddScoped<WorkerValidator>();
        services.AddScoped<TaskTypeValidator>();
        services.AddScoped<SalaryPaymentValidator>();
        services.AddScoped<ProductValidator>();
        services.AddScoped<PlantPositionValidator>();
        services.AddScoped<MaterialUsageValidator>();
        services.AddScoped<HarvestBagDetailValidator>();
        services.AddScoped<HarvestSessionValidator>();
        services.AddScoped<UserValidator>();
        services.AddScoped<MarketPriceDbValidator>();
        services.AddScoped<WeatherLogValidator>();
        services.AddScoped<ArticleAuthorValidator>();
        services.AddScoped<DailyWorkLogValidator>();
        services.AddScoped<ArticleCommentValidator>();
        services.AddScoped<ArticleLikeValidator>();
        services.AddScoped<FarmSaleValidator>();

        return services;
    }

    /// <summary>
    /// Đăng ký Quartz.NET Scheduler cho các tác vụ nền (tự động cào giá cà phê vào Redis lúc 9h-10h30 sáng)
    /// </summary>
    public static IServiceCollection AddQuartzJobs(this IServiceCollection services, IConfiguration configuration)
    {
        var cronExpression = configuration["MarketPrice:CrawlCronExpression"] ?? "0 0,30 9,10 * * ?";
        var vietnamTz = ResolveVietnamTimeZone(configuration["MarketPrice:TimeZoneId"]);

        services.AddQuartz(q =>
        {
            var jobKey = new JobKey(CoffeePriceCrawlJob.JobName, "MarketPrice");

            q.AddJob<CoffeePriceCrawlJob>(opts => opts
                .WithIdentity(jobKey)
                .WithDescription("Tự động cào giá cà phê nhân xô & hồ tiêu vào Redis lúc 9h-10h30 sáng (giờ VN)"));

            // Trigger 1: Chạy định kỳ lúc 9:00, 9:30, 10:00, 10:30 sáng mỗi ngày theo giờ Việt Nam (UTC+7)
            q.AddTrigger(opts => opts
                .ForJob(jobKey)
                .WithIdentity("CoffeePriceCrawl-DailyMorning", "MarketPrice")
                .WithCronSchedule(cronExpression, x => x
                    .InTimeZone(vietnamTz)
                    .WithMisfireHandlingInstructionFireAndProceed())
                .WithDescription("Cào giá cà phê tự động vào khung giờ 9h-10h30 sáng (UTC+7)"));

            // Trigger 2: Warm-up 1 lần sau khi server khởi động 10 giây (chỉ cào nếu Redis đang trống)
            q.AddTrigger(opts => opts
                .ForJob(jobKey)
                .WithIdentity("CoffeePriceCrawl-StartupWarmup", "MarketPrice")
                .UsingJobData(CoffeePriceCrawlJob.OnlyIfCacheEmptyKey, true)
                .StartAt(DateBuilder.FutureDate(10, IntervalUnit.Second))
                .WithSimpleSchedule(x => x.WithRepeatCount(0))
                .WithDescription("Warm-up Redis cache khi server khởi động nếu chưa có dữ liệu"));
        });

        services.AddQuartzHostedService(options =>
        {
            options.WaitForJobsToComplete = true;
        });

        return services;
    }

    private static TimeZoneInfo ResolveVietnamTimeZone(string? configuredId)
    {
        var candidates = new[] { configuredId, "Asia/Ho_Chi_Minh", "SE Asia Standard Time" };
        foreach (var id in candidates)
        {
            if (string.IsNullOrWhiteSpace(id)) continue;
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch
            {
                // Fallback sang ID tiếp theo (Windows vs Linux)
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone("ICT", TimeSpan.FromHours(7), "Indochina Time", "Indochina Time");
    }
}
