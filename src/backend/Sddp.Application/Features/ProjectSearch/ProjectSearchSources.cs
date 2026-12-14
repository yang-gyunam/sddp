using Dapper;
using Sddp.Abstractions.Constants;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;

namespace Sddp.Application.Features.ProjectSearch;

/// <summary>
/// The readable items of a project as one SQL source. Project Search and the activity calendar
/// both append to it, so the permission filters and the days an item counts on exist once.
/// </summary>
internal static class ProjectSearchSources
{
    private static readonly Guid[] AiMessageTypes = WellKnownCodes.MessageTypeToId
        .Where(pair => pair.Key.IsAiGenerated()).Select(pair => pair.Value).ToArray();

    private static readonly string Sources = Load();
    private static string Load()
    {
        using var stream = typeof(ProjectSearchSources).Assembly.GetManifestResourceStream(
            "Sddp.Application.Features.ProjectSearch.ProjectSearch.sql")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Ten ordered hits and the counts for each menu. A day keeps the items that count on it.</summary>
    public static string Search(string predicate, string after, string order, bool onDay)
    {
        var day = onDay ? " AND @ActivityDate::date = ANY(activity_days)" : "";
        return Sources + $$"""
            , hits AS MATERIALIZED (
                SELECT menu,key,target,kind,title,code,left(substring(body from greatest(1,coalesce(pos,1)-60) for 240),240) snippet,
                       location,status,version,updated_at,revision,
                       CASE WHEN menu='files' AND pos IS NOT NULL THEN 1 + length(left(body,pos-1)) - length(replace(left(body,pos-1),chr(10),'')) END line,
                       CASE WHEN @Phrase='' THEN 0
                            WHEN lower(code)=lower(@Phrase) OR lower(title)=lower(@Phrase) THEN 3
                            WHEN strpos(lower(title),lower(@Phrase))>0 THEN 2
                            WHEN EXISTS (SELECT 1 FROM unnest(@Terms::text[]) term WHERE strpos(lower(title),lower(term))>0) THEN 1 ELSE 0 END score
                FROM dated LEFT JOIN LATERAL (SELECT min(nullif(strpos(lower(body),lower(term)),0)) pos FROM unnest(@Terms::text[]) term) x ON TRUE
                WHERE {{predicate}}{{day}}
            ), counts AS (SELECT menu,count(*) n FROM hits GROUP BY menu),
            page AS (SELECT * FROM hits WHERE (@Menu='all' OR menu=@Menu) AND {{after}} ORDER BY {{order}} LIMIT 11 OFFSET @Offset)
            SELECT coalesce((SELECT jsonb_object_agg(menu,n) FROM counts),'{}'::jsonb)::text AS Counts,
                coalesce((SELECT jsonb_agg((to_jsonb(p) - 'updated_at') || jsonb_build_object('updatedAt',p.updated_at) ORDER BY {{order}}) FROM (
                    SELECT menu,key,target,kind,title,code,snippet,location,status,version,updated_at,revision,line,score,
                        CASE WHEN kind IN ('message','topic-message') THEN (SELECT m.created_at FROM messages m WHERE m.id=page.key::uuid) END AS "CreatedAt" FROM page
                ) p),'[]'::jsonb)::text AS Items
            """;
    }

    /// <summary>
    /// The number of items on each day of the range, and the year of the earliest day the caller
    /// can see. An item that counts on two days, such as a task created and completed on
    /// different days, is one row on each.
    /// </summary>
    public static readonly string Calendar = Sources + """
        , days AS MATERIALIZED (SELECT unnest(activity_days) AS day FROM dated)
        SELECT (SELECT extract(year FROM min(day))::int FROM days) AS StartYear,
            coalesce((SELECT jsonb_agg(jsonb_build_object('date',c.day,'count',c.n) ORDER BY c.day) FROM (
                SELECT day,count(*) n FROM days WHERE day BETWEEN @From::date AND @To::date GROUP BY day
            ) c),'[]'::jsonb)::text AS Days
        """;

    /// <summary>The diagrams whose every origin the caller may read.</summary>
    public static async Task<Guid[]> ReadableDiagramsAsync(IDiagramListReader diagrams, IDiagramOriginAccess origins,
        GlobalUniqueId tenant, GlobalUniqueId project, IReadOnlyList<string> permissions, CancellationToken ct)
    {
        if (!permissions.Contains(PermissionCodes.DiagramRead)) return [];
        var candidates = await diagrams.ReadCandidatesAsync(tenant, project, null, ct);
        var readable = await origins.ReadableOrigins(candidates.SelectMany(d => d.Origins).Distinct(), ct);
        return candidates.Where(d => d.Origins.All(readable.Contains)).Select(d => Guid.Parse(d.Item.Id)).ToArray();
    }

    /// <summary>The scope and permission parameters every statement over the source reads.</summary>
    public static void Bind(DynamicParameters parameters, GlobalUniqueId tenant, GlobalUniqueId project, GlobalUniqueId user,
        IReadOnlyList<string> permissions, Guid[] diagrams, string? gitCommit, bool includeAiConversationMessages,
        string chats, string timeZone)
    {
        bool Can(string permission) => permissions.Contains(permission);
        parameters.AddDynamicParams(new
        {
            Tenant = tenant.ToGuid(),
            Project = project.ToGuid(),
            User = user.ToGuid(),
            GitCommit = gitCommit,
            Specs = Can(PermissionCodes.SpecRead),
            Requirements = Can(PermissionCodes.RequirementRead),
            IncludeAiConversationMessages = includeAiConversationMessages,
            AiMessageTypes,
            Conversations = Can(PermissionCodes.ConversationRead),
            Tasks = Can(PermissionCodes.TaskRead),
            Glossary = Can(PermissionCodes.GlossaryRead),
            Knowledge = Can(PermissionCodes.KnowledgeRead),
            AllDrafts = Can(PermissionCodes.KnowledgePublish) || Can(PermissionCodes.KnowledgeAdmin),
            Archived = Can(PermissionCodes.KnowledgeAdmin),
            Audit = Can(PermissionCodes.AuditRead),
            Diagrams = diagrams,
            Chats = chats,
            TimeZone = timeZone
        });
    }

    /// <summary>
    /// The name PostgreSQL divides days by. The database is the authority: it does the conversion,
    /// and an abbreviation or a POSIX offset it would also accept does not follow daylight saving.
    /// </summary>
    public static async Task<string> RequireTimeZoneAsync(IProjectSearchSession session, string? name, CancellationToken ct)
    {
        var zone = ProjectActivityTimeZone.Canonical(name);
        if (zone is null || !await session.Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM pg_timezone_names WHERE name = @zone)", new { zone }, session.Transaction,
            cancellationToken: ct)))
            throw new ValidationException("timeZone", "Enter an IANA time zone name such as Asia/Seoul.");
        return zone;
    }
}
