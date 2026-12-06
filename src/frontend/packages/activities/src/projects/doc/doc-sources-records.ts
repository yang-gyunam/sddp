/**
 * Doc loaders for record-like items: specs, requirements, glossary terms, tasks and artifacts.
 * Each reads the item's existing detail API (which enforces its permissions) and renders Markdown
 * fields through the stateless Doc render API.
 */
import { DocBuilder, docTime, userName } from '../../shared/doc/doc-blocks';
import { renderDocMarkdown } from '../../shared/doc/doc-render';
import type { DocLoader, LoadedDoc } from '../../shared/doc/doc-types';
import { getSpecDocModel } from '../../specs/services/SpecService';
import { specDocBlocks, specDocFooter } from '../../specs/utils/spec-doc-blocks';
import { getRequirementById } from '../../requirements/services/RequirementService';
import { getTermById } from '../../glossary/services/GlossaryService';
import { getTaskById } from '../../task/services/TaskService';
import { getArtifactById, getArtifactFileContent } from '../../artifact/services/ArtifactService';

const semver = (revision: string) => `v${revision}`;
const asOf = (revision: string) => `the version updated ${docTime(revision)}`;

function footer(code: string, revision: string, status: string | null, printedAt: string): string {
  return [code, revision, status, `Printed ${docTime(printedAt)}`].filter(Boolean).join(' · ');
}

export const loadSpecDoc: DocLoader = async ({ tenantId, projectId, id }) => {
  const model = await getSpecDocModel(tenantId, projectId, id);
  return {
    kindLabel: 'Specification',
    code: model.spec.code,
    title: model.spec.title,
    revision: model.spec.version,
    describeRevision: semver,
    staleNote: 'Earlier Draft revisions are not kept.',
    footer: specDocFooter(model),
    buildKey: `${model.spec.id}/${model.spec.version}/${model.generatedAt}`,
    content: () => specDocBlocks(model),
  };
};

export const loadRequirementDoc: DocLoader = async ({ tenantId, projectId, id }) => {
  const item = await getRequirementById(tenantId, projectId, id);
  const html = await renderDocMarkdown(tenantId, projectId, { description: item.description });
  const printedAt = new Date().toISOString();
  return {
    kindLabel: 'Requirement',
    code: item.code,
    title: item.title,
    revision: item.version,
    describeRevision: semver,
    staleNote: 'Earlier revisions are not kept as documents.',
    footer: footer(item.code, `v${item.version}`, item.status, printedAt),
    buildKey: `${item.id}/${item.version}/${item.updatedAt}`,
    content: () =>
      new DocBuilder()
        .cover('Requirement', item.title, [
          ['Code', item.code],
          ['Version', `v${item.version}`],
          ['Level', String(item.level)],
          ['Priority', String(item.priority)],
          ['Status', String(item.status)],
          ['Owner', userName(item.owner)],
          ['Created', `${docTime(item.createdAt)} · ${userName(item.createdBy)}`],
          ['Updated', `${docTime(item.updatedAt)} · ${userName(item.updatedBy)}`],
        ])
        .section('basic', 'Basic Information')
        .markdown('Description', html.description)
        .section('hierarchy', 'Hierarchy')
        .text('Parent', item.parentCode ? `${item.parentCode} — ${item.parentTitle ?? ''}` : null)
        .table(
          'Ancestors',
          ['Code', 'Title', 'Level'],
          (item.ancestors ?? []).map((a) => [a.code, a.title, String(a.level)])
        )
        .table(
          'Children',
          ['Code', 'Title', 'Level', 'Status'],
          (item.children ?? []).map((c) => [c.code, c.title, String(c.level), String(c.status)])
        )
        .section('specs', 'Linked Specs')
        .table(
          null,
          ['Code', 'Title', 'Status'],
          (item.linkedSpecs ?? []).map((s) => [s.code, s.title, String(s.status)])
        )
        .section('references', 'References')
        .text('Source Conversation', item.conversationName ?? item.conversationId ?? null)
        .section('metadata', 'Metadata')
        .table(
          null,
          ['Field', 'Value'],
          [
            ['Requirement ID', item.id],
            ['Version', `v${item.version}`],
            ['Valid from', docTime(item.validFrom)],
            ['Valid to', docTime(item.validTo)],
          ]
        )
        .build(),
  } satisfies LoadedDoc;
};

export const loadGlossaryDoc: DocLoader = async ({ tenantId, projectId, id }) => {
  const term = await getTermById(tenantId, projectId, id);
  const html = await renderDocMarkdown(tenantId, projectId, { definition: term.definition });
  const printedAt = new Date().toISOString();
  const source = [
    term.source,
    term.sourceSpecCode && `Spec ${term.sourceSpecCode} — ${term.sourceSpecTitle ?? ''}`,
    term.sourceRequirementCode &&
      `Requirement ${term.sourceRequirementCode} — ${term.sourceRequirementTitle ?? ''}`,
    term.sourceConversationName && `Conversation ${term.sourceConversationName}`,
  ].filter((value): value is string => !!value);
  return {
    kindLabel: 'Glossary Term',
    code: term.term,
    title: term.term,
    revision: term.version,
    describeRevision: semver,
    staleNote: 'Earlier revisions are not kept as documents.',
    footer: footer(term.term, `v${term.version}`, term.status, printedAt),
    buildKey: `${term.id}/${term.version}/${term.updatedAt}`,
    content: () =>
      new DocBuilder()
        .cover('Glossary Term', term.term, [
          ['Category', String(term.category)],
          ['Status', String(term.status)],
          ['Version', `v${term.version}`],
          ['Abbreviation', term.abbreviation ?? '—'],
          ['Synonyms', term.synonyms ?? '—'],
          ['Owner', userName(term.owner)],
          ['Defined by', userName(term.definedBy)],
          ['Updated', `${docTime(term.updatedAt)} · ${userName(term.updatedBy)}`],
        ])
        .section('definition', 'Definition')
        .markdown(null, html.definition)
        .section('usage', 'Usage')
        .list('Usage Examples', term.usageExamples ?? [])
        .list('Related Terms', term.relatedTermIds ?? [])
        .section('sources', 'Sources')
        .list(null, source)
        .section('approval', 'Approval')
        .table(
          null,
          ['Field', 'Value'],
          [
            ['Approved by', userName(term.approvedBy)],
            ['Approved at', docTime(term.approvedAt)],
            ['Replaced by', term.replacedByTermName ?? '—'],
          ]
        )
        .section('metadata', 'Metadata')
        .table(
          null,
          ['Field', 'Value'],
          [
            ['Term ID', term.id],
            ['Created', `${docTime(term.createdAt)} · ${userName(term.createdBy)}`],
            ['Valid from', docTime(term.validFrom)],
            ['Valid to', docTime(term.validTo)],
          ]
        )
        .build(),
  } satisfies LoadedDoc;
};

export const loadTaskDoc: DocLoader = async ({ tenantId, projectId, id }) => {
  const task = await getTaskById(tenantId, id);
  if (task.projectId && task.projectId !== projectId)
    throw new Error('This task belongs to another project.');
  const html = await renderDocMarkdown(tenantId, projectId, { description: task.description });
  const printedAt = new Date().toISOString();
  return {
    kindLabel: 'Task',
    code: `Task #${task.id.slice(-4)}`,
    title: task.title,
    revision: task.updatedAt,
    describeRevision: asOf,
    staleNote: 'Tasks keep no revision history.',
    footer: footer(
      `Task #${task.id.slice(-4)}`,
      `updated ${docTime(task.updatedAt)}`,
      String(task.status),
      printedAt
    ),
    buildKey: `${task.id}/${task.updatedAt}`,
    content: () =>
      new DocBuilder()
        .cover('Task', task.title, [
          ['Status', String(task.status)],
          ['Priority', String(task.priority)],
          ['Assignee', userName(task.assignee)],
          ['Estimated', `${task.estimatedHours} h`],
          ['Actual', `${task.actualHours} h`],
          ['Due', task.dueDate ?? '—'],
          ['Created', `${docTime(task.createdAt)} · ${userName(task.createdBy ?? task.creator)}`],
          ['Updated', `${docTime(task.updatedAt)} · ${userName(task.updatedBy)}`],
        ])
        .section('overview', 'Overview')
        .markdown('Description', html.description)
        .section('criteria', 'Acceptance Criteria')
        .table(
          null,
          ['Done', 'Criterion'],
          (task.acceptanceCriteria ?? []).map((c) => [c.completed ? 'Yes' : 'No', c.description])
        )
        .section('links', 'Linked Items')
        .table(
          null,
          ['Type', 'Title', 'Linked'],
          (task.linkedItems ?? []).map((l) => [l.type, l.entityTitle, docTime(l.linkedAt)])
        )
        .section('time', 'Time Logs')
        .table(
          null,
          ['Date', 'User', 'Hours', 'Description'],
          (task.timeLogs ?? []).map((t) => [
            t.date,
            userName(t.user),
            String(t.hours),
            t.description,
          ])
        )
        .section('metadata', 'Metadata')
        .table(
          null,
          ['Field', 'Value'],
          [
            ['Task ID', task.id],
            ['Completed', docTime(task.completedAt)],
          ]
        )
        .build(),
  } satisfies LoadedDoc;
};

export const loadArtifactDoc: DocLoader = async ({ tenantId, projectId, id }) => {
  const artifact = await getArtifactById(tenantId, projectId, id);
  let content: { text: string | null; note: string | null; language: string } = {
    text: null,
    note: null,
    language: '',
  };
  try {
    const file = await getArtifactFileContent(tenantId, projectId, id);
    content = file.isBinary
      ? { text: null, note: `Binary file (${file.sizeBytes} bytes).`, language: '' }
      : { text: file.content, note: null, language: file.language };
  } catch (e) {
    content = {
      text: null,
      note: e instanceof Error ? e.message : 'The file could not be read.',
      language: '',
    };
  }
  const printedAt = new Date().toISOString();
  const title = artifact.entityName || artifact.artifactPath;
  const builder = new DocBuilder()
    .cover('Artifact', title, [
      ['Path', artifact.artifactPath],
      ['Type', String(artifact.artifactType)],
      [
        'Spec',
        artifact.specCode ? `${artifact.specCode} — ${artifact.specTitle ?? ''}` : artifact.specId,
      ],
      ['Content hash', artifact.contentHash],
      ['Updated', docTime(artifact.updatedAt)],
    ])
    .section('tracking', 'Tracking')
    .table(
      null,
      ['Field', 'Value'],
      [
        ['Entity', artifact.entityName],
        ['Generator', artifact.generatorVersion],
        ['Template', artifact.templateVersion],
        ['Glossary term', artifact.glossaryTermId ?? '—'],
        ['Source requirement', artifact.sourceRequirementId ?? '—'],
        ['Source conversation', artifact.sourceConversationId ?? '—'],
        ['Owner', artifact.ownerUserId ?? '—'],
        ['Created', docTime(artifact.createdAt)],
      ]
    )
    .section('content', 'Content');
  if (content.note) builder.text(null, content.note);
  else builder.code(null, content.text, content.language);
  const built = builder.build();
  return {
    kindLabel: 'Artifact',
    code: artifact.artifactPath,
    title,
    revision: artifact.updatedAt,
    describeRevision: asOf,
    staleNote: 'Artifacts keep no revision history.',
    footer: footer(
      artifact.artifactPath,
      `updated ${docTime(artifact.updatedAt)}`,
      null,
      printedAt
    ),
    buildKey: `${artifact.id}/${artifact.updatedAt}/${artifact.contentHash}`,
    content: () => ({
      blocks: built.blocks.map((block) => block.cloneNode(true) as HTMLElement),
      toc: built.toc,
    }),
  } satisfies LoadedDoc;
};
