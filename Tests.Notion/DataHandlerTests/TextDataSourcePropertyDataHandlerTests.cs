using Apps.NotionOAuth.DataSourceHandlers.DatabaseProperties;
using Blackbird.Applications.Sdk.Common.Dynamic;

namespace Tests.Notion.DataHandlerTests;

[TestClass]
public class TextDataSourcePropertyDataHandlerTests : BaseDataHandlerTests
{
    protected override IAsyncDataSourceItemHandler DataHandler => new TextDataSourcePropertyDataHandler(
        InvocationContext,
        new() { DataSourceId = "3bba9644-cf02-8227-9934-8758791aa746" });

    protected override string SearchString => "Topic";
}
