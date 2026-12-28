using Blackbird.Applications.Sdk.Common;

namespace Apps.NotionOAuth.Models.Response.Page;

public class SearchPagesByTextPropertyValuesResponse
{
    [Display("Page IDs found")]
    public List<string> PageIds { get; set; } = [];

    [Display("Values found")]
    public List<string> Values { get; set; } = [];

    [Display("Full results returned")]
    public bool FullResultsReturned { get; set; }
}
