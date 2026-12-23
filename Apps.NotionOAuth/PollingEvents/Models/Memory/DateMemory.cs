namespace Apps.NotionOAuth.PollingEvents.Models.Memory;

public class DateMemory
{
    public DateTime LastInteractionDate { get; set; }

    /// <summary>Recent pages that must not start a flight again. Null in memory saved before this property existed.</summary>
    public List<SeenPage>? SeenPages { get; set; }
}