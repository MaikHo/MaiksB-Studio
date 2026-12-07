using System.Text.Json;
using MaiksB.Studio.Core.Search;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MaiksB.Studio.Mcp;

/// <summary>SDK-native MCP primitive that validates the raw argument object before invoking the search adapter.</summary>
internal sealed class SearchDocumentsMcpTool : McpServerTool
{
    private const string Description = "Search the fixed synthetic local research workspace. Accepts only a literal query and a result limit; paths and source scope cannot be selected. Returns relative locations and revisions only, never document text.";
    private static readonly Tool s_protocolTool = CreateProtocolTool();
    private readonly SearchDocumentsTool _searchTool;

    public SearchDocumentsMcpTool(SearchDocumentsTool searchTool)
        => _searchTool = searchTool ?? throw new ArgumentNullException(nameof(searchTool));

    public override Tool ProtocolTool => s_protocolTool;

    public override IReadOnlyList<object> Metadata => Array.Empty<object>();

    public override async ValueTask<CallToolResult> InvokeAsync(
        RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken)
    {
        if (request.Params.Name != s_protocolTool.Name)
        {
            return SearchDocumentsTool.ToolError("The requested tool is not available.");
        }

        if (!TryReadArguments(request.Params.Arguments, out var query, out var limit))
        {
            return SearchDocumentsTool.ToolError("Search accepts only a query and a limit from 1 through 50.");
        }

        return await _searchTool.SearchDocumentsAsync(query, limit, cancellationToken).ConfigureAwait(false);
    }

    private static bool TryReadArguments(IDictionary<string, JsonElement>? arguments,
        out string query, out int limit)
    {
        query = string.Empty;
        limit = 10;
        if (arguments is null || arguments.Count is < 1 or > 2 ||
            arguments.Keys.Any(key => key is not ("query" or "limit")) ||
            !arguments.TryGetValue("query", out var queryElement) ||
            queryElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        query = queryElement.GetString() ?? string.Empty;
        if (arguments.TryGetValue("limit", out var limitElement) &&
            (limitElement.ValueKind != JsonValueKind.Number || !limitElement.TryGetInt32(out limit)))
        {
            return false;
        }

        return limit is >= 1 and <= 50;
    }

    private static Tool CreateProtocolTool()
    {
        using var schema = JsonDocument.Parse("""
            {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "query": {
                  "type": "string",
                  "description": "One to eight literal word terms, up to 128 characters."
                },
                "limit": {
                  "type": "integer",
                  "minimum": 1,
                  "maximum": 50,
                  "default": 10,
                  "description": "Maximum result count from 1 to 50."
                }
              },
              "required": ["query"]
            }
            """);
        return new Tool
        {
            Name = "search_documents",
            Description = Description,
            InputSchema = schema.RootElement.Clone(),
        };
    }
}
