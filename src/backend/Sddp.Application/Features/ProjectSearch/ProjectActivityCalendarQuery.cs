using System.Text.Json;
using Dapper;
using MediatR;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Features.Relationships.Queries;
using Sddp.Application.Requests;

namespace Sddp.Application.Features.ProjectSearch;

/// <summary>The number of items the caller can read on each day of a range of at most 366 days.</summary>
public sealed record ProjectActivityCalendarQuery(GlobalUniqueId Tenant, GlobalUniqueId Project, GlobalUniqueId User,
    IReadOnlyList<string> Permissions, DateOnly From, DateOnly To, string TimeZone, bool IncludeAiConversationMessages)
    : IQuery<ProjectActivityCalendar>, IRelationshipReadQuery;

/// <summary>
/// Counts the same rows Project Search returns for a day. Files and saved chats have no creation
/// day, so the repository index and the chat source are not read.
/// </summary>
public sealed class ProjectActivityCalendarQueryHandler(IProjectSearchSession session, IDiagramListReader diagrams,
    IDiagramOriginAccess origins) : IRequestHandler<ProjectActivityCalendarQuery, ProjectActivityCalendar>
{
    public async Task<ProjectActivityCalendar> Handle(ProjectActivityCalendarQuery request, CancellationToken ct)
    {
        var zone = await ProjectSearchSources.RequireTimeZoneAsync(session, request.TimeZone, ct);
        var diagramIds = await ProjectSearchSources.ReadableDiagramsAsync(diagrams, origins, request.Tenant, request.Project,
            request.Permissions, ct);
        var parameters = new DynamicParameters();
        ProjectSearchSources.Bind(parameters, request.Tenant, request.Project, request.User, request.Permissions, diagramIds,
            gitCommit: null, request.IncludeAiConversationMessages, chats: "[]", zone);
        parameters.AddDynamicParams(new { From = request.From.ToString("yyyy-MM-dd"), To = request.To.ToString("yyyy-MM-dd") });
        var result = await session.Connection.QuerySingleAsync<(int? StartYear, string Days)>(
            new CommandDefinition(ProjectSearchSources.Calendar, parameters, session.Transaction, cancellationToken: ct));
        var days = JsonSerializer.Deserialize<ProjectActivityDay[]>(result.Days, JsonSerializerOptions.Web)!;
        // The project row itself has a creation day, so a year is missing only for an unreadable project.
        return new(request.From, request.To, zone, result.StartYear ?? request.To.Year, days);
    }
}
