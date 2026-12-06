/**
 * Import adapters by item kind, for the import tab at /project/{pid}/import/{kind}/{id}
 * (spec-format-0100-design §4.6.1, §4.7). Kinds join here as their round trip lands.
 */
import type { ImportAdapter } from '../../shared/content/import-types';
import { specImportAdapter } from '../../specs/utils/spec-import';
import { requirementImportAdapter } from '../../requirements/utils/requirement-import';
import { glossaryImportAdapter } from '../../glossary/utils/glossary-import';
import { taskImportAdapter } from '../../task/utils/task-import';
import { artifactImportAdapter } from '../../artifact/utils/artifact-import';
import { knowledgeImportAdapter } from '../../knowledge/utils/knowledge-import';

export const IMPORT_KINDS = [
  'specs',
  'requirements',
  'glossary',
  'tasks',
  'artifacts',
  'knowledge',
] as const;
export type ImportKind = (typeof IMPORT_KINDS)[number];

export function isImportKind(kind: string): kind is ImportKind {
  return (IMPORT_KINDS as readonly string[]).includes(kind);
}

// Each adapter pairs its own item and content types; the tab only passes values between them.
// eslint-disable-next-line @typescript-eslint/no-explicit-any
export const IMPORT_ADAPTERS: Record<ImportKind, ImportAdapter<any, any>> = {
  specs: specImportAdapter,
  requirements: requirementImportAdapter,
  glossary: glossaryImportAdapter,
  tasks: taskImportAdapter,
  artifacts: artifactImportAdapter,
  knowledge: knowledgeImportAdapter,
};
