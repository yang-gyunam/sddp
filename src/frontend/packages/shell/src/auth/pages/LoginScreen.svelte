<!--
  LoginScreen Page
  Complete login page combining layout and form
-->
<script lang="ts">
  import { LoginLayout } from '../components/layouts';
  import { LoginForm } from '../components/idioms';
  import { Button, Select, Typography } from '@sddp/ui';
  import {
    login,
    selectCookieSessionTenant,
    TenantSelectionRequiredError,
  } from '../stores/auth.store';
  import type { LoginRequest } from '../types';

  interface Props {
    onLoginSuccess?: () => void;
    logoSrc?: string;
    sessionExpired?: boolean;
    sessionUnavailable?: boolean;
    signInUrl?: string;
    signInTenantIds?: string[];
    onExternalSignIn?: () => void;
    onSessionRetry?: () => Promise<void>;
  }

  let {
    onLoginSuccess,
    logoSrc,
    sessionExpired = false,
    sessionUnavailable = false,
    signInUrl,
    signInTenantIds = [],
    onExternalSignIn,
    onSessionRetry,
  }: Props = $props();

  // Login state
  let submitError = $state<string | null>(null);
  let error = $derived(
    submitError ?? (sessionExpired ? 'Your session expired. Please sign in again.' : null)
  );
  let isLoading = $state(false);
  let tenantIds = $state<string[]>([]);
  let selectedTenant = $state('');

  $effect(() => {
    if (!signInTenantIds.includes(selectedTenant)) selectedTenant = '';
  });

  // Handle login submission
  async function handleLogin(credentials: LoginRequest) {
    submitError = null;
    isLoading = true;

    try {
      await login(credentials);
      onLoginSuccess?.();
    } catch (err) {
      tenantIds = err instanceof TenantSelectionRequiredError ? err.tenantIds : [];
      submitError = err instanceof Error ? err.message : 'An unexpected error occurred';
    } finally {
      isLoading = false;
    }
  }

  async function handleTenantSelection(event: SubmitEvent) {
    event.preventDefault();
    if (!selectedTenant || isLoading) return;
    submitError = null;
    isLoading = true;
    try {
      await selectCookieSessionTenant(selectedTenant);
      onLoginSuccess?.();
    } catch {
      submitError = 'Could not sign in to the selected tenant.';
    } finally {
      isLoading = false;
    }
  }

  async function handleSessionRetry() {
    if (isLoading) return;
    submitError = null;
    isLoading = true;
    try {
      await onSessionRetry?.();
    } finally {
      isLoading = false;
    }
  }
</script>

<LoginLayout title="Sign in to SDDP" subtitle="Spec-Driven Design Platform" {logoSrc}>
  {#if sessionUnavailable}
    <div class="space-y-4">
      <p role="alert">Could not reach the sign-in service.</p>
      <Button disabled={isLoading} onclick={handleSessionRetry}>Try again</Button>
    </div>
  {:else if signInTenantIds.length > 0}
    <form onsubmit={handleTenantSelection} class="space-y-4">
      {#if error}<p role="alert">{error}</p>{/if}
      <Select
        label="Tenant"
        placeholder="Select a tenant"
        bind:value={selectedTenant}
        options={signInTenantIds.map((id) => ({ value: id, label: id }))}
        disabled={isLoading}
        required
      />
      <Button type="submit" disabled={isLoading || !selectedTenant}>Continue</Button>
    </form>
  {:else if signInUrl}
    <div class="space-y-4">
      {#if error}<p role="alert">{error}</p>{/if}
      <a
        href={signInUrl}
        onclick={onExternalSignIn}
        class="inline-flex w-full justify-center rounded-md bg-[var(--color-accent-primary)] px-4 py-2 font-medium text-white hover:opacity-90 focus-visible:outline-2 focus-visible:outline-offset-2"
        >Continue to sign in</a
      >
    </div>
  {:else}
    <LoginForm
      onSubmit={handleLogin}
      {error}
      {isLoading}
      {tenantIds}
      onCredentialsChange={() => {
        tenantIds = [];
        submitError = null;
      }}
    />
  {/if}

  {#snippet footer()}
    {#if !signInUrl && !sessionUnavailable}
      <Typography variant="body2" color="secondary">
        Don't have an account?
        <a href="#signup" class="text-[#4338ca] hover:text-[#3730a3] hover:underline font-medium">
          Sign up
        </a>
      </Typography>
    {/if}
  {/snippet}
</LoginLayout>
