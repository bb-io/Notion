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
    [PollingEvent("On page created", "Periodically checks for newly created pages. Each page starts its own flight."), MultipleEvents]
    public Task<PollingEventResponse<DateMemory, List<PageEntity>>> OnPagesCreated(
        PollingEventRequest<DateMemory> request)
        => HandlePagesPolling(request,
            x => x.CreatedTime > request.Memory?.LastInteractionDate);
    
    [BlueprintEventDefinition(BlueprintEvent.ContentCreatedOrUpdated)]
    [PollingEvent("On page updated", "Periodically checks for updated pages. Each page starts its own flight."), MultipleEvents]
    public Task<PollingEventResponse<DateMemory, List<PageEntity>>> OnPagesUpdated(
        PollingEventRequest<DateMemory> request)
        => HandlePagesPolling(request,
            x => x.LastEditedTime > request.Memory?.LastInteractionDate);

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
        PollingEventRequest<DateMemory> request, Func<PageResponse, bool> filter)
    {
        if (request.Memory == null)
        {
            return new()
            {
                FlyBird = false,
                Memory = new()
                {
                    LastInteractionDate = DateTime.UtcNow
                }
            };
        }

        var items =
            (await Client.SearchAll<PageResponse>(Creds, "page"))
            .Where(filter)
            .DistinctBy(x => x.Id)
            .ToArray();

        if (items.Length == 0)
            return new()
            {
                FlyBird = false,
                Memory = new()
                {
                    LastInteractionDate = DateTime.UtcNow
                }
            };

        return new()
        {
            FlyBird = true,
            Memory = new()
            {
                LastInteractionDate = DateTime.UtcNow
            },
            Result = items.Select(x => new PageEntity(x)).ToList()
        };
    }
}