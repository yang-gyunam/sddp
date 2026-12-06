/**
 * Doc blocks for a spec, in the order of the spec detail view: Basic Information, Scope &
 * Context, Criteria & Definitions, Governance, References, Metadata.
 */
import { htmlBlocks } from '../../shared/doc/doc-html';
import { docPath, docTime } from '../../shared/doc/doc-blocks';
import type { DocContent, DocTocItem } from '../../shared/doc/doc-types';
import type { SpecDocModel } from '../types';

export const SPEC_DOC_SECTIONS = [
  { key: 'basic', label: 'Basic Information' },
  { key: 'scope', label: 'Scope & Context' },
  { key: 'criteria', label: 'Criteria & Definitions' },
  { key: 'governance', label: 'Governance' },
  { key: 'references', label: 'References' },
  { key: 'metadata', label: 'Metadata' },
] as const;

export { docTime };

/** Path of the Doc tab for a spec revision. */
export function specDocPath(projectId: string, specId: string, version?: string): string {
  return docPath(projectId, 'specs', specId, version);
}

export function specDocFooter(model: SpecDocModel): string {
  const { spec } = model;
  return `${spec.code} · v${spec.version} · ${spec.status} · Printed ${docTime(model.generatedAt)}`;
}

export function specDocBlocks(model: SpecDocModel, doc: Document = document): DocContent {
  const { spec, html } = model;
  const blocks: HTMLElement[] = [];
  const toc: DocTocItem[] = [];

  const el = <K extends keyof HTMLElementTagNameMap>(tag: K, className?: string, text?: string) => {
    const node = doc.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
  };
  const empty = () => el('p', 'doc-empty', '—');
  const section = (key: string, label: string) => {
    const heading = el('h2', 'doc-section', label);
    heading.id = `doc-${key}`;
    toc.push({ id: heading.id, label });
    blocks.push(heading);
  };
  const markdownField = (label: string, key: string) => {
    blocks.push(el('h3', 'doc-field', label));
    const parts = htmlBlocks(html[key] ?? '', doc);
    blocks.push(...(parts.length > 0 ? parts : [empty()]));
  };
  const textField = (label: string, value: string | null | undefined) => {
    blocks.push(el('h3', 'doc-field', label));
    blocks.push(value ? el('p', undefined, value) : empty());
  };
  const table = (headers: string[], rows: string[][]) => {
    const node = el('table');
    const head = el('thead');
    const headRow = el('tr');
    for (const header of headers) headRow.appendChild(el('th', undefined, header));
    head.appendChild(headRow);
    const body = el('tbody');
    for (const row of rows) {
      const tr = el('tr');
      for (const cell of row) tr.appendChild(el('td', undefined, cell));
      body.appendChild(tr);
    }
    node.append(head, body);
    return node;
  };
  const tableField = (label: string, headers: string[], rows: string[][]) => {
    blocks.push(el('h3', 'doc-field', label));
    blocks.push(rows.length > 0 ? table(headers, rows) : empty());
  };
  const owners = (spec.owners ?? '')
    .split(',')
    .map((owner) => owner.trim())
    .filter(Boolean);

  // Cover
  const cover = el('div', 'doc-cover');
  cover.appendChild(el('p', 'doc-kind', 'Specification'));
  cover.appendChild(el('h1', undefined, spec.title || 'Untitled spec'));
  const facts = el('dl');
  const fact = (term: string, value: string) =>
    facts.append(el('dt', undefined, term), el('dd', undefined, value));
  fact('Code', spec.code);
  fact('Version', `v${spec.version}`);
  fact('Status', spec.status);
  fact('Owners', owners.length > 0 ? owners.join(', ') : '—');
  fact('Created', `${docTime(spec.createdAt)} · ${spec.createdBy?.name ?? '—'}`);
  fact('Updated', `${docTime(spec.updatedAt)} · ${spec.updatedBy?.name ?? '—'}`);
  if (spec.lockedAt) fact('Locked', docTime(spec.lockedAt));
  cover.appendChild(facts);
  blocks.push(cover);

  const [basic, scope, criteria, governance, references, metadata] = SPEC_DOC_SECTIONS;
  section(basic.key, basic.label);
  markdownField('Description', 'description');
  markdownField('Decision', 'decision');

  section(scope.key, scope.label);
  markdownField('Context', 'context');
  markdownField('Scope', 'scope');
  markdownField('Out of Scope', 'outOfScope');

  section(criteria.key, criteria.label);
  markdownField('Definitions', 'definitions');
  markdownField('Acceptance Criteria', 'acceptanceCriteria');
  tableField(
    'Acceptance Conditions',
    ['Quote', 'Declaration', 'Rule', 'Expected', 'Test'],
    (spec.acceptanceConditions ?? []).map((c) => [
      c.quote,
      c.declarationIdentity,
      c.ruleId,
      c.expected,
      c.test ? `${c.test.target} ${c.test.name}` : '—',
    ])
  );

  section(governance.key, governance.label);
  blocks.push(el('h3', 'doc-field', 'Owners'));
  if (owners.length > 0) {
    const list = el('ul');
    for (const owner of owners) list.appendChild(el('li', undefined, owner));
    blocks.push(list);
  } else {
    blocks.push(empty());
  }
  markdownField('Review Trigger', 'reviewTrigger');
  tableField(
    'Sign-offs',
    ['Stakeholder', 'Role', 'Decision', 'Signed', 'Conditions / Comments'],
    model.signOffs.map((signOff) => [
      signOff.stakeholder?.name ?? signOff.stakeholder?.id ?? '—',
      String(signOff.role),
      String(signOff.decision),
      docTime(signOff.signedAt),
      [signOff.conditions, signOff.comments].filter(Boolean).join(' / ') || '—',
    ])
  );

  section(references.key, references.label);
  textField(
    'Source Requirement',
    spec.requirementId
      ? [spec.requirementCode, spec.requirementTitle].filter(Boolean).join(' — ') ||
          spec.requirementId
      : null
  );
  textField(
    'Source Conversation',
    spec.bornFromConversationId
      ? (spec.bornFromConversationName ?? spec.bornFromConversationId)
      : null
  );

  section(metadata.key, metadata.label);
  blocks.push(
    table(
      ['Field', 'Value'],
      [
        ['Spec ID', spec.id],
        ['Version', `v${spec.version}`],
        ['Status', spec.status],
        ['Created', `${docTime(spec.createdAt)} · ${spec.createdBy?.name ?? '—'}`],
        ['Updated', `${docTime(spec.updatedAt)} · ${spec.updatedBy?.name ?? '—'}`],
        ['Valid from', docTime(spec.validFrom)],
        ['Valid to', docTime(spec.validTo)],
        ['Supersedes', spec.supersedesSpecId ?? '—'],
        ['Locked', docTime(spec.lockedAt)],
      ]
    )
  );

  return { blocks, toc };
}
