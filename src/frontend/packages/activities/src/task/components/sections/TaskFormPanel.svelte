<!-- Section: TaskFormPanel — Tasks > My Tasks/Category/Backlog, Projects > Tasks -->
<script lang="ts">
  import { Button, Icon, IconButton, Input, Combobox, Select, Textarea } from '@sddp/ui';
  import type { ComboboxOption } from '@sddp/ui';
  import { createConfirmation } from '@sddp/shell';
  import { getAuthState } from '@sddp/shell/auth';
  import type { Task, TaskStatus, TaskPriority, TaskCategory } from '../../types';
  import { TASK_STATUS_STYLES, TASK_PRIORITY_STYLES } from '../../types';
  import ContentYamlTools from '../../../shared/content/ContentYamlTools.svelte';
  import {
    contentFileName,
    downloadText,
    type ContentBody,
  } from '../../../shared/content/content-import';
  import { decodeTaskContent, encodeTaskContent, getCategories } from '../../services/TaskService';
  import {
    taskContent,
    taskContentDiagnostics,
    type ProjectTaskFormFields,
  } from '../../utils/task-yaml-form';

  interface Props {
    task?: Task | null;
    mode: 'create' | 'edit';
    projectId?: string;
    projectName?: string;
    defaultStatus?: TaskStatus;
    defaultCategoryId?: string;
    allowBacklogStatus?: boolean;
    memberCandidates?: ComboboxOption[];
    onSave?: (data: TaskFormData) => void | Promise<void>;
    onCancel?: () => void;
    class?: string;
  }

  export interface TaskFormData {
    title: string;
    description: string;
    status: TaskStatus;
    priority: TaskPriority;
    assigneeId: string;
    estimatedHours: number;
    projectId?: string;
    projectFields?: ProjectTaskFormFields;
  }

  let {
    task = null,
    mode,
    projectId = '',
    projectName = '',
    defaultStatus = 'ToDo',
    defaultCategoryId = '',
    allowBacklogStatus = false,
    memberCandidates = [],
    onSave,
    onCancel,
    class: className = '',
  }: Props = $props();

  const formId = `task-form-${Math.random().toString(36).substring(2, 9)}`;
  const titleId = `${formId}-title`;
  const descriptionId = `${formId}-description`;
  const assigneeFieldId = `${formId}-assignee`;
  const estimatedHoursId = `${formId}-estimated-hours`;

  // Form state
  let title = $state('');
  let description = $state('');
  let status = $state<TaskStatus>('ToDo');
  let priority = $state<TaskPriority>('Medium');
  let assigneeId = $state('');
  let estimatedHours = $state(0);
  let dueDate = $state('');
  let categoryId = $state('');
  let acceptanceCriteria = $state<string[]>([]);
  let categories = $state<TaskCategory[]>([]);
  let categoryError = $state('');
  let saving = $state(false);
  const tenantId = $derived(getAuthState().user?.tenantId ?? '');
  const formProjectId = $derived(task?.projectId || projectId);
  const projectForm = $derived(!!formProjectId);
  const currentAssigneeOptions = $derived(
    assigneeId && !memberCandidates.some((option) => option.value === assigneeId)
      ? [
          ...memberCandidates,
          {
            value: assigneeId,
            label:
              task?.assignee?.id === assigneeId ? (task.assignee.name ?? assigneeId) : assigneeId,
          },
        ]
      : memberCandidates
  );
  const categoryOptions = $derived([
    { value: '', label: 'None' },
    ...categories.map((category) => ({ value: category.id, label: category.name })),
    ...(categoryId && !categories.some((category) => category.id === categoryId)
      ? [{ value: categoryId, label: categoryId }]
      : []),
  ]);

  $effect(() => {
    if (!tenantId || !formProjectId) return;
    let current = true;
    categories = [];
    categoryError = '';
    getCategories(tenantId)
      .then((loaded) => {
        if (current) categories = loaded;
      })
      .catch(() => {
        if (current) categoryError = 'Task categories could not be loaded.';
      });
    return () => {
      current = false;
    };
  });

  const statusOptions = $derived.by(() => {
    const base = ['ToDo', 'InProgress', 'Done'] as const;
    const includeBacklog =
      allowBacklogStatus ||
      defaultStatus === 'Backlog' ||
      task?.status === 'Backlog' ||
      status === 'Backlog';
    return includeBacklog ? (['Backlog', ...base] as const) : base;
  });

  // Tab hosts spread their props, so activating a panel re-reads every prop. Deriveds compare the
  // values: only a real change may reset the form and discard what the user typed.
  const sourceTask = $derived(task);
  const initialCategoryId = $derived(defaultCategoryId);
  const initialStatus = $derived(
    defaultStatus === 'Backlog' && !allowBacklogStatus ? 'ToDo' : defaultStatus
  );

  // Reset form when task changes
  $effect(() => {
    const task = sourceTask;
    if (task) {
      title = task.title;
      description = task.description;
      status = task.status;
      priority = task.priority;
      assigneeId = task.assignee?.id ?? '';
      estimatedHours = task.estimatedHours;
      dueDate = task.dueDate ?? '';
      categoryId = task.categoryId ?? '';
      acceptanceCriteria = task.acceptanceCriteria.map((criterion) => criterion.description);
    } else {
      title = '';
      description = '';
      status = initialStatus;
      priority = 'Medium';
      assigneeId = '';
      estimatedHours = 0;
      dueDate = '';
      categoryId = initialCategoryId;
      acceptanceCriteria = [];
    }
  });

  const hoursText = $derived(String(estimatedHours ?? 0));
  const hoursValid = $derived(/^(?:0|[1-9][0-9]{0,7})(?:\.[0-9]{1,2})?$/.test(hoursText));
  const isValid = $derived(
    title.trim().length > 0 && (!projectForm || (Array.from(title).length <= 500 && hoursValid))
  );

  const yamlScope = () => `${tenantId}/${formProjectId}/${mode}/${task?.id ?? ''}`;
  const { confirmAction } = createConfirmation(yamlScope);

  async function fillYaml(body: ContentBody): Promise<string[] | null> {
    const scope = yamlScope();
    const decoded = await decodeTaskContent(tenantId, formProjectId, 'yaml', body);
    if (scope !== yamlScope() || saving) return null;
    if (
      (title ||
        description ||
        assigneeId ||
        categoryId ||
        dueDate ||
        estimatedHours ||
        acceptanceCriteria.length ||
        priority !== 'Medium') &&
      !(await confirmAction('Replace the values in this form with the YAML content?', {
        title: 'Fill form from YAML',
        confirmLabel: 'Replace values',
      }))
    )
      return null;
    if (scope !== yamlScope() || saving) return null;
    const fields = decoded.content.fields;
    title = fields.title;
    description = fields.description;
    priority = fields.priority;
    assigneeId = fields.assigneeId.toLowerCase();
    categoryId = fields.categoryId.toLowerCase();
    estimatedHours = Number(fields.estimatedHours);
    dueDate = fields.dueDate;
    acceptanceCriteria = [...fields.acceptanceCriteria];
    return taskContentDiagnostics(decoded, task ?? undefined);
  }

  async function exportYaml(): Promise<void> {
    const scope = yamlScope();
    const content = taskContent(
      {
        title,
        description,
        priority,
        assigneeId,
        estimatedHours: hoursText,
        dueDate,
        categoryId,
        acceptanceCriteria,
      },
      task ?? undefined
    );
    const { text } = await encodeTaskContent(tenantId, formProjectId, 'yaml', content);
    if (scope === yamlScope())
      downloadText(
        text,
        contentFileName(task ? `Task #${task.id.slice(-4)}` : title || 'new-task', 'task', 'yaml'),
        'yaml'
      );
  }

  async function handleSubmit() {
    if (!isValid || saving) return;

    saving = true;
    try {
      await onSave?.({
        title: projectForm ? title : title.trim(),
        description: projectForm ? description : description.trim(),
        status,
        priority,
        assigneeId,
        estimatedHours: estimatedHours ?? 0,
        projectId: formProjectId || undefined,
        projectFields: projectForm
          ? {
              dueDate,
              categoryId,
              acceptanceCriteria: [...acceptanceCriteria],
              expectedUpdatedAt: task?.updatedAt,
            }
          : undefined,
      });
    } finally {
      saving = false;
    }
  }

  function handleKeydown(event: KeyboardEvent) {
    if (event.key === 'Escape') {
      onCancel?.();
    }
  }
</script>

<!-- svelte-ignore a11y_no_static_element_interactions -->
<div
  class="flex flex-col h-full bg-[var(--color-bg-secondary)] border-l border-[var(--color-border-primary)] {className}"
  onkeydown={handleKeydown}
>
  <!-- Header -->
  <div
    class="flex-shrink-0 flex items-center justify-between min-h-12 px-4 bg-[var(--color-bg-primary)] border-b border-[var(--color-border-primary)]"
  >
    <div class="flex items-center gap-2 min-w-0">
      <Icon name="check-square" size="sm" class="text-[var(--color-text-tertiary)]" />
      <span class="text-sm font-medium text-[var(--color-text-primary)] truncate">
        {mode === 'create' ? 'New Task' : 'Edit Task'}
      </span>
      {#if projectName}
        <span class="text-xs text-[var(--color-text-tertiary)] truncate">{projectName}</span>
      {/if}
    </div>
    <div class="flex items-center gap-1 flex-shrink-0">
      <IconButton
        icon="check"
        variant="success"
        size="sm"
        title={mode === 'create' ? 'Create' : 'Save'}
        onclick={handleSubmit}
        disabled={!isValid || saving}
      />
      <IconButton icon="x" variant="ghost" size="sm" title="Cancel" onclick={() => onCancel?.()} />
    </div>
  </div>

  <!-- Form -->
  <div class="flex-1 overflow-y-auto p-3 space-y-3">
    {#if tenantId && projectForm}
      <ContentYamlTools
        label="Task YAML"
        testId="task-yaml-tools"
        disabled={saving}
        onFill={fillYaml}
        onExport={exportYaml}
      />
    {/if}
    <!-- Title -->
    <div>
      <label
        for={titleId}
        class="block text-sm font-medium text-[var(--color-text-secondary)] mb-1"
      >
        Title <span class="text-red-500">*</span>
      </label>
      <Input
        type="text"
        id={titleId}
        bind:value={title}
        placeholder="Enter task title"
        class="w-full"
      />
    </div>

    <!-- Description -->
    <div>
      <label
        for={descriptionId}
        class="block text-sm font-medium text-[var(--color-text-secondary)] mb-1"
      >
        Description
      </label>
      <Textarea
        id={descriptionId}
        bind:value={description}
        placeholder="Enter task description"
        rows={3}
        resize="none"
      />
    </div>

    <!-- Status -->
    <div>
      <span class="block text-sm font-medium text-[var(--color-text-secondary)] mb-2">
        Status
      </span>
      <div class="flex flex-wrap gap-2">
        {#each statusOptions as s (s)}
          {@const style = TASK_STATUS_STYLES[s]}
          <Button
            variant="unstyled"
            class="flex items-center gap-1.5 px-3 py-1.5 text-sm rounded-lg border transition-colors
              {status === s
              ? `${style.bgColor} ${style.color} ${style.borderColor}`
              : 'border-[var(--color-border-primary)] bg-[var(--color-bg-primary)] text-[var(--color-text-secondary)] hover:bg-[var(--color-bg-tertiary)]'}"
            onclick={() => (status = s)}
          >
            <Icon name={style.icon} size="sm" />
            {style.label}
          </Button>
        {/each}
      </div>
    </div>

    <!-- Priority -->
    <div>
      <span class="block text-sm font-medium text-[var(--color-text-secondary)] mb-2">
        Priority
      </span>
      <div class="flex flex-wrap gap-2">
        {#each ['Urgent', 'High', 'Medium', 'Low'] as const as p (p)}
          {@const style = TASK_PRIORITY_STYLES[p]}
          <Button
            variant="unstyled"
            class="flex items-center gap-1.5 px-3 py-1.5 text-sm rounded-lg border transition-colors
              {priority === p
              ? `${style.bgColor} ${style.color} ${style.borderColor}`
              : 'border-[var(--color-border-primary)] bg-[var(--color-bg-primary)] text-[var(--color-text-secondary)] hover:bg-[var(--color-bg-tertiary)]'}"
            onclick={() => (priority = p)}
          >
            <Icon name={style.icon} size="sm" />
            {style.label}
          </Button>
        {/each}
      </div>
    </div>

    <!-- Assignee -->
    <div>
      <Combobox
        label="Assignee"
        id={assigneeFieldId}
        options={currentAssigneeOptions}
        bind:value={assigneeId}
        placeholder="Search by name..."
        hint="Person responsible for this task"
      />
    </div>

    <!-- Estimated Hours -->
    <div>
      <label
        for={estimatedHoursId}
        class="block text-sm font-medium text-[var(--color-text-secondary)] mb-1"
      >
        Estimated Hours
      </label>
      <div class="flex items-center gap-2">
        <Input
          type="number"
          id={estimatedHoursId}
          bind:value={estimatedHours}
          min="0"
          step={projectForm ? '0.01' : '0.5'}
          error={projectForm && !hoursValid
            ? 'Enter hours with up to two decimal places.'
            : undefined}
          class="w-24"
        />
        <span class="text-sm text-[var(--color-text-tertiary)]">hours</span>
      </div>
    </div>
    {#if projectForm}
      <Input type="date" label="Due Date" bind:value={dueDate} />
      <Select
        label="Category"
        placeholder=""
        options={categoryOptions}
        bind:value={categoryId}
        error={categoryError || undefined}
      />
      <div class="space-y-2">
        <p class="text-sm font-medium text-[var(--color-text-secondary)]">Acceptance Criteria</p>
        {#each acceptanceCriteria as _, index (index)}
          <div class="flex items-start gap-2">
            <div class="min-w-0 flex-1">
              <Textarea
                label={`Criterion ${index + 1}`}
                rows={2}
                bind:value={acceptanceCriteria[index]}
              />
            </div>
            <IconButton
              icon="trash"
              size="sm"
              variant="ghost"
              title={`Remove criterion ${index + 1}`}
              onclick={() => acceptanceCriteria.splice(index, 1)}
            />
          </div>
        {/each}
        <Button size="sm" variant="secondary" onclick={() => acceptanceCriteria.push('')}
          >Add criterion</Button
        >
      </div>
    {/if}
  </div>
</div>
