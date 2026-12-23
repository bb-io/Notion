using System.Reflection;
using Apps.NotionOAuth.Constants;
using Apps.NotionOAuth.Models.Entities;
using Apps.NotionOAuth.Models.Response.Page;
using Apps.NotionOAuth.PollingEvents;
using Blackbird.Applications.SDK.Blueprints;
using Blackbird.Applications.SDK.Blueprints.Interfaces.CMS;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Authentication;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Common.Polling;
using Newtonsoft.Json.Linq;
using Tests.Notion.Base;

namespace Tests.Notion.Events;

[TestClass]
public class MultiflightEventsTests
{
    private static readonly InvocationContext OfflineContext = new()
    {
        AuthenticationCredentialsProviders = [new AuthenticationCredentialsProvider(CredsNames.AccessToken, "token")]
    };

    private static IEnumerable<object[]> PollingEventMethods => typeof(PollingList).Assembly.GetTypes()
        .SelectMany(type => type.GetMethods())
        .Where(method => method.GetCustomAttribute<PollingEventAttribute>() is not null)
        .Select(method => new object[] { method.DeclaringType!, method.Name });

    [TestMethod]
    [DynamicData(nameof(PollingEventMethods))]
    public void PollingEvent_StartsOneFlightPerItem(Type eventList, string methodName)
    {
        var method = eventList.GetMethod(methodName)!;
        var outputType = GetOutputType(method);

        Assert.IsNotNull(method.GetCustomAttribute<MultipleEventsAttribute>());
        Assert.IsTrue(outputType.IsGenericType && outputType.GetGenericTypeDefinition() == typeof(List<>), $"Output is {outputType.Name}");
    }

    [TestMethod]
    // The first poll of 'On page status changed' reads the statuses from Notion, so it cannot run offline.
    [DataRow(nameof(PollingList.OnPagesCreated))]
    [DataRow(nameof(PollingList.OnPagesUpdated))]
    public async Task PollingEvent_FirstPoll_OnlyStoresBaseline(string methodName)
    {
        var method = typeof(PollingList).GetMethod(methodName)!;
        var arguments = method.GetParameters().Select(p => Activator.CreateInstance(p.ParameterType)).ToArray();

        var events = new PollingList(OfflineContext);
        StubSearchClient.Attach(events, new StubSearchClient(pageSize: 1));

        dynamic poll = method.Invoke(events, arguments)!;
        var response = await poll;

        Assert.IsFalse((bool)response.FlyBird);
        Assert.IsNotNull((object?)response.Memory);
    }

    [TestMethod]
    public void BlueprintEvent_ReturnsSingleContentItems()
    {
        var method = typeof(PollingList).GetMethod(nameof(PollingList.OnPagesUpdated))!;
        var blueprint = method.GetCustomAttributesData().Single(x => x.AttributeType == typeof(BlueprintEventDefinitionAttribute));

        Assert.AreEqual(BlueprintEvent.ContentCreatedOrUpdated, (BlueprintEvent)blueprint.ConstructorArguments.Single().Value!);
        Assert.IsTrue(typeof(IDownloadContentInput).IsAssignableFrom(GetOutputType(method).GetGenericArguments().Single()));
    }

    [TestMethod]
    public void PageEntity_ContainsEveryPageDetail()
    {
        var page = new PageResponse
        {
            Id = "page",
            CreatedTime = new DateTime(2026, 1, 1),
            LastEditedTime = new DateTime(2026, 1, 2),
            Parent = new ParentEntity(),
            Archived = true,
            Url = "https://example.com/page",
            Properties = new Dictionary<string, JObject>
            {
                ["Name"] = JObject.Parse("""{"id":"title","type":"title","title":[{"plain_text":"Home"}]}""")
            }
        };

        var item = new PageEntity(page);

        Assert.AreEqual(page.Id, item.ContentId);
        Assert.AreEqual(page.CreatedTime, item.CreatedTime);
        Assert.AreEqual(page.LastEditedTime, item.LastEditedTime);
        Assert.AreSame(page.Parent, item.Parent);
        Assert.IsTrue(item.Archived);
        Assert.AreEqual(page.Url, item.Url);
        Assert.AreEqual("Home", item.Title);
        Assert.AreEqual(1, item.Properties.Count());
    }

    private static Type GetOutputType(MethodInfo method) =>
        method.ReturnType.GetGenericArguments().Single().GetGenericArguments().Last();
}
