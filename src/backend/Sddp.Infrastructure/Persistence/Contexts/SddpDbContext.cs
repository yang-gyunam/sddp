using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sddp.Domain.Entities;

namespace Sddp.Infrastructure.Persistence.Contexts;

/// <summary>
/// SDDP 메인 DbContext (Command Side - EF Core)
/// </summary>
public class SddpDbContext : DbContext
{
    public SddpDbContext(DbContextOptions<SddpDbContext> options) : base(options)
    {
    }

    // 사용자 및 권한
    public DbSet<Person> Persons => Set<Person>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    // Project Management
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    // 레거시 매핑
    public DbSet<LegacyIdMapping> LegacyIdMappings => Set<LegacyIdMapping>();

    // Outbox (이벤트 발행)
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    // 감사 로그
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    // Conversation System (TPT)
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<Forum> Forums => Set<Forum>();
    public DbSet<DirectMessage> DirectMessages => Set<DirectMessage>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<ConversationMember> ConversationMembers => Set<ConversationMember>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<UserReadStatus> UserReadStatuses => Set<UserReadStatus>();
    public DbSet<UserConversationSettings> UserConversationSettings => Set<UserConversationSettings>();

    // Requirement Management
    public DbSet<Requirement> Requirements => Set<Requirement>();

    // Spec Management
    public DbSet<Spec> Specs => Set<Spec>();
    public DbSet<SignOff> SignOffs => Set<SignOff>();
    public DbSet<Alternative> Alternatives => Set<Alternative>();

    // Relationship Management
    public DbSet<Relationship> Relationships => Set<Relationship>();

    // Glossary Management
    public DbSet<GlossaryTerm> GlossaryTerms => Set<GlossaryTerm>();

    // Code Generation Metadata
    public DbSet<EntityMetadata> EntityMetadata => Set<EntityMetadata>();
    public DbSet<FieldMetadata> FieldMetadata => Set<FieldMetadata>();
    public DbSet<EntityRelationshipMetadata> EntityRelationshipMetadata => Set<EntityRelationshipMetadata>();

    // Artifact Tracking
    public DbSet<ArtifactTracking> ArtifactTrackings => Set<ArtifactTracking>();

    // Artifact Mapping (Brownfield)
    public DbSet<ArtifactToSpecMapping> ArtifactToSpecMappings => Set<ArtifactToSpecMapping>();

    // Task Management
    public DbSet<TaskItem> TaskItems => Set<TaskItem>();
    public DbSet<TaskAcceptanceCriterion> TaskAcceptanceCriteria => Set<TaskAcceptanceCriterion>();
    public DbSet<TaskLinkedItem> TaskLinkedItems => Set<TaskLinkedItem>();
    public DbSet<TaskTimeLog> TaskTimeLogs => Set<TaskTimeLog>();
    public DbSet<TaskCategory> TaskCategories => Set<TaskCategory>();

    // Effort Management
    public DbSet<EffortAllocation> EffortAllocations => Set<EffortAllocation>();
    public DbSet<Worklog> Worklogs => Set<Worklog>();
    public DbSet<WorkingDay> WorkingDays => Set<WorkingDay>();

    // System Configuration
    public DbSet<SystemConfig> SystemConfigs => Set<SystemConfig>();

    // SLA Management
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<SlaNotification> SlaNotifications => Set<SlaNotification>();

    // Notification Management
    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<Diagram> Diagrams => Set<Diagram>();
    public DbSet<DiagramVersion> DiagramVersions => Set<DiagramVersion>();

    // Knowledge Hub
    public DbSet<KnowledgePage> KnowledgePages => Set<KnowledgePage>();
    public DbSet<KnowledgePageVersion> KnowledgePageVersions => Set<KnowledgePageVersion>();
    public DbSet<KnowledgePageLink> KnowledgePageLinks => Set<KnowledgePageLink>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Guard: prevent EF Core from trying to map CultureInfo as an entity
        modelBuilder.Ignore<CultureInfo>();

        // Configuration 클래스 자동 적용
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SddpDbContext).Assembly);
    }
}
