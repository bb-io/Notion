namespace Apps.NotionOAuth.Models.Request;

public class FilterRequest
{
    public FilterRequest(string type, string? cursor, string? query = null, SearchSort? sort = null, int? pageSize = null)
    {
        StartCursor = cursor;
        Query = query;
        Sort = sort;
        PageSize = pageSize;
        Filter = new()
        {
            Value = type,
            Property = "object"
        };
    }

    public string? Query { get; set; }
    
    public string? StartCursor { get; set; }

    public FilterConfig Filter { get; set; }

    public SearchSort? Sort { get; set; }

    public int? PageSize { get; set; }
}