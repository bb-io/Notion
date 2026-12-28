using Apps.NotionOAuth.Constants;
using Apps.NotionOAuth.DataSourceHandlers.DatabaseProperties.Base;
using Apps.NotionOAuth.Models.Request.DataSource;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Invocation;
using Newtonsoft.Json.Linq;

namespace Apps.NotionOAuth.DataSourceHandlers.DatabaseProperties;

public class TextDataSourcePropertyDataHandler(
    InvocationContext invocationContext,
    [ActionParameter] DataSourceRequest dataSourceRequest)
    : DatabasePropertiesDataHandler(invocationContext, string.Empty, dataSourceRequest.DataSourceId)
{
    public static readonly string[] SupportedTypes =
    [
        DatabasePropertyTypes.Title,
        DatabasePropertyTypes.RichText,
        DatabasePropertyTypes.Url,
        DatabasePropertyTypes.Email,
        DatabasePropertyTypes.PhoneNumber,
        DatabasePropertyTypes.Select,
        DatabasePropertyTypes.Status
    ];

    protected override Dictionary<string, string> GetAppropriateProperties(Dictionary<string, JObject> properties)
    {
        return properties
            .Where(prop => SupportedTypes.Contains(prop.Value["type"]?.ToString()))
            .Where(prop => prop.Value["id"]?.ToString() != null)
            .ToDictionary(prop => prop.Value["id"]!.ToString(), prop => prop.Key);
    }
}
