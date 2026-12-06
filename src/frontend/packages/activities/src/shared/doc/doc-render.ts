import { fetchWithAuth } from '../api';

/** Sanitized HTML for Markdown fields (POST /projects/{projectId}/doc/markdown). Reads no data. */
export async function renderDocMarkdown(
  tenantId: string,
  projectId: string,
  fields: Record<string, string | null | undefined>
): Promise<Record<string, string>> {
  const result = await fetchWithAuth<{ html: Record<string, string> }>(
    `/projects/${encodeURIComponent(projectId)}/doc/markdown`,
    { method: 'POST', body: { fields }, tenantId, projectId }
  );
  return result.html;
}
