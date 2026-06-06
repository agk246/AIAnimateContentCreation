using AIAnimateContentCreation.Data;
using AIAnimateContentCreation.Agents.Content;
using AIAnimateContentCreation.Agents.Content.Contracts;
using AIAnimateContentCreation.Agents.Scene;
using AIAnimateContentCreation.Agents.Scene.Contracts;
using AIAnimateContentCreation.Agents.Research;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Agents.Video;
using AIAnimateContentCreation.Agents.Video.Contracts;
using AIAnimateContentCreation.Agents.Publishing;
using AIAnimateContentCreation.Agents.Publishing.Contracts;
using AIAnimateContentCreation.Agents.Narration;
using AIAnimateContentCreation.Agents.Narration.Contracts;
using AIAnimateContentCreation.Agents.Audio;
using AIAnimateContentCreation.Agents.Audio.Contracts;
using AIAnimateContentCreation.Agents.Pipeline;
using AIAnimateContentCreation.Agents.Pipeline.Contracts;
using AIAnimateContentCreation.Agents.Pipeline.Stages;
using AIAnimateContentCreation.Agents.Pipeline.Stages.Narration;
using AIAnimateContentCreation.Agents.Pipeline.Stages.Visual;
using AIAnimateContentCreation.Agents.Image;
using AIAnimateContentCreation.Agents.Image.Contracts;
using AIAnimateContentCreation.Agents.Image.Providers;
using AIAnimateContentCreation.Agents.VisualStoryboard;
using AIAnimateContentCreation.Agents.VisualStoryboard.Contracts;
using AIAnimateContentCreation.Agents.VisualEntity;
using AIAnimateContentCreation.Agents.VisualEntity.Contracts;
using AIAnimateContentCreation.Agents.StockQuery;
using AIAnimateContentCreation.Agents.StockQuery.Contracts;
using AIAnimateContentCreation.Agents.FactExtraction;
using AIAnimateContentCreation.Agents.FactExtraction.Contracts;
using AIAnimateContentCreation.Agents.FactVerification;
using AIAnimateContentCreation.Agents.FactVerification.Contracts;
using AIAnimateContentCreation.Agents.RagResearch;
using AIAnimateContentCreation.Agents.RagResearch.Contracts;
using AIAnimateContentCreation.Agents.FactChecker;
using AIAnimateContentCreation.Agents.FactChecker.Contracts;
using AIAnimateContentCreation.Services;
using AIAnimateContentCreation.Services.YouTube;
using AIAnimateContentCreation.Services.Instagram;
using AIAnimateContentCreation.Services.Facebook;
using AIAnimateContentCreation.Agents.Video.Providers;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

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
// ── Core services ───────────────────────────────────────────────────────────────
// Agents 
builder.Services.AddScoped<IResearchAgent, ResearchAgentService>();
builder.Services.AddScoped<IResearchNewsProcessor, ResearchNewsProcessor>();
builder.Services.AddScoped<IResearchNewsSourcesClient, ResearchNewsSourcesClient>();
builder.Services.AddScoped<IResearchFactSourcesClient, ResearchFactSourcesClient>();
builder.Services.AddScoped<IContentAgent, ContentAgentService>();
builder.Services.AddScoped<ContentPromptTemplateLoader>();
builder.Services.AddScoped<IContentModelClient, ContentModelClient>();
builder.Services.AddScoped<ISceneAgent, SceneAgentService>();
builder.Services.AddScoped<ISceneModelClient, SceneModelClient>();
builder.Services.AddScoped<ScenePromptTemplateLoader>();
builder.Services.AddScoped<IScenePromptBuilder, ScenePromptBuilder>();
builder.Services.AddScoped<ISceneResponseParser, SceneResponseParser>();
builder.Services.AddScoped<IVideoAgent, VideoAgentService>();
builder.Services.AddScoped<INarrationAgent, NarrationAgentService>();
builder.Services.AddScoped<INarrationTtsClient, NarrationTtsClient>();
builder.Services.AddScoped<IAudioAgent, AudioAgentService>();
builder.Services.AddScoped<IPipelineAgent, PipelineAgentService>();
builder.Services.AddScoped<IVisualStoryboardAgent, VisualStoryboardAgentService>();
builder.Services.AddScoped<IVisualEntityAgent, VisualEntityAgentService>();
builder.Services.AddScoped<IStockQueryAgent, StockQueryAgentService>();
builder.Services.AddScoped<IFactExtractionAgent, FactExtractionAgentService>();
builder.Services.AddScoped<IFactVerificationAgent, FactVerificationAgentService>();
builder.Services.AddScoped<IRagResearchAgent, RagResearchAgentService>();
builder.Services.AddScoped<IFactCheckerAgent, FactCheckerAgentService>();
builder.Services.AddScoped<IVideoToolResolver, VideoToolResolver>();
builder.Services.AddScoped<IAudioTimingReader, AudioTimingReader>();
builder.Services.AddScoped<IVideoFilterBuilder, VideoFilterBuilder>();
builder.Services.AddScoped<IPublishingAgent, PublishingAgentService>();
builder.Services.AddScoped<ISocialTokenStore, SocialTokenStore>();
builder.Services.AddScoped<IMetaVideoTranscodeService, MetaVideoTranscodeService>();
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
builder.Services.AddScoped<IImageAgent, ImageAgentService>();
builder.Services.AddScoped<EdgeTtsService>();
builder.Services.AddScoped<NarrationChunkerService>();
builder.Services.AddScoped<AudioEnhancementService>();
builder.Services.AddScoped<AudioMergeService>();
builder.Services.AddScoped<VideoCreationService>();
builder.Services.AddScoped<SceneValidationService>();
builder.Services.AddScoped<YouTubeService>();
builder.Services.AddScoped<IYouTubeAuthClient, YouTubeAuthClient>();
builder.Services.AddScoped<IYouTubeStatusClient, YouTubeStatusClient>();
builder.Services.AddScoped<IYouTubeUploadClient, YouTubeUploadClient>();
builder.Services.AddScoped<IYouTubeService, YouTubeService>();
builder.Services.AddScoped<IInstagramAuthClient, InstagramAuthClient>();
builder.Services.AddScoped<IInstagramStatusClient, InstagramStatusClient>();
builder.Services.AddScoped<IInstagramUploadClient, InstagramUploadClient>();
builder.Services.AddScoped<IInstagramService, InstagramService>();
builder.Services.AddScoped<IFacebookAuthClient, FacebookAuthClient>();
builder.Services.AddScoped<IFacebookStatusClient, FacebookStatusClient>();
builder.Services.AddScoped<IFacebookUploadClient, FacebookUploadClient>();
builder.Services.AddScoped<IFacebookService, FacebookService>();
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
builder.Services.AddScoped<IScenePlannerStage, ScenePlannerService>();
builder.Services.AddScoped<INarrationWriterStage, NarrationWriterService>();
builder.Services.AddScoped<IVisualDirectorStage, VisualDirectorService>();
builder.Services.AddScoped<IVisualPromptStrategy, VisualPromptStrategy>();
builder.Services.AddScoped<IVisualDiagramBuilder, VisualDiagramBuilder>();
builder.Services.AddScoped<INarrationPromptBuilder, NarrationPromptBuilder>();
builder.Services.AddScoped<INarrationResponseParser, NarrationResponseParser>();
builder.Services.AddScoped<INarrationExpansionClient, NarrationExpansionClient>();
builder.Services.AddScoped<NarrationPromptTemplateLoader>();
builder.Services.AddScoped<SceneAccuracyCheckService>();
builder.Services.AddScoped<QualityAnalyzerService>();
builder.Services.AddScoped<IPipelineResearchStage, PipelineResearchStage>();
builder.Services.AddScoped<IPipelineFinalizationStage, PipelineFinalizationStage>();
builder.Services.AddScoped<IPipelinePostQualityStage, PipelinePostQualityStage>();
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
    // Fail fast if prompt templates were edited incorrectly (missing files/placeholders).
    scope.ServiceProvider.GetRequiredService<ContentPromptTemplateLoader>().ValidateTemplates();
    scope.ServiceProvider.GetRequiredService<ScenePromptTemplateLoader>().ValidateTemplates();
    scope.ServiceProvider.GetRequiredService<NarrationPromptTemplateLoader>().ValidateTemplates();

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

        CREATE TABLE IF NOT EXISTS "RagChunks" (
            "Id"          INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            "Url"         TEXT    NOT NULL DEFAULT '',
            "SourceTitle" TEXT    NOT NULL DEFAULT '',
            "ChunkIndex"  INTEGER NOT NULL DEFAULT 0,
            "ChunkText"   TEXT    NOT NULL DEFAULT '',
            "ChunkHash"   TEXT    NOT NULL DEFAULT '',
            "EmbeddingJson" TEXT  NOT NULL DEFAULT '',
            "CreatedAt"   TEXT    NOT NULL DEFAULT ''
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_RagChunks_Url_ChunkIndex" ON "RagChunks" ("Url", "ChunkIndex");
        CREATE INDEX IF NOT EXISTS "IX_RagChunks_ChunkHash" ON "RagChunks" ("ChunkHash");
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


