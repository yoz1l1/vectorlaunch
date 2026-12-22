# Vector community catalog (Supabase)

This folder contains the hosted backend schema and Edge Function source. The desktop client bundles only the project's public publishable key and URL. Never put a Supabase secret or service-role key in Vector Launcher or this repository.

## Current deployment status

The schema and both catalog Edge Functions are deployed to the existing `boevaya-arena` Supabase project in `eu-central-1`, repurposed for Vector Catalog. The former game tables (`arena_profiles`, `arena_brawler_progress`, `arena_match_results`) and `arena_record_match` routine were removed after confirming the tables contained no rows. The old `arena-api` endpoint is retained as a retired stub returning HTTP 410; the available deployment integration does not expose a function-delete operation. Supabase-managed `auth`, `storage`, and `vault` schemas remain intact.

## Backend components

- `modpacks`: public metadata is readable by anonymous clients only when `is_public = true`. RLS and least-privilege grants remain enabled.
- Storage bucket `modpacks`: private ZIP storage. Public object URLs are not used.
- `modpack-download`: public Edge Function (`verify_jwt = false)). It checks that the requested row is published, then returns a five-minute signed URL.
- `vector_profiles`, Supabase Auth and `modpack-publish` are legacy backend components. The current launcher does not call Auth, does not create player accounts, and does not expose upload or publishing UI.
- Player-facing browsing and downloading do not require SMTP, email confirmation, a password, or an account.

## Deployment checklist

1. Choose the intended Supabase project and inventory existing app-specific objects before removing or repurposing them.
2. Apply schema.sql to that project.
4. Deploy modpack-download with JWT verification disabled. The function itself checks is_public = true before creating a signed URL.
5. Run Supabase security checks and verify RLS on public tables and Storage.
6. SMTP is not required for the current launcher catalogue because players do not register or sign in.
7. The official launcher build bundles this deployment's public URL and publishable key. For another project, override them in `%AppData%\\VectorLauncher\\community-catalog.json` with:

    {
      "projectUrl": "https://YOUR_PROJECT_REF.supabase.co",
      "publishableKey": "sb_publishable_YOUR_PUBLIC_KEY"
    }

The values above are public client configuration. No secret/service-role key belongs in this file. The launcher also reads VECTOR_SUPABASE_URL and VECTOR_SUPABASE_PUBLISHABLE_KEY environment variables for developer/test setups.

## Public catalogue flow

1. A trusted administrative process prepares the ZIP and its catalogue metadata. No player-facing publish flow exists in Vector Launcher.
2. Only records explicitly marked `is_public = true` are visible to anonymous clients.
3. The launcher queries public metadata using the publishable key and downloads through `modpack-download`.
4. The Edge Function returns a short-lived signed URL for the private ZIP object. The launcher validates HTTPS host, archive size, SHA-256 and ZIP structure before import.

Never put a Supabase secret or service-role key in the launcher or distribute it to players. A separate administrative publishing workflow is not part of this desktop client.
