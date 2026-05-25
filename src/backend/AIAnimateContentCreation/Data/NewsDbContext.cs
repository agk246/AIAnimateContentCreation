using Microsoft.EntityFrameworkCore;

namespace AIAnimateContentCreation.Data;

// ── Saved library (user-curated) ─────────────────────────────────────────────
public class SavedNewsItem
{
    public int      Id          { get; set; }
    public string   Title       { get; set; } = string.Empty;
    public string   Description { get; set; } = string.Empty;
    public string   Source      { get; set; } = string.Empty;
    public string   SourceIcon  { get; set; } = string.Empty;
    public string   Date        { get; set; } = string.Empty;
    public string   Url         { get; set; } = string.Empty;
    public int      Points      { get; set; }
    public string   Tags        { get; set; } = string.Empty;
    public DateTime SavedAt     { get; set; } = DateTime.UtcNow;
}

// ── RSS feed registry ─────────────────────────────────────────────────────────
public class RssFeed
{
    public int      Id        { get; set; }
    public string   Name      { get; set; } = string.Empty;
    public string   Icon      { get; set; } = string.Empty;
    public string   Url       { get; set; } = string.Empty;
    /// <summary>"AI Research" | "AI News" | "General Tech" | "Company"</summary>
    public string   Category  { get; set; } = string.Empty;
    public bool     IsActive  { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// ── Fetched-news cache (persists until user clears) ───────────────────────────
public class FetchedNewsItem
{
    /// <summary>Hash of the article URL — stable across re-fetches.</summary>
    public string   Id          { get; set; } = string.Empty;
    public string   Title       { get; set; } = string.Empty;
    public string   Description { get; set; } = string.Empty;
    public string   Source      { get; set; } = string.Empty;
    public string   SourceIcon  { get; set; } = string.Empty;
    public string   Date        { get; set; } = string.Empty;
    public string   Url         { get; set; } = string.Empty;
    public int      Points      { get; set; }
    /// <summary>Feed category — used for future analysis grouping.</summary>
    public string   Category    { get; set; } = string.Empty;
    /// <summary>Comma-separated entity tags (companies, models) — populated by analysis pipeline later.</summary>
    public string   Tags        { get; set; } = string.Empty;
    public DateTime FetchedAt   { get; set; } = DateTime.UtcNow;
}

public class NewsDbContext(DbContextOptions<NewsDbContext> options) : DbContext(options)
{
    public DbSet<SavedNewsItem>   SavedNews   => Set<SavedNewsItem>();
    public DbSet<RssFeed>         RssFeeds    => Set<RssFeed>();
    public DbSet<FetchedNewsItem> FetchedNews => Set<FetchedNewsItem>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<SavedNewsItem>()
             .HasIndex(n => n.Url).IsUnique();

        model.Entity<RssFeed>()
             .HasIndex(f => f.Url).IsUnique();

        model.Entity<FetchedNewsItem>()
             .HasKey(n => n.Id);
    }
}
