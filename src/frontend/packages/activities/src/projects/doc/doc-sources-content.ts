/**
 * Doc loaders for content-like items: Knowledge pages, diagrams, project files and an Effort
 * member's period. Each reads the item's existing API (which enforces its permissions).
 */
import { flushSync, mount, unmount } from 'svelte';
import { DocBuilder, docTime } from '../../shared/doc/doc-blocks';
import { renderDocMarkdown } from '../../shared/doc/doc-render';
import type { DocLoader, LoadedDoc } from '../../shared/doc/doc-types';
import { getKnowledgePage, getKnowledgeVersion } from '../../knowledge/services/KnowledgeService';
import { knowledgeContentToHtml } from '../../knowledge/utils/knowledge-render';
import { getDiagram2, getDiagramVersion2 } from '../../diagrams/services/DiagramService2';
import { elementName2, elements2 } from '../../diagrams/model/model2';
import SvgDiagramRenderer2 from '../../diagrams/components/idioms/SvgDiagramRenderer2.svelte';
import type { DiagramRevision2 } from '../../diagrams/types2';
import { createProjectFilesService, fileLanguage, fileSize } from '../files/projectFiles.service';
import {
  formatDate,
  getMemberDailyEffort,
  getMembersSummary,
  getMonthBoundaries,
} from '../../effort/services/effort.service';

const printed = (parts: (string | null | undefined)[]) =>
  [...parts, `Printed ${docTime(new Date().toISOString())}`].filter(Boolean).join(' · ');

/** Parse a whole-number revision from `?version=`; anything else means "the current one". */
function revisionNumber(version: string): number | null {
  return /^[1-9]\d*$/.test(version) ? Number(version) : null;
}

const revisionLabel = (revision: string) => `Revision ${revision}`;

export const loadKnowledgeDoc: DocLoader = async ({ projectId, id, version }) => {
  const page = await getKnowledgePage(projectId, id, true);
  const requested = revisionNumber(version);
  const shown =
    requested !== null && requested !== page.revision
      ? await getKnowledgeVersion(projectId, id, requested, true)
      : null;
  const title = shown?.title ?? page.title;
  const revision = String(shown?.revision ?? page.revision);
  const html = knowledgeContentToHtml(shown?.content ?? page.content);
  const tags = shown?.tags ?? page.tags;
  const status = shown?.status ?? page.status;
  return {
    kindLabel: 'Knowledge',
    code: `rev ${shown?.revision ?? page.revision}`,
    title,
    revision,
    describeRevision: revisionLabel,
    footer: printed([page.slug, `rev ${revision}`, status]),
    buildKey: `${page.id}/${revision}/${shown?.createdAt ?? page.updatedAt}`,
    content: () =>
      new DocBuilder()
        .cover('Knowledge', title, [
          ['Slug', shown?.slug ?? page.slug],
          ['Revision', revision],
          ['Status', status],
          ['Tags', tags.length > 0 ? tags.join(', ') : '—'],
          shown ? ['Saved', docTime(shown.createdAt)] : ['Updated', docTime(page.updatedAt)],
          ['Published', page.publishedAt ? docTime(page.publishedAt) : '—'],
        ])
        .section('page', 'Page')
        .markdown(null, html)
        .section('metadata', 'Metadata')
        .table(
          null,
          ['Field', 'Value'],
          [
            ['Page ID', page.id],
            ['Current revision', String(page.revision)],
            ['Change summary', shown?.changeSummary ?? '—'],
            ['Created', docTime(page.createdAt)],
            ['Archived', docTime(page.archivedAt)],
          ]
        )
        .build(),
  } satisfies LoadedDoc;
};

/** Draw a diagram with the canvas renderer off screen and keep its SVG as a static figure. */
export function diagramFigure(model: DiagramRevision2, doc: Document = document): HTMLElement {
  const host = doc.createElement('div');
  host.style.cssText = 'position:fixed;left:-10000px;top:0;width:800px;visibility:hidden';
  doc.body.appendChild(host);
  const app = mount(SvgDiagramRenderer2, { target: host, props: { model } });
  try {
    flushSync();
    const source = host.querySelector('svg[aria-label="Diagram canvas"]');
    if (!source) throw new Error('The diagram could not be drawn.');
    const svg = source.cloneNode(true) as SVGSVGElement;
    svg.removeAttribute('class');
    svg.setAttribute('aria-label', 'Diagram');
    svg.querySelectorAll('[role="button"],[tabindex]').forEach((el) => {
      el.removeAttribute('role');
      el.removeAttribute('tabindex');
    });
    const figure = doc.createElement('figure');
    figure.className = 'doc-figure';
    figure.appendChild(svg);
    return figure;
  } finally {
    void unmount(app);
    host.remove();
  }
}

export const loadDiagramDoc: DocLoader = async ({ tenantId, projectId, id, version }) => {
  const diagram = await getDiagram2(tenantId, projectId, id);
  const requested = revisionNumber(version);
  const shown =
    requested !== null && requested !== diagram.revision
      ? await getDiagramVersion2(tenantId, projectId, id, requested)
      : null;
  const model = shown?.model ?? diagram.model;
  const title = shown?.title ?? diagram.title;
  const revision = String(shown?.revision ?? diagram.revision);
  const rows = elements2(model).map(({ ref, element }) => [
    ref.collection,
    elementName2(element),
    ref.id,
  ]);
  return {
    kindLabel: 'Diagram',
    code: `Diagram #${diagram.id.slice(-4)}`,
    title,
    revision,
    describeRevision: revisionLabel,
    footer: printed([title, `rev ${revision}`, model.diagramType]),
    buildKey: `${diagram.id}/${revision}`,
    content: () =>
      new DocBuilder()
        .cover('Diagram', title, [
          ['Type', model.diagramType],
          ['Revision', revision],
          ['Kind', diagram.kind],
          shown ? ['Saved', docTime(shown.createdAt)] : ['Updated', docTime(diagram.updatedAt)],
          ['Change summary', shown?.changeSummary ?? '—'],
        ])
        .section('figure', 'Diagram')
        .raw(null, diagramFigure(model))
        .section('elements', 'Elements')
        .table(null, ['Collection', 'Name', 'Identity'], rows)
        .section('metadata', 'Metadata')
        .table(
          null,
          ['Field', 'Value'],
          [
            ['Diagram ID', diagram.id],
            ['Current revision', String(diagram.revision)],
            ['Created', docTime(diagram.createdAt)],
          ]
        )
        .build(),
  } satisfies LoadedDoc;
};

export const loadFileDoc: DocLoader = async ({ tenantId, projectId, id, version }) => {
  const files = createProjectFilesService(projectId, { tenantId });
  const [file, history] = await Promise.all([
    files.content(id, version || undefined),
    files.history(id, version || undefined).catch(() => null),
  ]);
  const name = file.path.split('/').pop() || file.path;
  // A requested revision is what the server read the file at; the commit says where that is.
  const revision = version || file.commit;
  const markdown =
    !file.isBinary &&
    !file.tooLarge &&
    file.content !== null &&
    fileLanguage(file.path) === 'markdown'
      ? (await renderDocMarkdown(tenantId, projectId, { content: file.content })).content
      : null;
  return {
    kindLabel: 'File',
    code: file.path,
    title: name,
    revision,
    describeRevision: (value) => `Revision ${value.slice(0, 12)}`,
    footer: printed([file.path, file.commit.slice(0, 12), file.branch]),
    buildKey: `${file.path}/${file.commit}`,
    content: () => {
      const builder = new DocBuilder()
        .cover('File', name, [
          ['Path', file.path],
          ['Branch', file.branch],
          ['Commit', file.commit],
          ['Size', fileSize(file.sizeBytes)],
          [
            'Last change',
            file.lastChange
              ? `${docTime(file.lastChange.authoredAt)} · ${file.lastChange.author} · ${file.lastChange.message}`
              : '—',
          ],
        ])
        .section('content', 'Content');
      if (file.isBinary) builder.text(null, `Binary file (${fileSize(file.sizeBytes)}).`);
      else if (file.tooLarge || file.content === null)
        builder.text(null, `The file is larger than ${fileSize(file.maxBytes)} and is not shown.`);
      else if (markdown !== null) builder.markdown(null, markdown);
      else builder.code(null, file.content, fileLanguage(file.path));
      return builder
        .section('history', 'History')
        .table(
          null,
          ['Date', 'Author', 'Commit', 'Message'],
          (history?.items ?? []).map((item) => [
            docTime(item.authoredAt),
            item.authorProfile?.name ?? item.author,
            item.commit.slice(0, 12),
            item.message,
          ])
        )
        .build();
    },
  } satisfies LoadedDoc;
};

const hours = (value: number) => `${Math.round(value * 100) / 100} h`;

export const loadEffortDoc: DocLoader = async ({ projectId, id, query }) => {
  const month = getMonthBoundaries();
  const isDate = (value: string | undefined): value is string =>
    !!value && /^\d{4}-\d{2}-\d{2}$/.test(value);
  const start = isDate(query.start) ? query.start : month.start;
  const end = isDate(query.end) ? query.end : month.end;
  const [members, daily] = await Promise.all([
    getMembersSummary(projectId, start, end),
    getMemberDailyEffort(projectId, id, start, end),
  ]);
  const member = members.find((m) => m.userId === id);
  if (!member)
    throw new Error(`No effort was recorded for this member between ${start} and ${end}.`);
  const generatedAt = new Date().toISOString();
  const period = `${start} – ${end}`;
  const days = daily.filter(
    (day) => day.allocatedHours > 0 || day.spentHours > 0 || day.worklogs.length > 0
  );
  return {
    kindLabel: 'Effort',
    code: period,
    title: member.userName,
    revision: generatedAt,
    describeRevision: (value) => `the figures as of ${docTime(value)}`,
    footer: printed([member.userName, period]),
    buildKey: `${projectId}/${id}/${start}/${end}/${generatedAt}`,
    content: () =>
      new DocBuilder()
        .cover('Effort', member.userName, [
          ['Period', period],
          ['Role', member.role],
          ['Email', member.userEmail],
          ['Generated', docTime(generatedAt)],
        ])
        .section('summary', 'Summary')
        .table(
          null,
          ['Measure', 'Value'],
          [
            ['Allocated', hours(member.totalAllocated)],
            ['Spent', hours(member.totalSpent)],
            ['Remaining', hours(member.remaining)],
            ['Utilization', `${Math.round(member.utilizationRate)}%`],
            ['Requirements created', String(member.requirementsCreated)],
            ['Specs created', String(member.specsCreated)],
            ['Glossary terms created', String(member.glossaryTermsCreated)],
            ['Artifacts created', String(member.artifactsCreated)],
          ]
        )
        .section('daily', 'Daily')
        .table(
          null,
          ['Date', 'Day', 'Allocated', 'Spent', 'Notes'],
          days.map((day) => [
            formatDate(new Date(`${day.date}T00:00:00`)),
            String(day.workingDayType),
            hours(day.allocatedHours),
            hours(day.spentHours),
            [
              ...day.worklogs.map((log) => log.note).filter((note): note is string => !!note),
              day.hasConflict
                ? `Also allocated to ${(day.conflictingProjects ?? []).join(', ') || 'another project'}`
                : '',
            ]
              .filter(Boolean)
              .join(' / '),
          ])
        )
        .build(),
  } satisfies LoadedDoc;
};
