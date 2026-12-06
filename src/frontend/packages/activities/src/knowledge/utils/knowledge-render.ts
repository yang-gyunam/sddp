/**
 * Read-only rendering of Knowledge page content (TipTap JSON). The hub view and the Doc tab both
 * render through these extensions so a page prints as it reads.
 */
import { generateHTML, mergeAttributes, Node, type JSONContent } from '@tiptap/core';
import StarterKit from '@tiptap/starter-kit';
import { Table } from '@tiptap/extension-table';
import { TableRow } from '@tiptap/extension-table-row';
import { TableCell } from '@tiptap/extension-table-cell';
import { TableHeader } from '@tiptap/extension-table-header';

export const knowledgeEntityMention = Node.create({
  name: 'sddpEntityMention',
  group: 'inline',
  inline: true,
  atom: true,
  addAttributes() {
    return {
      entityType: {
        default: 'Spec',
        parseHTML: (element) => element.getAttribute('data-sddp-entity-type') ?? 'Spec',
        renderHTML: (attributes) => ({
          'data-sddp-entity-type': attributes.entityType,
        }),
      },
      entityId: {
        default: '',
        parseHTML: (element) => element.getAttribute('data-sddp-entity-id') ?? '',
        renderHTML: (attributes) => ({
          'data-sddp-entity-id': attributes.entityId,
        }),
      },
    };
  },
  parseHTML() {
    return [{ tag: 'span[data-sddp-entity-id]' }];
  },
  renderHTML({ HTMLAttributes }) {
    return [
      'span',
      mergeAttributes(HTMLAttributes, {
        class: 'sddp-entity-mention',
      }),
      `@${HTMLAttributes.entityType}`,
    ];
  },
});

export const knowledgeRenderingExtensions = [
  StarterKit.configure({ heading: { levels: [1, 2, 3] } }),
  Table.configure({ resizable: true }),
  TableRow,
  TableCell,
  TableHeader,
  knowledgeEntityMention,
];

export function knowledgeContentToHtml(content: JSONContent): string {
  return generateHTML(content, knowledgeRenderingExtensions);
}
