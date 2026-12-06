import type { TaskPriority } from './task.types';

export interface TaskContentFields {
  title: string;
  description: string;
  priority: TaskPriority;
  assigneeId: string;
  estimatedHours: string;
  dueDate: string;
  categoryId: string;
  acceptanceCriteria: string[];
}

export interface TaskContent {
  schemaVersion: 1;
  kind: 'sddp.task';
  source: { taskId?: string | null; updatedAt?: string | null };
  fields: TaskContentFields;
}
