<!--
  ArtifactForm Component
  Form for creating/editing artifact tracking records.
  Follows GlossaryForm pattern with CollapsibleGroup sections.
-->
<script lang="ts">
  import type { Artifact } from '../../types';
  import type { ArtifactContentFields } from '../../types/artifact-content';
  import { ARTIFACT_TYPES, ARTIFACT_TYPE_STYLES } from '../../types';
  import { decodeArtifactContent, encodeArtifactContent } from '../../services/ArtifactService';
  import {
    artifactContent,
    artifactContentDiagnostics,
    artifactFormValues,
    artifactPathForWrite,
  } from '../../utils/artifact-yaml-form';
  import ContentYamlTools from '../../../shared/content/ContentYamlTools.svelte';
  import {
    contentFileName,
    downloadText,
    type ContentBody,
  } from '../../../shared/content/content-import';
  import { Button, Input, Combobox } from '@sddp/ui';
  import type { ComboboxOption } from '@sddp/ui';
  import { CollapsibleGroup, createConfirmation } from '@sddp/shell';
  import ArtifactTypeIcon from './ArtifactTypeIcon.svelte';

  interface Props {
    loading?: boolean;
    artifact?: Artifact | null;
    projectId: string;
    tenantId: string;
    memberCandidates?: ComboboxOption[];
    conversationCandidates?: ComboboxOption[];
    conversationSearchLoading?: boolean;
    requirementCandidates?: ComboboxOption[];
    requirementSearchLoading?: boolean;
    specCandidates?: ComboboxOption[];
    specSearchLoading?: boolean;
    glossaryCandidates?: ComboboxOption[];
    glossarySearchLoading?: boolean;
    onSearchConversation?: (query: string) => void;
    onSearchRequirement?: (query: string) => void;
    onSearchSpec?: (query: string) => void;
    onSearchGlossary?: (query: string) => void;
    onSubmit?: (data: ArtifactContentFields) => void;
    id?: string;
    class?: string;
  }

  let {
    loading = false,
    artifact = null,
    projectId,
    tenantId,
    memberCandidates = [],
    conversationCandidates = [],
    conversationSearchLoading = false,
    requirementCandidates = [],
    requirementSearchLoading = false,
    specCandidates = [],
    specSearchLoading = false,
    glossaryCandidates = [],
    glossarySearchLoading = false,
    onSearchConversation,
    onSearchRequirement,
    onSearchSpec,
    onSearchGlossary,
    onSubmit,
    id: formId = 'artifact-form',
    class: className = '',
  }: Props = $props();

  // CollapsibleGroup state
  let basicExpanded = $state(true);
  let referencesExpanded = $state(true);

  // eslint-disable-next-line svelte/prefer-writable-derived
  let formData = $state<ArtifactContentFields>(artifactFormValues());
  $effect(() => {
    formData = artifactFormValues(artifact);
  });

  const isFormValid = $derived(
    formData.specId.trim().length > 0 &&
      formData.artifactPath.trim().length > 0 &&
      !!(formData.entityName.trim() || (artifact && artifact.entityName === formData.entityName))
  );
  const yamlScope = () =>
    `${tenantId}/${projectId}/${artifact?.id ?? ''}/${artifact?.updatedAt ?? ''}`;
  const { confirmAction } = createConfirmation(yamlScope);

  function withCurrent(options: ComboboxOption[], id: string): ComboboxOption[] {
    return id && !options.some((option) => option.value === id)
      ? [...options, { value: id, label: id }]
      : options;
  }

  function handleSubmit() {
    if (!isFormValid || loading) return;
    const artifactPath = artifactPathForWrite(formData.artifactPath, artifact?.artifactPath);
    onSubmit?.({ ...formData, artifactPath });
  }

  async function fillYaml(body: ContentBody): Promise<string[] | null> {
    const scope = yamlScope();
    const decoded = await decodeArtifactContent(tenantId, projectId, 'yaml', body);
    if (loading || scope !== yamlScope()) return null;
    const { artifactType, ...values } = formData;
    if (
      (artifactType !== 'Entity' || Object.values(values).some(Boolean)) &&
      !(await confirmAction('Replace the values in this form with the YAML content?', {
        title: 'Fill form from YAML',
        confirmLabel: 'Replace values',
      }))
    )
      return null;
    if (loading || scope !== yamlScope()) return null;
    const fields = decoded.content.fields;
    formData = {
      ...fields,
      specId: fields.specId.toLowerCase(),
      glossaryTermId: fields.glossaryTermId.toLowerCase(),
      sourceConversationId: fields.sourceConversationId.toLowerCase(),
      sourceRequirementId: fields.sourceRequirementId.toLowerCase(),
      ownerUserId: fields.ownerUserId.toLowerCase(),
    };
    return artifactContentDiagnostics(decoded, artifact);
  }

  async function exportYaml(): Promise<void> {
    const scope = yamlScope();
    const content = artifactContent(formData, artifact);
    const { text } = await encodeArtifactContent(tenantId, projectId, 'yaml', content);
    if (scope === yamlScope()) {
      downloadText(
        text,
        contentFileName(
          formData.artifactPath || formData.entityName || 'new-artifact',
          'artifact',
          'yaml'
        ),
        'yaml'
      );
    }
  }
</script>

<form
  id={formId}
  novalidate
  class="flex flex-col gap-4 {className}"
  onsubmit={(e) => {
    e.preventDefault();
    handleSubmit();
  }}
>
  {#if tenantId && projectId}
    <ContentYamlTools
      label="Artifact YAML"
      testId="artifact-yaml-tools"
      disabled={loading}
      onFill={fillYaml}
      onExport={exportYaml}
    />
  {/if}
  <!-- Basic Information -->
  <CollapsibleGroup
    title="Basic Information"
    variant="plain"
    allowOverflow
    expanded={basicExpanded}
    onToggle={() => (basicExpanded = !basicExpanded)}
  >
    <div class="flex flex-col gap-4 pl-5 pt-2 pb-3">
      <!-- Entity Name -->
      <Input
        label="Entity Name"
        required
        bind:value={formData.entityName}
        placeholder="e.g., Spec, User, Requirement"
        hint="The domain entity this artifact represents"
      />

      <!-- Owner -->
      <Combobox
        label="Owner"
        options={withCurrent(memberCandidates, formData.ownerUserId)}
        bind:value={formData.ownerUserId}
        placeholder="Search by name..."
        hint="Person responsible for this artifact"
      />

      <!-- Artifact Type (button group) -->
      <div>
        <span class="block text-xs text-[var(--color-text-muted)] mb-1">
          Artifact Type <span class="text-[var(--color-error-500)]">*</span>
        </span>
        <div class="flex flex-wrap gap-2">
          {#each ARTIFACT_TYPES as type (type)}
            {@const style = ARTIFACT_TYPE_STYLES[type]}
            <Button
              variant="ghost"
              size="sm"
              onclick={() => (formData.artifactType = type)}
              class="rounded-lg border {formData.artifactType === type
                ? `${style.bgColor} ${style.color} ${style.borderColor}`
                : 'border-transparent'}"
            >
              <ArtifactTypeIcon {type} size={16} class="inline mr-1" />
              {style.label}
            </Button>
          {/each}
        </div>
      </div>

      <!-- Artifact Path -->
      <Input
        label="Artifact Path"
        required
        mono
        bind:value={formData.artifactPath}
        placeholder="src/backend/Sddp.Domain/Entities/Spec.cs"
        hint="Relative path from the project artifact root"
      />
    </div>
  </CollapsibleGroup>

  <!-- References -->
  <CollapsibleGroup
    title="References"
    variant="plain"
    allowOverflow
    expanded={referencesExpanded}
    onToggle={() => (referencesExpanded = !referencesExpanded)}
  >
    <div class="flex flex-col gap-4 pl-5 pt-2 pb-3">
      <!-- Source Conversation -->
      <Combobox
        label="Source Conversation"
        options={withCurrent(conversationCandidates, formData.sourceConversationId)}
        bind:value={formData.sourceConversationId}
        placeholder="Search by name..."
        hint="Link a conversation where this artifact was discussed"
        onsearch={onSearchConversation}
        loading={conversationSearchLoading}
      />

      <!-- Source Requirement -->
      <Combobox
        label="Source Requirement"
        options={withCurrent(requirementCandidates, formData.sourceRequirementId)}
        bind:value={formData.sourceRequirementId}
        placeholder="Search by code or title..."
        hint="Link a requirement this artifact fulfills"
        onsearch={onSearchRequirement}
        loading={requirementSearchLoading}
      />

      <!-- Source Spec -->
      <Combobox
        label="Source Spec"
        required
        options={withCurrent(specCandidates, formData.specId)}
        bind:value={formData.specId}
        placeholder="Search by code or title..."
        hint="The spec this artifact is generated from"
        onsearch={onSearchSpec}
        loading={specSearchLoading}
      />

      <!-- Source Glossary -->
      <Combobox
        label="Source Glossary"
        options={withCurrent(glossaryCandidates, formData.glossaryTermId)}
        bind:value={formData.glossaryTermId}
        placeholder="Search glossary terms..."
        hint="Optional glossary term linked to this artifact"
        onsearch={onSearchGlossary}
        loading={glossarySearchLoading}
      />
    </div>
  </CollapsibleGroup>
</form>
