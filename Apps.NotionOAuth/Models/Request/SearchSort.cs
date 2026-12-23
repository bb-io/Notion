namespace Apps.NotionOAuth.Models.Request;

public class SearchSort
{
    public static SearchSort LastEditedFirst => new()
    {
        Timestamp = "last_edited_time",
        Direction = "descending"
    };

    public string Timestamp { get; set; }

    public string Direction { get; set; }
}
