namespace Apps.NotionOAuth.Models.Response;

public class PaginationResponse<T>
{
    public IEnumerable<T> Results { get; set; } = [];
    
    public string? NextCursor { get; set; }
    
    public bool HasMore { get; set; }

    public RequestStatusResponse? RequestStatus { get; set; }
}

public class RequestStatusResponse
{
    public string? Type { get; set; }

    public string? IncompleteReason { get; set; }
}