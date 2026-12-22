# Vector community catalog (Supabase)

This folder contains the hosted backend schema and Edge Function source. The desktop client bundles only the project's public publishable key and URL. Never put a Supabase secret or service-role key in Vector Launcher or this repository.

## Current deployment status

The schema and both catalog Edge Functions are deployed to the existing `boevaya-arena` Supabase project in `eu-central-1`, repurposed for Vector Catalog. The former game tables (`arena_profiles`, `arena_brawler_progress`, `arena_match_results`) and `arena_record_match` routine were removed after confirming the tables contained no rows. The old `arena-api` endpoint is retained as a retired stub returning HTTP 410; the available deployment integration does not expose a function-delete operation. Supabase-managed `auth`, `storage`, and `vault` schemas remain intact.

## Backend components

- Auth: email + password Vector ID. Supabase Auth handles passwords; email confirmation should remain enabled.
- vector_profiles: one display nickname per authenticated Vector ID, with owner-only RLS and least-privilege table grants.
- modpacks: owner, archive hash, metadata and visibility. New rows must be private. Anonymous clients can only read published rows; authenticated owners can edit descriptive metadata only. Table grants revoke permissive PUBLIC defaults.
- Storage bucket modpacks: private ZIP storage. Owner-only object policies; no public object URLs.
- modpack-publish: authenticated Edge Function. It verifies the JWT and confirmed email, checks the owner/profile/archive, then stamps the public author nickname and publication time server-side.
- modpack-download: public Edge Function. It returns a five-minute signed URL only when the requested catalogue record is published.

## Deployment checklist

1. Choose the intended Supabase project and inventory existing app-specific objects before removing or repurposing them.
2. Apply schema.sql to that project.
3. Deploy modpack-publish with JWT verification enabled.
4. Deploy modpack-download with JWT verification disabled. The function itself checks is_public = true before creating a signed URL.
5. Run Supabase security checks and verify RLS on public tables and Storage.
6. Keep email confirmation enabled. Confirm the project's **Authentication → Emails → SMTP Settings** configuration before inviting users. Supabase's built-in email service is restricted to organization team addresses and is intended for development; configure custom SMTP for general registrations. Never put SMTP credentials in the launcher or repository.
7. The official launcher build bundles this deployment's public URL and publishable key. For another project, override them in `%AppData%\\VectorLauncher\\community-catalog.json` with:

    {
      "projectUrl": "https://YOUR_PROJECT_REF.supabase.co",
      "publishableKey": "sb_publishable_YOUR_PUBLIC_KEY"
    }

The values above are public client configuration. No secret/service-role key belongs in this file. The launcher also reads VECTOR_SUPABASE_URL and VECTOR_SUPABASE_PUBLISHABLE_KEY environment variables for developer/test setups.

## Publication flow

1. The player creates a Vector ID. Supabase Auth handles the password; Vector never stores it.
2. On first verified login, Vector creates the caller's vector_profiles row. RLS restricts it to the caller.
3. When the creator clicks Publish and confirms, Vector inserts a private metadata row and uploads the ZIP to the owner's Storage path.
4. Only after upload, modpack-publish checks the confirmed email, owner ID, Storage path and profile nickname. It records published_by_nickname_snapshot and makes the row public.
5. The public catalogue reads only published rows. Downloads go through modpack-download, which returns a five-minute signed URL from the private bucket.

The author shown in the public catalogue comes from the immutable server-side publication snapshot, not from editable local settings or user_metadata.