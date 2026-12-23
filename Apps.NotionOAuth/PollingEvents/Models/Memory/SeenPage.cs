namespace Apps.NotionOAuth.PollingEvents.Models.Memory;

public record SeenPage
{
    public string PageId { get; set; } = string.Empty;

    public DateTime ChangedAt { get; set; }
}
