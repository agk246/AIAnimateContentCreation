using AIAnimateContentCreation.Data;
using AIAnimateContentCreation.Services;
using AIAnimateContentCreation.Services.Images;
using AIAnimateContentCreation.Services.Images.Providers;
using AIAnimateContentCreation.Services.Videos.Providers;
using AIAnimateContentCreation.Services.Narration;
using AIAnimateContentCreation.Services.Pipeline;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration
    .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: true)
    .AddJsonFile("appsettings.Developement.json", optional: true, reloadOnChange: true);

static string? GetValidSecret(params string?[] candidates)
{
    foreach (var candidate in candidates)
    {
        var value = candidate?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            continue;
        }

        if (value.StartsWith("__set_", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        return value;
    }

    return null;
}

var openAiApiKey = GetValidSecret(
    Environment.GetEnvironmentVariable("OPENAI_API_KEY"),
    builder.Configuration["OpenAI:ApiKey"],
    builder.Configuration["OpenAI__ApiKey"]);

if (string.IsNullOrWhiteSpace(openAiApiKey))
{
    throw new InvalidOperationException(
        "OpenAI API key is missing or invalid. Configure OpenAI:ApiKey (or OpenAI__ApiKey) or OPENAI_API_KEY with a real key.");
}

builder.Services.AddMemoryCache();

// SQLite news library — single file, no server needed
var dbPath = Path.Combine(builder.Environment.ContentRootPath, "news-library.db");
builder.Services.AddDbContext<NewsDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddHttpClient();
builder.Services.AddHttpClient("OpenAI", c =>
{
    c.Timeout = TimeSpan.FromSeconds(300); // 5 min — scene generation can be slow
});
builder.Services.AddHttpClient("Research", c =>
{
    c.Timeout = TimeSpan.FromSeconds(8);
    c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
});
builder.Services.AddScoped<ResearchAgentService>();
builder.Services.AddScoped<NewsFactExtractionService>();
builder.Services.AddScoped<NewsFactValidationService>();
builder.Services.AddScoped<ContentAiService>();
builder.Services.AddScoped<SceneAiService>();
builder.Services.AddScoped<VisionAiService>();
builder.Services.AddScoped<OpenAiArtifactService>();
builder.Services.AddScoped<AssetCacheService>();

// ── Image generation — providers + orchestrator ───────────────────────────────
builder.Services.AddScoped<ImageValidationService>();
builder.Services.AddScoped<ImagePromptBuilderService>();
builder.Services.AddScoped<PexelsImageProvider>();
builder.Services.AddScoped<UnsplashImageProvider>();
builder.Services.AddScoped<PixabayImageProvider>();
builder.Services.AddScoped<OpenverseImageProvider>();
builder.Services.AddScoped<PollinationsImageProvider>();
builder.Services.AddScoped<OpenAiImageProvider>();
builder.Services.AddScoped<PexelsVideoProvider>();
builder.Services.AddScoped<PixabayVideoProvider>();
builder.Services.AddScoped<VideoAssetGenerationService>();
builder.Services.AddScoped<ImageGenerationService>();
builder.Services.AddScoped<SceneImageOrchestrator>();
builder.Services.AddScoped<EdgeTtsService>();
builder.Services.AddScoped<NarrationChunkerService>();
builder.Services.AddScoped<AudioEnhancementService>();
builder.Services.AddScoped<AudioMergeService>();
builder.Services.AddScoped<VoiceNarrationService>();
builder.Services.AddScoped<VideoCreationService>();
builder.Services.AddScoped<SceneValidationService>();
builder.Services.AddScoped<YouTubeService>();
builder.Services.AddScoped<InstagramService>();
builder.Services.AddScoped<FacebookService>();
builder.Services.AddSingleton<ImageSessionStore>();

if (OperatingSystem.IsWindows())
{
    builder.Services.AddScoped<SapiTtsService>();
}

// ── Enterprise pipeline services ─────────────────────────────────────────────
builder.Services.AddScoped<IntentAnalyzerService>();
builder.Services.AddScoped<ScenePlannerService>();
builder.Services.AddScoped<NarrationWriterService>();
builder.Services.AddScoped<VisualDirectorService>();
builder.Services.AddScoped<SceneAccuracyCheckService>();
builder.Services.AddScoped<QualityAnalyzerService>();
builder.Services.AddScoped<ShortVideoPipeline>();
builder.Services.AddScoped<LongVideoPipeline>();
builder.Services.AddScoped<VideoPipelineOrchestrator>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngular", policy =>
        policy.SetIsOriginAllowed(origin =>
        {
            var uri = new Uri(origin);
            return uri.Host == "localhost" || uri.Host == "127.0.0.1";
        })
              .AllowAnyHeader()
              .AllowAnyMethod());
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// ── SQLite schema bootstrap ───────────────────────────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<NewsDbContext>();
    db.Database.EnsureCreated();

    // EnsureCreated only creates tables when the DB is brand-new.
    // For existing databases, create the new tables with IF NOT EXISTS.
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS "RssFeeds" (
            "Id"        INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            "Name"      TEXT    NOT NULL DEFAULT '',
            "Icon"      TEXT    NOT NULL DEFAULT '',
            "Url"       TEXT    NOT NULL DEFAULT '',
            "Category"  TEXT    NOT NULL DEFAULT '',
            "IsActive"  INTEGER NOT NULL DEFAULT 1,
            "CreatedAt" TEXT    NOT NULL DEFAULT ''
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_RssFeeds_Url" ON "RssFeeds" ("Url");

        CREATE TABLE IF NOT EXISTS "FetchedNews" (
            "Id"          TEXT    NOT NULL PRIMARY KEY,
            "Title"       TEXT    NOT NULL DEFAULT '',
            "Description" TEXT    NOT NULL DEFAULT '',
            "Source"      TEXT    NOT NULL DEFAULT '',
            "SourceIcon"  TEXT    NOT NULL DEFAULT '',
            "Date"        TEXT    NOT NULL DEFAULT '',
            "Url"         TEXT    NOT NULL DEFAULT '',
            "Points"      INTEGER NOT NULL DEFAULT 0,
            "Category"    TEXT    NOT NULL DEFAULT '',
            "Tags"        TEXT    NOT NULL DEFAULT '',
            "FetchedAt"   TEXT    NOT NULL DEFAULT ''
        );
    """);

    // Seed the 21 default RSS feeds if the table is empty
    if (!db.RssFeeds.Any())
    {
        db.RssFeeds.AddRange(
            // AI Research Labs
            new RssFeed { Name = "OpenAI Blog",       Icon = "🤖", Url = "https://openai.com/blog/rss.xml",                                               Category = "AI Research" },
            new RssFeed { Name = "Google DeepMind",   Icon = "🧠", Url = "https://deepmind.google/blog/rss/",                                             Category = "AI Research" },
            new RssFeed { Name = "Google AI Blog",    Icon = "🔵", Url = "https://blog.google/technology/ai/rss/",                                         Category = "AI Research" },
            new RssFeed { Name = "Anthropic News",    Icon = "🔬", Url = "https://www.anthropic.com/rss.xml",                                              Category = "AI Research" },
            new RssFeed { Name = "Hugging Face",      Icon = "🤗", Url = "https://huggingface.co/blog/feed.xml",                                           Category = "AI Research" },
            new RssFeed { Name = "MIT AI News",       Icon = "🎓", Url = "https://news.mit.edu/topic/artificial-intelligence2/feed",                       Category = "AI Research" },
            // AI News & Analysis
            new RssFeed { Name = "Unite.AI",          Icon = "🌐", Url = "https://unite.ai/feed",                                                          Category = "AI News" },
            new RssFeed { Name = "AI Trends",         Icon = "📊", Url = "https://aitrends.com/feed",                                                      Category = "AI News" },
            new RssFeed { Name = "DailyAI",           Icon = "📡", Url = "https://dailyai.com/feed",                                                       Category = "AI News" },
            new RssFeed { Name = "Wired AI",          Icon = "⚡", Url = "https://www.wired.com/feed/tag/artificial-intelligence/rss",                     Category = "AI News" },
            // General Tech
            new RssFeed { Name = "TechCrunch",        Icon = "🚀", Url = "https://techcrunch.com/feed/",                                                   Category = "General Tech" },
            new RssFeed { Name = "TechCrunch AI",     Icon = "🤖", Url = "https://techcrunch.com/category/artificial-intelligence/feed/",                  Category = "General Tech" },
            new RssFeed { Name = "The Verge",         Icon = "▲",  Url = "https://www.theverge.com/rss/index.xml",                                         Category = "General Tech" },
            new RssFeed { Name = "The Verge AI",      Icon = "▲",  Url = "https://www.theverge.com/rss/ai-artificial-intelligence/index.xml",              Category = "General Tech" },
            new RssFeed { Name = "Ars Technica AI",   Icon = "🔭", Url = "https://arstechnica.com/ai/feed",                                                Category = "General Tech" },
            new RssFeed { Name = "Bloomberg Tech",    Icon = "💹", Url = "https://feeds.bloomberg.com/technology/news.rss",                                Category = "General Tech" },
            // Company Blogs
            new RssFeed { Name = "Microsoft AI Blog", Icon = "💡", Url = "https://blogs.microsoft.com/ai/feed/",                                           Category = "Company" },
            new RssFeed { Name = "Azure Blog",        Icon = "☁️", Url = "https://azure.microsoft.com/en-us/blog/feed/",                                   Category = "Company" },
            new RssFeed { Name = "AWS Blog",          Icon = "🌩️", Url = "https://aws.amazon.com/blogs/aws/feed/",                                         Category = "Company" },
            new RssFeed { Name = "GitHub Blog",       Icon = "🐙", Url = "https://github.blog/feed/",                                                      Category = "Company" },
            new RssFeed { Name = "Cloudflare Blog",   Icon = "🔶", Url = "https://blog.cloudflare.com/rss/",                                               Category = "Company" }
        );
        db.SaveChanges();
    }
}

// Ensure wwwroot/generated exists for static file serving
var generatedDir = Path.Combine(app.Environment.WebRootPath, "generated");
Directory.CreateDirectory(generatedDir);

app.UseStaticFiles();
app.UseCors("AllowAngular");
app.UseAuthorization();
app.MapControllers();
app.Run();
