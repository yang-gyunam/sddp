/** Doc kinds (the `{kind}` segment of /project/{pid}/doc/{kind}/{id}) and their loaders. */
import type { DocLoader } from '../../shared/doc/doc-types';
import {
  loadArtifactDoc,
  loadGlossaryDoc,
  loadRequirementDoc,
  loadSpecDoc,
  loadTaskDoc,
} from './doc-sources-records';
import {
  loadDiagramDoc,
  loadEffortDoc,
  loadFileDoc,
  loadKnowledgeDoc,
} from './doc-sources-content';

export const DOC_KINDS = [
  'specs',
  'requirements',
  'glossary',
  'tasks',
  'artifacts',
  'knowledge',
  'diagrams',
  'files',
  'effort',
] as const;

export type DocKind = (typeof DOC_KINDS)[number];

export const DOC_LOADERS: Record<DocKind, DocLoader> = {
  specs: loadSpecDoc,
  requirements: loadRequirementDoc,
  glossary: loadGlossaryDoc,
  tasks: loadTaskDoc,
  artifacts: loadArtifactDoc,
  knowledge: loadKnowledgeDoc,
  diagrams: loadDiagramDoc,
  files: loadFileDoc,
  effort: loadEffortDoc,
};

export function isDocKind(value: string): value is DocKind {
  return (DOC_KINDS as readonly string[]).includes(value);
}
