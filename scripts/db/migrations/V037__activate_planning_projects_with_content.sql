-- 0.12.0: content can be written only to an Active project.
-- Earlier versions accepted content in Planning projects, so installations have Planning projects
-- that are in use. Move those to Active so their users can keep working after the upgrade.
--
-- This does not apply the limit of 5 Active projects per tenant: a tenant can end up above it, and
-- then initialize and reopen are refused until it is below 5 again. Discarded projects
-- (is_active = false) and Planning projects without content stay as they are. Running it again
-- changes nothing. The trigger from 57-sync-legacy-code-bridge.sql keeps status_code_id in step.
UPDATE projects AS p
   SET status = 'active',
       updated_at = NOW()
 WHERE p.is_active
   AND p.status = 'planning'
   AND (EXISTS (SELECT 1 FROM specs WHERE specs.project_id = p.id)
        OR EXISTS (SELECT 1 FROM requirements WHERE requirements.project_id = p.id)
        OR EXISTS (SELECT 1 FROM conversations WHERE conversations.project_id = p.id)
        OR EXISTS (SELECT 1 FROM tasks WHERE tasks.project_id = p.id)
        OR EXISTS (SELECT 1 FROM glossary_terms WHERE glossary_terms.project_id = p.id)
        OR EXISTS (SELECT 1 FROM knowledge_pages WHERE knowledge_pages.project_id = p.id)
        OR EXISTS (SELECT 1 FROM diagrams WHERE diagrams.project_id = p.id));
