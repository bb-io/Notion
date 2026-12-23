using Apps.NotionOAuth.Constants;
using Apps.NotionOAuth.DataSourceHandlers;
using Apps.NotionOAuth.Models.Entities;
using Apps.NotionOAuth.Models.Response.Page;
using Apps.NotionOAuth.PollingEvents;
using Apps.NotionOAuth.PollingEvents.Models.Memory;
using Blackbird.Applications.Sdk.Common.Authentication;
using Blackbird.Applications.Sdk.Common.Dynamic;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Common.Polling;
using Newtonsoft.Json;
using Tests.Notion.Base;

namespace Tests.Notion.Events;

[TestClass]
public class PagePollingTests
{
    private static readonly InvocationContext OfflineContext = new()
    {
        AuthenticationCredentialsProviders = [new AuthenticationCredentialsProvider(CredsNames.AccessToken, "token")]
    };

    private readonly StubSearchClient _client = new(pageSize: 2);

    [TestMethod]
    public async Task OnPageUpdated_StopsAtFirstPageOlderThanPreviousPoll()
    {
        _client.Pages = [Page("new", 20), .. Enumerable.Range(0, 50).Select(i => Page($"old-{i}", 5000 + i))];

        var response = await PollUpdated(Memory(minutesAgo: 60));

        CollectionAssert.AreEqual(new[] { "new" }, Ids(response));
        Assert.AreEqual(1, _client.SearchBodies.Count);
        Assert.AreEqual("last_edited_time", (string?)_client.SearchBodies[0]["sort"]?["timestamp"]);
        Assert.AreEqual("descending", (string?)_client.SearchBodies[0]["sort"]?["direction"]);
        Assert.AreEqual(10, (int?)_client.SearchBodies[0]["page_size"]);
    }

    [TestMethod]
    public async Task OnPageUpdated_ReadsEveryPageChangedSincePreviousPoll()
    {
        _client.Pages = [.. Enumerable.Range(0, 5).Select(i => Page($"new-{i}", 20 + i)), Page("old", 5000)];

        var response = await PollUpdated(Memory(minutesAgo: 60));

        Assert.AreEqual(5, response.Result!.Count);
    }

    [TestMethod]
    public async Task OnPageCreated_FindsCreatedPageBehindEditedOnes()
    {
        _client.Pages = [Page("edited-1", 5, createdAgo: 9000), Page("edited-2", 6, createdAgo: 9000), Page("created", 20), Page("old", 5000)];

        var response = await PollCreated(Memory(minutesAgo: 60));

        CollectionAssert.AreEqual(new[] { "created" }, Ids(response));
    }

    [TestMethod]
    public async Task FirstPoll_DoesNotFlyAndExistingPagesAreNotReportedLater()
    {
        _client.Pages = [Page("existing", 2), Page("old", 5000)];

        var first = await PollCreated(null);
        var second = await PollCreated(Saved(first.Memory));

        Assert.IsFalse(first.FlyBird);
        Assert.IsFalse(second.FlyBird);
    }

    [TestMethod]
    public async Task OnPageCreated_ReportsPageThatAppearsInSearchLate()
    {
        var first = await PollCreated(null);
        // Created before the first poll, but Notion's search did not return it at that moment.
        _client.Pages = [Page("late", 3)];

        var second = await PollCreated(Saved(first.Memory));
        var third = await PollCreated(Saved(second.Memory));

        CollectionAssert.AreEqual(new[] { "late" }, Ids(second));
        Assert.IsFalse(third.FlyBird);
    }

    [TestMethod]
    public async Task OnPageUpdated_DoesNotRepeatPageThatIsTemporarilyMissingInSearch()
    {
        var page = Page("page", 1);
        var first = await PollUpdated(null);
        _client.Pages = [page];
        var second = await PollUpdated(Saved(first.Memory));
        _client.Pages = [];
        var third = await PollUpdated(Saved(second.Memory));
        _client.Pages = [page];
        var fourth = await PollUpdated(Saved(third.Memory));

        Assert.IsTrue(second.FlyBird);
        Assert.IsFalse(third.FlyBird);
        Assert.IsFalse(fourth.FlyBird);
    }

    [TestMethod]
    public async Task OnPageUpdated_ReportsSamePageAgainAfterNewEdit()
    {
        _client.Pages = [Page("page", 5)];
        var first = await PollUpdated(null);
        _client.Pages = [Page("page", 1)];

        var second = await PollUpdated(Saved(first.Memory));

        CollectionAssert.AreEqual(new[] { "page" }, Ids(second));
    }

    [TestMethod]
    public async Task MemoryOfPreviousVersion_DoesNotRepeatAlreadyReportedPages()
    {
        _client.Pages = [Page("new", 1), Page("reported", 7)];

        var response = await PollUpdated(Memory(minutesAgo: 5));
        var next = await PollUpdated(Saved(response.Memory));

        CollectionAssert.AreEqual(new[] { "new" }, Ids(response));
        Assert.IsFalse(next.FlyBird);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("guide")]
    public async Task PageDropdown_SendsOneRequest(string? search)
    {
        _client.Pages = Enumerable.Range(0, 50).Select(i => Page($"page-{i}", i)).ToList();
        var handler = new PageDataHandler(OfflineContext);
        StubSearchClient.Attach(handler, _client);

        var items = await handler.GetDataAsync(new DataSourceContext { SearchString = search }, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "page-0", "page-1" }, items.Select(x => x.Value).ToArray());
        Assert.AreEqual(1, _client.SearchBodies.Count);
        Assert.AreEqual(30, (int?)_client.SearchBodies[0]["page_size"]);
        Assert.AreEqual(search, (string?)_client.SearchBodies[0]["query"]);
        Assert.AreEqual(search is null, _client.SearchBodies[0]["sort"] is not null, "Text searches keep Notion's relevance order");
    }

    private Task<PollingEventResponse<DateMemory, List<PageEntity>>> PollCreated(DateMemory? memory) =>
        Events().OnPagesCreated(new() { Memory = memory });

    private Task<PollingEventResponse<DateMemory, List<PageEntity>>> PollUpdated(DateMemory? memory) =>
        Events().OnPagesUpdated(new() { Memory = memory });

    private PollingList Events()
    {
        var events = new PollingList(OfflineContext);
        StubSearchClient.Attach(events, _client);
        return events;
    }

    private static DateMemory Memory(int minutesAgo) => new() { LastInteractionDate = DateTime.UtcNow.AddMinutes(-minutesAgo) };

    // Blackbird stores the memory as JSON between polls.
    private static DateMemory? Saved(DateMemory? memory) =>
        JsonConvert.DeserializeObject<DateMemory>(JsonConvert.SerializeObject(memory));

    private static string[] Ids(PollingEventResponse<DateMemory, List<PageEntity>> response) =>
        response.Result?.Select(x => x.ContentId).ToArray() ?? [];

    private static PageResponse Page(string id, int editedAgo, int? createdAgo = null) => new()
    {
        Id = id,
        LastEditedTime = DateTime.UtcNow.AddMinutes(-editedAgo),
        CreatedTime = DateTime.UtcNow.AddMinutes(-(createdAgo ?? editedAgo))
    };
}
