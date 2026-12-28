using Apps.NotionOAuth.Constants;
using Apps.NotionOAuth.Models.Request;
using Apps.NotionOAuth.Models.Response;
using Apps.NotionOAuth.Models.Response.Page;
using Apps.NotionOAuth.Models.Response.View;
using Blackbird.Applications.Sdk.Common.Authentication;
using Blackbird.Applications.Sdk.Common.Exceptions;
using Blackbird.Applications.Sdk.Utils.Extensions.Http;
using Blackbird.Applications.Sdk.Utils.Extensions.String;
using Blackbird.Applications.Sdk.Utils.RestSharp;
using Newtonsoft.Json;
using RestSharp;

namespace Apps.NotionOAuth.Api;

public class NotionClient() : BlackBirdRestClient(new()
{
    BaseUrl = Urls.Api.ToUri(),
    MaxTimeout = 180000
})
{
    // Search returns all page properties, so 100 pages take about 10 seconds and 10 pages less than one.
    private const int RecentPagesBatchSize = 10;
    private const int FirstPagesCount = 30;
    private const string QueryResultLimitReachedReason = "query_result_limit_reached";

    protected override JsonSerializerSettings? JsonSettings => JsonConfig.Settings;

    protected override Exception ConfigureErrorException(RestResponse response)
    {
        try
        {
            if (!string.IsNullOrEmpty(response.Content) &&
                response.Content.Trim().Contains("<html", StringComparison.OrdinalIgnoreCase))
            {
                throw new PluginApplicationException($"Returned HTML content instead of JSON: {response.Content}");
            }

            var error = JsonConvert.DeserializeObject<ErrorResponse>(response.Content!, JsonSettings);
            if (error == null)
            {
                throw new PluginApplicationException($"Could not parse {response.Content} to {typeof(ErrorResponse)}");
            }
            
            return new PluginApplicationException(error.Message);
        }
        catch (Exception ex) when (ex is JsonReaderException ||
                                ex is JsonSerializationException ||
                                ex is ArgumentNullException)
        {
            throw new PluginApplicationException($"Failed to process server response: {ex.Message} Content: {response.Content}");
        }
    }

    public async Task<List<T>> SearchAll<T>(AuthenticationCredentialsProvider[] creds, string type, string? query = null, string? apiVersion = null)
    {
        string? cursor = null;

        var results = new List<T>();
        do
        {
            var request = new NotionRequest(ApiEndpoints.Search, Method.Post, creds, apiVersion)
                .WithJsonBody(new FilterRequest(type, cursor, query), JsonSettings);
            var response = await ExecuteWithErrorHandling<PaginationResponse<T>>(request);

            results.AddRange(response.Results);
            cursor = response.NextCursor;
        } while (cursor is not null);

        return results;
    }
    
    /// <summary>
    /// Reads the most recently edited pages first and stops at the first batch that ends before 'editedSince',
    /// because reading a whole workspace takes minutes and search cannot filter by date.
    /// The last batch can contain older pages.
    /// </summary>
    public async Task<List<PageResponse>> SearchPagesEditedSince(AuthenticationCredentialsProvider[] creds, DateTime editedSince)
    {
        string? cursor = null;

        var results = new List<PageResponse>();
        do
        {
            var response = await SearchPages(creds, new FilterRequest("page", cursor, sort: SearchSort.LastEditedFirst, pageSize: RecentPagesBatchSize));

            results.AddRange(response.Results);
            cursor = response.NextCursor;
        } while (cursor is not null && results.LastOrDefault()?.LastEditedTime >= editedSince);

        return results;
    }

    /// <summary>
    /// Returns only the first batch: the best matches for the query or, without a query, the most recently edited pages.
    /// </summary>
    public async Task<List<PageResponse>> SearchFirstPages(AuthenticationCredentialsProvider[] creds, string? query)
    {
        var sort = string.IsNullOrWhiteSpace(query) ? SearchSort.LastEditedFirst : null;
        var response = await SearchPages(creds, new FilterRequest("page", null, query, sort, FirstPagesCount));

        return response.Results.ToList();
    }

    private Task<PaginationResponse<PageResponse>> SearchPages(AuthenticationCredentialsProvider[] creds, FilterRequest body)
        => ExecuteWithErrorHandling<PaginationResponse<PageResponse>>(
            new NotionRequest(ApiEndpoints.Search, Method.Post, creds).WithJsonBody(body, JsonSettings));

    public async Task<List<T>> Paginate<T>(RestRequest request)
    {
        string? cursor = null;
        var baseUrl = request.Resource;
        
        var results = new List<T>();
        do
        {
            if (cursor is not null)
            {
                request.Resource = baseUrl.SetQueryParameter("start_cursor", cursor);
            }
            
            var response = await ExecuteWithErrorHandling<PaginationResponse<T>>(request);

            results.AddRange(response.Results);
            cursor = response.NextCursor;
        } while (cursor is not null);

        return results;
    }

    public async Task<List<T>> PaginateWithBody<T>(RestRequest request, Dictionary<string, object>? body = null, int? maxPagesCount = null)
    {
        string? cursor = null;
        int pageCount = 0;
        
        if (body != null)
        {
            request.AddJsonBody(body);
        }
        
        var results = new List<T>();
        do
        {
            if (cursor is not null)
            {
                var existingBody = request.Parameters.FirstOrDefault(p => p.Type == ParameterType.RequestBody);
                if (existingBody != null)
                    request.Parameters.RemoveParameter(existingBody);

                if (body != null)
                {
                    body["start_cursor"] = cursor;
                    request.WithJsonBody(body);
                }
                else
                {
                    request.AddJsonBody(new { start_cursor = cursor });
                }
            }

            var response = await ExecuteWithErrorHandling<PaginationResponse<T>>(request);

            results.AddRange(response.Results);
            cursor = response.NextCursor;
            pageCount++;
        } while (cursor is not null && (maxPagesCount is null || pageCount < maxPagesCount));

        return results;
    }

    public async Task<(List<T> Results, bool QueryResultLimitReached)> PaginateQuery<T>(
        string endpoint,
        AuthenticationCredentialsProvider[] creds,
        Dictionary<string, object>? body = null,
        IEnumerable<string>? filterProperties = null)
    {
        string? cursor = null;
        var queryResultLimitReached = false;
        var encodedFilterProperties = filterProperties?
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(NormalizeFilterProperty)
            .ToList();

        var results = new List<T>();
        do
        {
            var request = new NotionRequest(endpoint, Method.Post, creds);

            if (encodedFilterProperties is not null)
            {
                foreach (var property in encodedFilterProperties)
                    request.AddQueryParameter("filter_properties", property, encode: false);
            }

            Dictionary<string, object>? requestBody = body is not null
                ? new Dictionary<string, object>(body)
                : null;

            if (cursor is not null)
            {
                requestBody ??= new Dictionary<string, object>();
                requestBody["start_cursor"] = cursor;
            }

            if (requestBody is not null && requestBody.Count > 0)
                request.WithJsonBody(requestBody, JsonSettings);

            var response = await ExecuteWithErrorHandling<PaginationResponse<T>>(request);

            results.AddRange(response.Results);

            if (string.Equals(response.RequestStatus?.IncompleteReason, QueryResultLimitReachedReason, StringComparison.OrdinalIgnoreCase))
                queryResultLimitReached = true;

            cursor = response.HasMore ? response.NextCursor : null;
        } while (!string.IsNullOrEmpty(cursor));

        return (results, queryResultLimitReached);
    }

    private static string NormalizeFilterProperty(string propertyId)
        => Uri.EscapeDataString(Uri.UnescapeDataString(propertyId));

    public async Task<List<T>> QueryView<T>(
        string viewId,
        AuthenticationCredentialsProvider[] creds)
    {
        var createRequest = new NotionRequest($"{ApiEndpoints.Views}/{viewId}/queries", Method.Post, creds);
        var query = await ExecuteWithErrorHandling<CreateViewQueryResponse<T>>(createRequest);
        var results = query.Results.ToList();

        try
        {
            var cursor = query.NextCursor;
            while (cursor is not null)
            {
                var pageRequest = new NotionRequest(
                    $"{ApiEndpoints.Views}/{viewId}/queries/{query.Id}",
                    Method.Get,
                    creds);
                pageRequest.AddQueryParameter("start_cursor", cursor);

                var page = await ExecuteWithErrorHandling<PaginationResponse<T>>(pageRequest);
                results.AddRange(page.Results);
                cursor = page.NextCursor;
            }
        }
        finally
        {
            await DeleteViewQuery(viewId, query.Id, creds);
        }

        return results;
    }

    private async Task DeleteViewQuery(
        string viewId,
        string queryId,
        AuthenticationCredentialsProvider[] creds)
    {
        if (string.IsNullOrEmpty(queryId))
            return;

        try
        {
            var deleteRequest = new NotionRequest(
                $"{ApiEndpoints.Views}/{viewId}/queries/{queryId}",
                Method.Delete,
                creds);
            await ExecuteWithErrorHandling(deleteRequest);
        }
        catch
        {
            // Query cleanup is best-effort; cached view queries expire automatically.
        }
    }

    public override async Task<RestResponse> ExecuteWithErrorHandling(RestRequest request)
    {
        RestResponse restResponse = await ExecuteAsync(request);
        if (!restResponse.IsSuccessStatusCode)
        {
            throw ConfigureErrorException(restResponse);
        }

        return restResponse;
    }

    public override async Task<T> ExecuteWithErrorHandling<T>(RestRequest request)
    {
        string content = (await ExecuteWithErrorHandling(request)).Content;

        T val = JsonConvert.DeserializeObject<T>(content, JsonSettings);
        if (val == null)
        {
            throw new PluginApplicationException($"Could not parse {content} to {typeof(T)}");
        }
        return val;
    }
}