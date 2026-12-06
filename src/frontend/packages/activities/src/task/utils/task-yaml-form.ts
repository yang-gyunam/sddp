import type { ContentDecodeResult } from '../../shared/content/content-import';
import type { TaskItemDetailDto, UpdateTaskRequest } from '../services/TaskService';
import type { TaskContent, TaskContentFields } from '../types/task-content';

export interface ProjectTaskFormFields {
  dueDate: string;
  categoryId: string;
  acceptanceCriteria: string[];
  expectedUpdatedAt?: string;
}

export function taskFormWriteFields(data: {
  assigneeId: string;
  estimatedHours: number;
  projectFields?: ProjectTaskFormFields;
}) {
  const fields = data.projectFields;
  if (!fields) return {};
  return {
    assigneeId: data.assigneeId,
    estimatedHours: data.estimatedHours,
    dueDate: fields.dueDate || undefined,
    categoryId: fields.categoryId,
    acceptanceCriteria: fields.acceptanceCriteria,
    ...(fields.expectedUpdatedAt
      ? { expectedUpdatedAt: fields.expectedUpdatedAt, clearDueDate: !fields.dueDate }
      : {}),
  };
}

export function taskContent(
  fields: TaskContentFields,
  saved?: { id: string; updatedAt: string }
): TaskContent {
  return {
    schemaVersion: 1,
    kind: 'sddp.task',
    source: saved ? { taskId: saved.id, updatedAt: saved.updatedAt } : {},
    fields: { ...fields, acceptanceCriteria: [...fields.acceptanceCriteria] },
  };
}

export function savedTaskFields(task: TaskItemDetailDto): TaskContentFields {
  return {
    title: task.title,
    description: task.description,
    priority: task.priority,
    assigneeId: task.assignee?.id ?? '',
    estimatedHours: String(task.estimatedHours),
    dueDate: task.dueDate ?? '',
    categoryId: task.categoryId ?? '',
    acceptanceCriteria: task.acceptanceCriteria.map((criterion) => criterion.description),
  };
}

export function taskContentDiagnostics(
  decoded: ContentDecodeResult<TaskContent>,
  saved?: { id: string; updatedAt: string }
): string[] {
  const diagnostics = [...(decoded.diagnostics ?? [])];
  const { taskId, updatedAt } = decoded.content.source;
  if (taskId && taskId !== saved?.id) {
    diagnostics.push(`This file was exported from Task #${taskId.slice(-4)}.`);
  } else if (saved && updatedAt && updatedAt !== saved.updatedAt) {
    diagnostics.push(
      `This file was exported at ${updatedAt}. The current Task was updated at ${saved.updatedAt}.`
    );
  }
  return diagnostics;
}

export function taskImportRequest(
  fields: TaskContentFields,
  expectedUpdatedAt: string
): UpdateTaskRequest {
  if (!fields.title.trim() || Array.from(fields.title).length > 500) {
    throw new Error('Task title must contain between 1 and 500 characters.');
  }
  return {
    ...fields,
    estimatedHours: Number(fields.estimatedHours),
    dueDate: fields.dueDate || undefined,
    clearDueDate: fields.dueDate === '',
    expectedUpdatedAt,
  };
}
