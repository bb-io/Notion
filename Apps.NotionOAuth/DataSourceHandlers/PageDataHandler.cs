using Apps.NotionOAuth.Invocables;
using Apps.NotionOAuth.Models.Entities;
using Blackbird.Applications.Sdk.Common.Dynamic;
using Blackbird.Applications.Sdk.Common.Invocation;

namespace Apps.NotionOAuth.DataSourceHandlers;

public class PageDataHandler(InvocationContext invocationContext)
    : NotionInvocable(invocationContext), IAsyncDataSourceItemHandler
{
    public async Task<IEnumerable<DataSourceItem>> GetDataAsync(DataSourceContext context, CancellationToken cancellationToken)
    {
        var items = await Client.SearchFirstPages(Creds, context.SearchString);
        return items
            .Select(x => new PageEntity(x))
            .DistinctBy(x => x.ContentId)
            .Select(x =>new DataSourceItem(x.ContentId, x.Title));
    }
}