using Apps.NotionOAuth.Api;
using Apps.NotionOAuth.Constants;
using Apps.NotionOAuth.DataSourceHandlers.DatabaseProperties;
using Apps.NotionOAuth.Invocables;
using Apps.NotionOAuth.Models.Entities;
using Apps.NotionOAuth.Models.Request.DataBase;
using Apps.NotionOAuth.Models.Request.DataSource;
using Apps.NotionOAuth.Models.Request.View;
using Apps.NotionOAuth.Models.Response.DataBase;
using Apps.NotionOAuth.Models.Response.DataSource;
using Apps.NotionOAuth.Models.Response.Page;
using Apps.NotionOAuth.Utils;
using Apps.NotionOAuth.Utils.Executor;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Actions;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Blackbird.Applications.Sdk.Common.Invocation;
using RestSharp;

namespace Apps.NotionOAuth.Actions;

[ActionList("Data sources")]
public class DataSourcesActions(InvocationContext invocationContext) : NotionInvocable(invocationContext)
{
    private readonly ViewApiExecutor _viewApiExecutor = new(invocationContext);
    
    [Action("Search pages in datasource", Description = "Search pages in a specific datasource")]
    public async Task<ListPagesResponse> SearchPagesInDatasource(
        [ActionParameter] DataSourceRequest dataSourceRequest,
        [ActionParameter] OptionalDatabaseRequest databaseInput,    //  For data handler
        [ActionParameter] SearchPagesInDataSourceRequest searchRequest)
    {
        var viewPageIds = string.IsNullOrEmpty(searchRequest.ViewId)
            ? null
            : await _viewApiExecutor.GetViewPageIds(searchRequest.ViewId);
        
        var endpoint = $"{ApiEndpoints.DataSources}/{dataSourceRequest.DataSourceId}/query";
        var request = new NotionRequest(endpoint, Method.Post, Creds);
        
        Dictionary<string, object>? bodyDictionary = null;
        if(searchRequest.FilterProperty != null && searchRequest.FilterPropertyType != null)
        {
            if(searchRequest.FilterValue == null && searchRequest.FilterValueIsEmpty == null)
                throw new PluginMisconfigurationException(
                    "'Filter value' or 'Filter value must be empty' must be provided");
            
            var filterValueDict = new Dictionary<string, object>();
            
            if (searchRequest.FilterValueIsEmpty != null)
            {
                filterValueDict["is_not_empty"] = !searchRequest.FilterValueIsEmpty;
            }

            if (searchRequest.FilterValue != null)
            {
                filterValueDict["equals"] = searchRequest.FilterValue;
            }
            
            bodyDictionary = new Dictionary<string, object>
            {
                ["filter"] = new Dictionary<string, object>
                {
                    ["property"] = searchRequest.FilterProperty,
                    [searchRequest.FilterPropertyType] = filterValueDict
                }
            };
        }

        var response = await Client.PaginateWithBody<PageResponse>(request, bodyDictionary);
        var pages = response
            .Where(x => viewPageIds is null || viewPageIds.Contains(x.Id))
            .Where(x => x.LastEditedTime > (searchRequest.EditedSince ?? default))
            .Where(x => x.CreatedTime > (searchRequest.CreatedSince ?? default))
            .Where(x => searchRequest.CheckboxProperty is null || x.FilterCheckboxProperty(searchRequest.CheckboxProperty))
            .Where(x => searchRequest.SelectProperty is null || x.FilterSelectProperty(searchRequest.SelectProperty))
            .Where(x => searchRequest.PropertiesShouldHaveValue is null || searchRequest.PropertiesShouldHaveValue.All(x.PagePropertyHasValue))
            .Where(x => searchRequest.PropertiesWithoutValues is null || searchRequest.PropertiesWithoutValues.All(y => !x.PagePropertyHasValue(y)))
            .Select(x => new PageEntity(x))
            .ToList();

        return new(pages);
    }

    [Action("Search pages by text property values", Description = "Search pages in a data source by matching text property values")]
    public async Task<SearchPagesByTextPropertyValuesResponse> SearchPagesByTextPropertyValues(
        [ActionParameter] DataSourceRequest dataSourceRequest,
        [ActionParameter] SearchPagesByTextPropertyValuesRequest input)
    {
        const int maxQueryPageSize = 100;

        if (string.IsNullOrWhiteSpace(dataSourceRequest.DataSourceId))
            throw new PluginMisconfigurationException("Data source ID is required.");

        if (string.IsNullOrWhiteSpace(input.PropertyId))
            throw new PluginMisconfigurationException("Property ID is required.");

        var schemaRequest = new NotionRequest($"{ApiEndpoints.DataSources}/{dataSourceRequest.DataSourceId}", Method.Get, Creds);
        var dataSource = await Client.ExecuteWithErrorHandling<DataSourceResponse>(schemaRequest);

        var propertyMatch = dataSource.Properties.FirstOrDefault(p => p.Value.Id == input.PropertyId);
        if (propertyMatch.Value is null)
            propertyMatch = dataSource.Properties.FirstOrDefault(p => string.Equals(p.Key, input.PropertyId, StringComparison.OrdinalIgnoreCase));

        if (propertyMatch.Value is null)
            throw new PluginMisconfigurationException($"Property '{input.PropertyId}' was not found in the data source schema.");

        var property = propertyMatch.Value;
        if (!TextDataSourcePropertyDataHandler.SupportedTypes.Contains(property.Type))
            throw new PluginMisconfigurationException($"Property type '{property.Type}' is not supported by this action.");

        var targetValues = (input.Values ?? [])
            .Where(v => !string.IsNullOrEmpty(v))
            .ToHashSet(StringComparer.Ordinal);

        if (targetValues.Count == 0)
            return new SearchPagesByTextPropertyValuesResponse { FullResultsReturned = true };

        var body = new Dictionary<string, object>
        {
            ["page_size"] = maxQueryPageSize,
            ["filter"] = new Dictionary<string, object>
            {
                ["property"] = property.Id,
                [property.Type] = new Dictionary<string, object>
                {
                    ["is_not_empty"] = true
                }
            }
        };

        var (results, queryResultLimitReached) = await Client.PaginateQuery<PageResponse>(
            $"{ApiEndpoints.DataSources}/{dataSourceRequest.DataSourceId}/query",
            Creds,
            body,
            filterProperties: [property.Id]);

        var pageIds = new List<string>();
        var valuesFound = new List<string>();
        var seenPageIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var page in results)
        {
            if (string.IsNullOrEmpty(page.Id) || page.Properties is null)
                continue;

            var propertyToken = page.FindPropertyById(property.Id);
            if (propertyToken is null)
                continue;

            var value = PagePropertyParser.ToString(propertyToken);
            if (!targetValues.Contains(value) || !seenPageIds.Add(page.Id))
                continue;

            pageIds.Add(page.Id);
            valuesFound.Add(value);
        }

        return new SearchPagesByTextPropertyValuesResponse
        {
            PageIds = pageIds,
            Values = valuesFound,
            FullResultsReturned = !queryResultLimitReached
        };
    }
    
    public async Task<List<string>> GetDataSourceIdsAsync(string databaseId)
    {
        var endpoint = $"{ApiEndpoints.Databases}/{databaseId}";
        var request = new NotionRequest(endpoint, Method.Get, Creds);
        var response = await Client.ExecuteWithErrorHandling<DatabaseResponse>(request);
        return response.DataSources.Select(x => x.Id).ToList();
    }
}