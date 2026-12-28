using Apps.NotionOAuth.DataSourceHandlers.DatabaseProperties;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Dynamic;

namespace Apps.NotionOAuth.Models.Request.DataSource;

public class SearchPagesByTextPropertyValuesRequest
{
    [Display("Property ID")]
    [DataSource(typeof(TextDataSourcePropertyDataHandler))]
    public string PropertyId { get; set; } = string.Empty;

    [Display("Values")]
    public IEnumerable<string> Values { get; set; } = [];
}
