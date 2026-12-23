using System.Reflection;
using Apps.NotionOAuth.Api;
using Apps.NotionOAuth.Invocables;
using Apps.NotionOAuth.Models.Response;
using Apps.NotionOAuth.Models.Response.Page;
using Newtonsoft.Json.Linq;
using RestSharp;

namespace Tests.Notion.Base;

/// <summary>Returns prepared search results, 'pageSize' at a time, without calling Notion.</summary>
public class StubSearchClient(int pageSize) : NotionClient
{
    public List<PageResponse> Pages { get; set; } = [];

    public List<JObject> SearchBodies { get; } = [];

    public static void Attach(NotionInvocable invocable, NotionClient client) =>
        typeof(NotionInvocable)
            .GetField("<Client>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(invocable, client);

    public override Task<T> ExecuteWithErrorHandling<T>(RestRequest request)
    {
        var body = JObject.Parse(request.Parameters.Single(x => x.Type == ParameterType.RequestBody).Value!.ToString()!);
        SearchBodies.Add(body);

        var start = body.Value<int?>("start_cursor") ?? 0;
        var next = start + pageSize;
        var response = new PaginationResponse<PageResponse>
        {
            Results = Pages.Skip(start).Take(pageSize).ToList(),
            NextCursor = next < Pages.Count ? next.ToString() : null,
            HasMore = next < Pages.Count
        };

        return Task.FromResult((T)(object)response);
    }
}
