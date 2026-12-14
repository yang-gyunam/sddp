using MediatR;
using Sddp.Abstractions.Constants;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Enums;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Application.Requests;
using Sddp.Domain.Entities;

namespace Sddp.Application.Features.Projects.Commands;

// =============================================================================
// InitializeProjectCommand - Planning -> Active
// =============================================================================

/// <summary>
/// Initializes a project (Planning -> Active)
/// Requires at least one member before initialization
/// </summary>
public sealed record InitializeProjectCommand(
    GlobalUniqueId TenantId,
    GlobalUniqueId ProjectId,
    GlobalUniqueId RequestUserId) : ICommand<ProjectDetailDto?>, IAuditableRequest<ProjectDetailDto?>
{
    public AuditLogRequest? AuditLog { get; set; }
    public AuditLogRequest? GetAuditLogRequest(ProjectDetailDto? response) => AuditLog;
}

public sealed class InitializeProjectCommandHandler : IRequestHandler<InitializeProjectCommand, ProjectDetailDto?>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISender _sender;

    public InitializeProjectCommandHandler(IUnitOfWork unitOfWork, ISender sender)
    {
        _unitOfWork = unitOfWork;
        _sender = sender;
    }

    public async Task<ProjectDetailDto?> Handle(InitializeProjectCommand request, CancellationToken cancellationToken)
    {
        var projectRepo = _unitOfWork.Repository<Project>();

        // 1. Verify that the project exists and belongs to the tenant
        var projects = await (projectRepo.FindAsync(
            p => p.Id == request.ProjectId && p.TenantId == request.TenantId,
            cancellationToken)).ConfigureAwait(false);
        var project = projects.FirstOrDefault()
            ?? throw new SddpException("INITIALIZE_PROJECT_FAILED", "Project not found");

        // 2. Verify Planning status
        if (!project.Status.CanInitialize())
            throw new SddpException("INITIALIZE_PROJECT_FAILED", $"Cannot initialize project in {project.Status} status");

        // 2.5 Enforce active-project limit (max 5 per tenant)
        var activeProjects = await (projectRepo.FindAsync(
            p => p.TenantId == request.TenantId && p.Status == ProjectStatus.Active,
            cancellationToken)).ConfigureAwait(false);
        if (activeProjects.Count() >= BusinessLimits.MaxActiveProjectsPerTenant)
            throw new SddpException("ACTIVE_PROJECT_LIMIT_EXCEEDED",
                $"Tenant cannot have more than {BusinessLimits.MaxActiveProjectsPerTenant} active projects");

        // 3. Transition state. Since 0.12.0 the owner alone may initialize: content can only be
        //    written while Active, and requiring a second member would lock a single user out.
        project.Initialize();
        await (_unitOfWork.SaveChangesAsync(cancellationToken)).ConfigureAwait(false);

        // 4. Audit log
        request.AuditLog = new AuditLogRequest(
            ActorId: request.RequestUserId,
            Action: "initialize_project",
            ResourceType: "project",
            ResourceId: request.ProjectId,
            Payload: new { },
            TenantId: request.TenantId,
            ProjectId: request.ProjectId);

        // 5. Return ProjectDetailDto
        return await (_sender.Send(
            new Queries.GetProjectByIdQuery(request.TenantId, request.ProjectId),
            cancellationToken)).ConfigureAwait(false);
    }
}

// =============================================================================
// ConcludeProjectCommand - Active -> Concluded
// =============================================================================

/// <summary>
/// Concludes a project (Active -> Concluded)
/// Requires all specs to be Approved or Locked
/// </summary>
public sealed record ConcludeProjectCommand(
    GlobalUniqueId TenantId,
    GlobalUniqueId ProjectId,
    GlobalUniqueId RequestUserId,
    string? Reason) : ICommand<ProjectDetailDto?>, IAuditableRequest<ProjectDetailDto?>
{
    public AuditLogRequest? AuditLog { get; set; }
    public AuditLogRequest? GetAuditLogRequest(ProjectDetailDto? response) => AuditLog;
}

public sealed class ConcludeProjectCommandHandler : IRequestHandler<ConcludeProjectCommand, ProjectDetailDto?>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISender _sender;

    public ConcludeProjectCommandHandler(IUnitOfWork unitOfWork, ISender sender)
    {
        _unitOfWork = unitOfWork;
        _sender = sender;
    }

    public async Task<ProjectDetailDto?> Handle(ConcludeProjectCommand request, CancellationToken cancellationToken)
    {
        var projectRepo = _unitOfWork.Repository<Project>();
        var specRepo = _unitOfWork.Repository<Spec>();

        // 1. Verify that the project exists and belongs to the tenant
        var projects = await (projectRepo.FindAsync(
            p => p.Id == request.ProjectId && p.TenantId == request.TenantId,
            cancellationToken)).ConfigureAwait(false);
        var project = projects.FirstOrDefault()
            ?? throw new SddpException("CONCLUDE_PROJECT_FAILED", "Project not found");

        // 2. Verify Active status
        if (!project.Status.CanConclude())
            throw new SddpException("CONCLUDE_PROJECT_FAILED", $"Cannot conclude project in {project.Status} status");

        // 3. Gate: verify that all specs are Approved/Locked
        var specs = await (specRepo.FindAsync(
            s => s.ProjectId == request.ProjectId && s.ValidTo == null,
            cancellationToken)).ConfigureAwait(false);
        var pendingSpecs = specs.Where(
            s => s.Status != SpecStatus.Approved && s.Status != SpecStatus.Locked).ToList();
        if (pendingSpecs.Count > 0)
            throw new SddpException("CONCLUDE_PROJECT_FAILED",
                $"All specs must be Approved or Locked before concluding. {pendingSpecs.Count} spec(s) are still pending.");

        // 4. Transition state
        project.Conclude();
        await (_unitOfWork.SaveChangesAsync(cancellationToken)).ConfigureAwait(false);

        // 5. Audit log
        request.AuditLog = new AuditLogRequest(
            ActorId: request.RequestUserId,
            Action: "conclude_project",
            ResourceType: "project",
            ResourceId: request.ProjectId,
            Payload: new { Reason = request.Reason },
            TenantId: request.TenantId,
            ProjectId: request.ProjectId);

        return await (_sender.Send(
            new Queries.GetProjectByIdQuery(request.TenantId, request.ProjectId),
            cancellationToken)).ConfigureAwait(false);
    }
}

// =============================================================================
// ReopenProjectCommand - Concluded -> Active
// =============================================================================

/// <summary>
/// Reopens a project (Concluded -> Active)
/// </summary>
public sealed record ReopenProjectCommand(
    GlobalUniqueId TenantId,
    GlobalUniqueId ProjectId,
    GlobalUniqueId RequestUserId,
    string? Reason) : ICommand<ProjectDetailDto?>, IAuditableRequest<ProjectDetailDto?>
{
    public AuditLogRequest? AuditLog { get; set; }
    public AuditLogRequest? GetAuditLogRequest(ProjectDetailDto? response) => AuditLog;
}

public sealed class ReopenProjectCommandHandler : IRequestHandler<ReopenProjectCommand, ProjectDetailDto?>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISender _sender;

    public ReopenProjectCommandHandler(IUnitOfWork unitOfWork, ISender sender)
    {
        _unitOfWork = unitOfWork;
        _sender = sender;
    }

    public async Task<ProjectDetailDto?> Handle(ReopenProjectCommand request, CancellationToken cancellationToken)
    {
        var projectRepo = _unitOfWork.Repository<Project>();

        var projects = await (projectRepo.FindAsync(
            p => p.Id == request.ProjectId && p.TenantId == request.TenantId,
            cancellationToken)).ConfigureAwait(false);
        var project = projects.FirstOrDefault()
            ?? throw new SddpException("REOPEN_PROJECT_FAILED", "Project not found");

        if (!project.Status.CanReopen())
            throw new SddpException("REOPEN_PROJECT_FAILED", $"Cannot reopen project in {project.Status} status");

        // Enforce active-project limit (max 5 per tenant)
        var activeProjects = await (projectRepo.FindAsync(
            p => p.TenantId == request.TenantId && p.Status == ProjectStatus.Active,
            cancellationToken)).ConfigureAwait(false);
        if (activeProjects.Count() >= BusinessLimits.MaxActiveProjectsPerTenant)
            throw new SddpException("ACTIVE_PROJECT_LIMIT_EXCEEDED",
                $"Tenant cannot have more than {BusinessLimits.MaxActiveProjectsPerTenant} active projects");

        project.Reopen();
        await (_unitOfWork.SaveChangesAsync(cancellationToken)).ConfigureAwait(false);

        request.AuditLog = new AuditLogRequest(
            ActorId: request.RequestUserId,
            Action: "reopen_project",
            ResourceType: "project",
            ResourceId: request.ProjectId,
            Payload: new { Reason = request.Reason },
            TenantId: request.TenantId,
            ProjectId: request.ProjectId);

        return await (_sender.Send(
            new Queries.GetProjectByIdQuery(request.TenantId, request.ProjectId),
            cancellationToken)).ConfigureAwait(false);
    }
}

// =============================================================================
// ArchiveProjectCommand - Concluded -> Archived
// =============================================================================

/// <summary>
/// Archives a project (Concluded -> Archived)
/// </summary>
public sealed record ArchiveProjectCommand(
    GlobalUniqueId TenantId,
    GlobalUniqueId ProjectId,
    GlobalUniqueId RequestUserId) : ICommand<ProjectDetailDto?>, IAuditableRequest<ProjectDetailDto?>
{
    public AuditLogRequest? AuditLog { get; set; }
    public AuditLogRequest? GetAuditLogRequest(ProjectDetailDto? response) => AuditLog;
}

public sealed class ArchiveProjectCommandHandler : IRequestHandler<ArchiveProjectCommand, ProjectDetailDto?>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISender _sender;

    public ArchiveProjectCommandHandler(IUnitOfWork unitOfWork, ISender sender)
    {
        _unitOfWork = unitOfWork;
        _sender = sender;
    }

    public async Task<ProjectDetailDto?> Handle(ArchiveProjectCommand request, CancellationToken cancellationToken)
    {
        var projectRepo = _unitOfWork.Repository<Project>();

        var projects = await (projectRepo.FindAsync(
            p => p.Id == request.ProjectId && p.TenantId == request.TenantId,
            cancellationToken)).ConfigureAwait(false);
        var project = projects.FirstOrDefault()
            ?? throw new SddpException("ARCHIVE_PROJECT_FAILED", "Project not found");

        if (!project.Status.CanArchive())
            throw new SddpException("ARCHIVE_PROJECT_FAILED", $"Cannot archive project in {project.Status} status");

        project.Archive();
        await (_unitOfWork.SaveChangesAsync(cancellationToken)).ConfigureAwait(false);

        request.AuditLog = new AuditLogRequest(
            ActorId: request.RequestUserId,
            Action: "archive_project",
            ResourceType: "project",
            ResourceId: request.ProjectId,
            Payload: new { },
            TenantId: request.TenantId,
            ProjectId: request.ProjectId);

        return await (_sender.Send(
            new Queries.GetProjectByIdQuery(request.TenantId, request.ProjectId),
            cancellationToken)).ConfigureAwait(false);
    }
}

/// <summary>
/// Discards a Planning project (soft delete). Returns false when the project does not exist.
/// </summary>
public sealed record DiscardProjectCommand(
    GlobalUniqueId TenantId,
    GlobalUniqueId ProjectId,
    GlobalUniqueId RequestUserId) : ICommand<bool>, IAuditableRequest<bool>
{
    public AuditLogRequest? AuditLog { get; set; }
    public AuditLogRequest? GetAuditLogRequest(bool response) => AuditLog;
}

public sealed class DiscardProjectCommandHandler : IRequestHandler<DiscardProjectCommand, bool>
{
    private readonly IUnitOfWork _unitOfWork;

    public DiscardProjectCommandHandler(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<bool> Handle(DiscardProjectCommand request, CancellationToken cancellationToken)
    {
        var projects = await (_unitOfWork.Repository<Project>().FindAsync(
            p => p.Id == request.ProjectId && p.TenantId == request.TenantId,
            cancellationToken)).ConfigureAwait(false);
        var project = projects.FirstOrDefault();
        if (project is null) return false;

        if (!project.Status.CanDiscard())
            throw new SddpException("DISCARD_PROJECT_FAILED", $"Cannot discard project in {project.Status} status");

        project.Discard();
        await (_unitOfWork.SaveChangesAsync(cancellationToken)).ConfigureAwait(false);

        request.AuditLog = new AuditLogRequest(
            ActorId: request.RequestUserId,
            Action: "discard_project",
            ResourceType: "project",
            ResourceId: request.ProjectId,
            Payload: new { project.Code, project.Name },
            TenantId: request.TenantId,
            ProjectId: request.ProjectId);
        return true;
    }
}
