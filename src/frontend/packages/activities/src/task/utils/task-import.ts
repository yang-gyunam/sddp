import { importRows } from '../../shared/content/content-import';
import type { ImportAdapter } from '../../shared/content/import-types';
import { getProjectCapabilities } from '../../shared/state/projectCapabilities';
import {
  decodeTaskContent,
  encodeTaskContent,
  getTaskById,
  updateTask,
  type TaskItemDetailDto,
} from '../services/TaskService';
import type { TaskContent } from '../types/task-content';
import {
  savedTaskFields,
  taskContent,
  taskContentDiagnostics,
  taskImportRequest,
} from './task-yaml-form';

export const TASK_UPDATED_EVENT = 'sddp:task-updated';

interface TaskImportTarget {
  task: TaskItemDetailDto;
  editable: boolean;
}

export function taskImportRows(task: TaskItemDetailDto, content: TaskContent) {
  const before = savedTaskFields(task);
  const after = content.fields;
  return importRows([
    ['title', 'Title', before.title, after.title],
    ['description', 'Description', before.description, after.description],
    ['priority', 'Priority', before.priority, after.priority],
    ['assigneeId', 'Assignee', before.assigneeId, after.assigneeId.toLowerCase()],
    [
      'estimatedHours',
      'Estimated Hours',
      before.estimatedHours,
      String(Number(after.estimatedHours)),
    ],
    ['dueDate', 'Due Date', before.dueDate, after.dueDate],
    ['categoryId', 'Category', before.categoryId, after.categoryId.toLowerCase()],
    [
      'acceptanceCriteria',
      'Acceptance Criteria',
      JSON.stringify(before.acceptanceCriteria),
      JSON.stringify(after.acceptanceCriteria),
    ],
  ]);
}

export const taskImportAdapter: ImportAdapter<TaskImportTarget, TaskContent> = {
  noun: 'task',
  fileKind: 'task',
  notEditable: 'You need permission to update tasks in this project.',
  async load(ctx, id) {
    const [task, access] = await Promise.all([
      getTaskById(ctx.tenantId, id),
      getProjectCapabilities(ctx.projectId, ctx.tenantId),
    ]);
    if (
      task.tenantId !== ctx.tenantId ||
      task.projectId !== ctx.projectId ||
      access.tenantId !== ctx.tenantId ||
      access.projectId !== ctx.projectId ||
      !access.permissions.includes('task:read')
    ) {
      throw new Error('This task is unavailable in this project.');
    }
    return { task, editable: access.canWrite && access.permissions.includes('task:update') };
  },
  target: ({ task, editable }) => ({
    id: task.id,
    code: `Task #${task.id.slice(-4)}`,
    version: '',
    updatedAt: task.updatedAt,
    editable,
  }),
  decode: (ctx, format, body) => decodeTaskContent(ctx.tenantId, ctx.projectId, format, body),
  encode: async (ctx, format, { task }) =>
    (
      await encodeTaskContent(
        ctx.tenantId,
        ctx.projectId,
        format,
        taskContent(savedTaskFields(task), task)
      )
    ).text,
  rows: ({ task }, content) => taskImportRows(task, content),
  diagnostics: (decoded, { task }) => taskContentDiagnostics(decoded, task),
  async apply(ctx, { task, editable }, content, _version, expectedUpdatedAt) {
    if (!expectedUpdatedAt) throw new Error('Reload the task before applying the import.');
    const saved = await updateTask(
      ctx.tenantId,
      task.id,
      taskImportRequest(content.fields, expectedUpdatedAt)
    );
    window.dispatchEvent(new CustomEvent<TaskItemDetailDto>(TASK_UPDATED_EVENT, { detail: saved }));
    return { item: { task: saved, editable } };
  },
};
