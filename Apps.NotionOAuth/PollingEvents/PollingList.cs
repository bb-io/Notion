using Apps.NotionOAuth.Invocables;
using Apps.NotionOAuth.Models.Entities;
using Apps.NotionOAuth.Models.Response.Page;
using Apps.NotionOAuth.PollingEvents.Models.Memory;
using Apps.NotionOAuth.PollingEvents.Models.Requests;
using Apps.NotionOAuth.Services;
using Blackbird.Applications.SDK.Blueprints;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Common.Polling;

namespace Apps.NotionOAuth.PollingEvents;

[PollingEventList("Pages")]
public class PollingList(InvocationContext invocationContext) : NotionInvocable(invocationContext)
{
    // Notion adds changes to its search index with a delay and rounds dates to minutes,
    // so every poll looks this far back again and skips the pages it has already seen.
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMinutes(10);

    [PollingEvent("On page created", "Periodically checks for newly created pages. Each page starts its own flight."), MultipleEvents]
    public Task<PollingEventResponse<DateMemory, List<PageEntity>>> OnPagesCreated(
        PollingEventRequest<DateMemory> request)
        => HandlePagesPolling(request,
            x => x.CreatedTime);
    
    [BlueprintEventDefinition(BlueprintEvent.ContentCreatedOrUpdated)]
    [PollingEvent("On page updated", "Periodically checks for updated pages. Each page starts its own flight."), MultipleEvents]
    public Task<PollingEventResponse<DateMemory, List<PageEntity>>> OnPagesUpdated(
        PollingEventRequest<DateMemory> request)
        => HandlePagesPolling(request,
            x => x.LastEditedTime);

    [PollingEvent("On page status changed",
        Description =
            "Periodically checks a database for pages whose status has changed to the desired value. Each page starts its own flight."), MultipleEvents]
    public Task<PollingEventResponse<PageStatusesMemory, List<PageEntity>>> OnPagesStatusChanged(
        PollingEventRequest<PageStatusesMemory> request,
        [PollingEventParameter] QueryPagesInDatabaseRequest queryRequest) =>
        HandlePagesStatusChangedPolling(request, queryRequest);

    private async Task<PollingEventResponse<PageStatusesMemory, List<PageEntity>>> HandlePagesStatusChangedPolling(
        PollingEventRequest<PageStatusesMemory> request,
        QueryPagesInDatabaseRequest queryRequest)
    {
        var databaseService = new DatabaseService(InvocationContext);
        var pages = await databaseService.QueryPagesInDatabase(queryRequest);
        var pageStatusEntities =
            pages.Select(x => new PageStatusEntity(x.ContentId, queryRequest.StatusPropertyValue)).ToList();

        if (request.Memory == null)
        {
            return new()
            {
                FlyBird = false,
                Memory = new()
                {
                    LastInteractionDate = DateTime.UtcNow,
                    PageStatusEntities = pageStatusEntities
                }
            };
        }

        var memoryPageStatusEntities = request.Memory.PageStatusEntities;
        var pagesWithUpdatedStatuses = pageStatusEntities
            .Where(x => !memoryPageStatusEntities.Any(y => y.PageId == x.PageId && y.PageStatus == x.PageStatus))
            .ToList();

        var pageEntities = pages.Where(x => pagesWithUpdatedStatuses.Any(y => x.ContentId == y.PageId)).ToList();
        return new()
        {
            FlyBird = pagesWithUpdatedStatuses.Any(),
            Result = pageEntities,
            Memory = new()
            {
                LastInteractionDate = DateTime.UtcNow,
                PageStatusEntities = pageStatusEntities
            }
        };
    }

    private async Task<PollingEventResponse<DateMemory, List<PageEntity>>> HandlePagesPolling(
        PollingEventRequest<DateMemory> request, Func<PageResponse, DateTime?> getChangeTime)
    {
        var pollingTime = DateTime.UtcNow;
        var rememberSince = pollingTime - SearchDelay;
        var changedSince = GetChangedSince(request.Memory);
        var searchSince = changedSince < rememberSince ? changedSince.Value : rememberSince;

        var pages = (await Client.SearchPagesEditedSince(Creds, searchSince))
            .DistinctBy(x => x.Id)
            .ToList();
        var seenPages = request.Memory?.SeenPages ?? [];

        // The first poll has no 'changedSince', so it only stores the baseline.
        var items = pages
            .Where(x => getChangeTime(x) > changedSince)
            .Where(x => !seenPages.Contains(ToSeenPage(x, getChangeTime)))
            .Select(x => new PageEntity(x))
            .ToList();

        return new()
        {
            FlyBird = items.Count > 0,
            Memory = new()
            {
                LastInteractionDate = pollingTime,
                SeenPages = pages
                    .Select(x => ToSeenPage(x, getChangeTime))
                    .Union(seenPages)
                    .Where(x => x.ChangedAt > rememberSince)
                    .ToList()
            },
            Result = items.Count > 0 ? items : null
        };
    }

    private static DateTime? GetChangedSince(DateMemory? memory)
        => memory?.SeenPages is null ? memory?.LastInteractionDate : memory.LastInteractionDate - SearchDelay;

    private static SeenPage ToSeenPage(PageResponse page, Func<PageResponse, DateTime?> getChangeTime)
        => new() { PageId = page.Id, ChangedAt = getChangeTime(page) ?? default };
}
