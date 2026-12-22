# Vector community catalog (Supabase)

The desktop client bundles only the project's public URL and publishable key. Never put a Supabase secret or service-role key in Vector Launcher or this repository.

## Current deployment

The Supabase project in eu-central-1 now provides a public metadata catalogue for Google Drive links. Modpack ZIP files are stored in the individual creators' Google Drive accounts; Supabase stores only catalogue metadata and a canonical Drive file URL.

Legacy modpacks, vector_profiles, Supabase Auth and the private Storage bucket remain in place for compatibility with the earlier prototype. The current launcher no longer uses registration, login, private ZIP uploads, signed download URLs or SMTP.

## Catalogue access and publication

- community_modpacks: anonymous users can read only explicit public metadata columns for rows where is_public = true. The owner_token_hash column is never exposed. Direct INSERT/UPDATE/DELETE are not granted to anon or authenticated.
- modpack-submit: public Edge Function with JWT verification disabled. It accepts only HTTPS file links from the exact host drive.google.com, canonicalizes the URL, rejects duplicates, applies a three-actions-per-hour per-client-address quota, and requires a fresh 256-bit owner token for each new publication.
- modpack-manage: public Edge Function with JWT verification disabled. It accepts edits only when the submitted owner token matches the HMAC-SHA256 owner-token hash stored on the row. The raw token is stored by the launcher only after Windows DPAPI protection in the local modpack metadata file.
- mods_list stores a bounded newline-separated list of .jar names extracted from the author's local workspace or ZIP archive. It is optional display metadata, not a trusted file manifest.
- private.community_submission_limits: stores only HMAC-SHA256 hashes of client addresses and quota counters; raw IP addresses are not stored.
- consume_community_submission_quota: SECURITY DEFINER RPC with a fixed empty search path. Execute is revoked from PUBLIC, anon and authenticated; only service_role can call it.
- Public catalogue reads use the project's publishable key. No service-role key is shipped to the desktop client.

## Link and malware safety

The launcher and function validate HTTPS, the exact drive.google.com hostname, and Google Drive single-file URL formats (/file/d/.../view, /open?id=..., /uc?id=...). Subdomains, deceptive suffixes, other sites, folders and unsupported paths are rejected. The original URL is reduced to a canonical Drive file URL; arbitrary query parameters and fragments are not carried forward. A valid Drive URL does not prove that the file is safe, available to everyone, or actually a ZIP. Google Drive may display a permission page or a download warning.

The launcher asks for confirmation before opening each external Drive page and explicitly warns that it does not scan archive contents for malware. Users should only download files from trusted creators. Creator nicknames are taken from the launcher's current nickname field and are self-declared, not identity-verified. Publication edits require the original per-publication owner token; changing a nickname does not transfer ownership. If the local modpack metadata or DPAPI-protected owner token is lost, the launcher cannot edit that publication.

## Deployment checklist

1. Apply schema.sql to a new project or apply the equivalent database migration to an existing project.
2. Deploy modpack-submit and modpack-manage with verify_jwt = false. Both use the server-side Supabase secret only inside the Edge Function.
3. Keep the catalogue RLS policy and the column-level public SELECT grant. Never grant the owner_token_hash column to anon/authenticated.
4. Verify anonymous SELECT of public fields works, owner_token_hash is unreadable, anonymous INSERT/UPDATE does not, and the service-only quota RPC cannot be executed by anon/authenticated.
5. The launcher bundles only the public project URL and publishable key. For another project, override them in the VectorLauncher community-catalog.json configuration file.

The launcher also reads VECTOR_SUPABASE_URL and VECTOR_SUPABASE_PUBLISHABLE_KEY for developer/test setups. Do not put secret/service-role keys in this file.
