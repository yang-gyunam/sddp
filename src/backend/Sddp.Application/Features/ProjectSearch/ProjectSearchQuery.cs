using System.Text.Json;
using Dapper;
using MediatR;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Features.Relationships.Queries;
using Sddp.Application.Requests;

namespace Sddp.Application.Features.ProjectSearch;

/// <summary>A text search, a search for the items of one day, or both.</summary>
public sealed record ProjectSearchQuery(GlobalUniqueId Tenant, GlobalUniqueId Project, GlobalUniqueId User,
    IReadOnlyList<string> Permissions, ProjectSearchExpression Expression, string Menu, string Sort, int Offset,
    string? GitCommit, bool FilesUnavailable, string Fingerprint, ProjectSearchCursor? Cursor, bool IncludeAiConversationMessages,
    DateOnly? ActivityDate = null, string? TimeZone = null) : IQuery<ProjectSearchPage>, IRelationshipReadQuery;

public sealed class ProjectSearchQueryHandler(IProjectSearchSession session, IDiagramListReader diagrams,
    IDiagramOriginAccess origins, IProjectSearchChatSource? chats = null) : IRequestHandler<ProjectSearchQuery, ProjectSearchPage>
{
    public static readonly IReadOnlySet<string> Menus = new HashSet<string>(StringComparer.Ordinal)
    { "dashboard","specs","requirements","conversations","knowledge","glossary","files","diagrams","artifacts","tasks","effort","traceability","ai-chat" };

    public async Task<ProjectSearchPage> Handle(ProjectSearchQuery request, CancellationToken ct)
    {
        var zone = request.ActivityDate is null ? ProjectActivityTimeZone.Utc
            : await ProjectSearchSources.RequireTimeZoneAsync(session, request.TimeZone, ct);
        var diagramIds = await ProjectSearchSources.ReadableDiagramsAsync(diagrams, origins, request.Tenant, request.Project,
            request.Permissions, ct);
        var parameters = request.Expression.Parameters;
        var terms = request.Expression.Terms;
        // A saved chat has no creation day, so a search for a day alone does not read them.
        var chatDocuments = chats is null || terms.Length == 0 ? null
            : await chats.ReadAsync(session, request.Tenant, request.Project, request.User, terms, ct);
        ProjectSearchSources.Bind(parameters, request.Tenant, request.Project, request.User, request.Permissions, diagramIds,
            request.GitCommit, request.IncludeAiConversationMessages,
            JsonSerializer.Serialize(chatDocuments ?? [], JsonSerializerOptions.Web), zone);
        parameters.AddDynamicParams(new
        {
            request.Menu,
            Offset = request.Cursor is null ? request.Offset : 0,
            Terms = terms,
            AfterScore = request.Cursor?.Score,
            AfterTime = request.Cursor?.Time.ToUniversalTime(),
            AfterMenu = request.Cursor?.Menu,
            AfterKey = request.Cursor?.Key,
            Phrase = string.Join(" ", terms),
            ActivityDate = request.ActivityDate?.ToString("yyyy-MM-dd")
        });
        var order = request.Sort == "date" ? "updated_at DESC,menu,key" : "score DESC,updated_at DESC,menu,key";
        var after = request.Cursor is null ? "TRUE" :
            "(updated_at < @AfterTime OR (updated_at = @AfterTime AND (menu,key) > (@AfterMenu,@AfterKey)))";
        if (request.Cursor is not null && request.Sort == "relevance")
            after = $"(score < @AfterScore OR (score = @AfterScore AND {after}))";
        var sql = ProjectSearchSources.Search(request.Expression.Predicate, after, order, request.ActivityDate is not null);
        var result = await session.Connection.QuerySingleAsync<(string Counts, string Items)>(
            new CommandDefinition(sql, parameters, session.Transaction, cancellationToken: ct));
        var counts = JsonSerializer.Deserialize<Dictionary<string, int>>(result.Counts)!;
        using var items = JsonDocument.Parse(result.Items);
        var rows = items.RootElement.EnumerateArray().Take(10)
            .Select(item => item.Deserialize<ProjectSearchHit>(JsonSerializerOptions.Web)!).ToArray();
        var hasMore = items.RootElement.GetArrayLength() > rows.Length;
        var last = rows.LastOrDefault();
        var cursor = hasMore && last is not null ? new ProjectSearchCursor(request.Fingerprint,
            items.RootElement[rows.Length - 1].GetProperty("score").GetInt32(), last.UpdatedAt, last.Menu, last.Key).Encode() : null;
        return new(rows, counts, hasMore ? checked(request.Offset + rows.Length) : null, cursor, terms, request.FilesUnavailable,
            AiChatsAvailable: chatDocuments is not null);
    }
}
