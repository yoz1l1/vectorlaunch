-- Vector Launcher community catalog bootstrap schema.
-- Apply only to a dedicated Supabase project after reviewing the deployment checklist.
-- Public metadata may be read without login. ZIP files remain in a private Storage bucket.

create table if not exists public.vector_profiles (
    id uuid primary key references auth.users(id) on delete cascade,
    nickname varchar(25) not null
        check (nickname ~ '^[A-Za-z0-9_]{3,25}$'),
    created_at timestamptz not null default now(),
    updated_at timestamptz not null default now()
);

create unique index if not exists vector_profiles_nickname_lower_uq
    on public.vector_profiles (lower(nickname));

alter table public.vector_profiles enable row level security;

drop policy if exists "Vector ID owners can read their profile" on public.vector_profiles;
create policy "Vector ID owners can read their profile"
    on public.vector_profiles for select
    to authenticated
    using ((select auth.uid()) = id);

drop policy if exists "Vector ID owners can create their profile" on public.vector_profiles;
create policy "Vector ID owners can create their profile"
    on public.vector_profiles for insert
    to authenticated
    with check ((select auth.uid()) = id);

drop policy if exists "Vector ID owners can update their profile" on public.vector_profiles;
create policy "Vector ID owners can update their profile"
    on public.vector_profiles for update
    to authenticated
    using ((select auth.uid()) = id)
    with check ((select auth.uid()) = id);

-- Supabase projects may have permissive default grants on new public tables.
-- Revoke PUBLIC as well as the API roles, then grant only what this table needs.
revoke all privileges on table public.vector_profiles from public, anon, authenticated;
grant select, insert, update on public.vector_profiles to authenticated;

create table if not exists public.modpacks (
    id uuid primary key default gen_random_uuid(),
    owner_id uuid not null references auth.users(id) on delete cascade,
    name varchar(48) not null check (length(trim(name)) between 1 and 48),
    description varchar(1200) not null default '',
    created_by_nickname_snapshot varchar(25) not null default 'Не указан',
    minecraft_version varchar(64) not null default 'Не указана',
    loader varchar(24) not null default 'Vanilla',
    archive_path text not null,
    archive_size_bytes bigint not null
        check (archive_size_bytes > 0 and archive_size_bytes <= 524288000),
    sha256 varchar(64) not null check (sha256 ~ '^[0-9a-f]{64}$'),
    is_public boolean not null default false,
    published_by_nickname_snapshot varchar(25),
    published_at timestamptz,
    created_at timestamptz not null default now(),
    updated_at timestamptz not null default now(),
    constraint modpacks_publication_fields_consistent check (
        (is_public = false and published_at is null and published_by_nickname_snapshot is null)
        or
        (is_public = true and published_at is not null and published_by_nickname_snapshot is not null)
    )
);

create index if not exists modpacks_public_published_at_idx
    on public.modpacks (published_at desc)
    where is_public = true;

create index if not exists modpacks_public_name_lower_idx
    on public.modpacks (lower(name))
    where is_public = true;

create index if not exists modpacks_owner_created_at_idx
    on public.modpacks (owner_id, created_at desc);

alter table public.modpacks enable row level security;

drop policy if exists "Public catalog and owners can read modpacks" on public.modpacks;
create policy "Public catalog and owners can read modpacks"
    on public.modpacks for select
    to anon, authenticated
    using (
        is_public = true
        or (select auth.uid()) = owner_id
    );

drop policy if exists "Owners can create private modpacks" on public.modpacks;
create policy "Owners can create private modpacks"
    on public.modpacks for insert
    to authenticated
    with check (
        (select auth.uid()) = owner_id
        and is_public = false
        and published_at is null
        and published_by_nickname_snapshot is null
    );

drop policy if exists "Owners can update their modpack metadata" on public.modpacks;
create policy "Owners can update their modpack metadata"
    on public.modpacks for update
    to authenticated
    using ((select auth.uid()) = owner_id)
    with check ((select auth.uid()) = owner_id);

drop policy if exists "Owners can delete their modpacks" on public.modpacks;
create policy "Owners can delete their modpacks"
    on public.modpacks for delete
    to authenticated
    using ((select auth.uid()) = owner_id);

-- Remove permissive default grants, including inherited PUBLIC privileges.
revoke all privileges on table public.modpacks from public, anon, authenticated;
grant select on public.modpacks to anon, authenticated;
grant insert, delete on public.modpacks to authenticated;
grant update (name, description, minecraft_version, loader, updated_at)
    on public.modpacks to authenticated;

-- Private bucket: public access is provided only through short-lived signed URLs
-- issued by the modpack-download Edge Function after a published-row check.
insert into storage.buckets (id, name, public, file_size_limit, allowed_mime_types)
values ('modpacks', 'modpacks', false, 524288000, array['application/zip'])
on conflict (id) do update
set public = false,
    file_size_limit = 524288000,
    allowed_mime_types = array['application/zip'];

drop policy if exists "Owners can read their private modpack files" on storage.objects;
create policy "Owners can read their private modpack files"
    on storage.objects for select
    to authenticated
    using (
        bucket_id = 'modpacks'
        and (storage.foldername(name))[1] = (select auth.uid())::text
    );

drop policy if exists "Owners can upload their modpack files" on storage.objects;
create policy "Owners can upload their modpack files"
    on storage.objects for insert
    to authenticated
    with check (
        bucket_id = 'modpacks'
        and (storage.foldername(name))[1] = (select auth.uid())::text
    );

drop policy if exists "Owners can replace their modpack files" on storage.objects;
create policy "Owners can replace their modpack files"
    on storage.objects for update
    to authenticated
    using (
        bucket_id = 'modpacks'
        and (storage.foldername(name))[1] = (select auth.uid())::text
    )
    with check (
        bucket_id = 'modpacks'
        and (storage.foldername(name))[1] = (select auth.uid())::text
    );

drop policy if exists "Owners can delete their modpack files" on storage.objects;
create policy "Owners can delete their modpack files"
    on storage.objects for delete
    to authenticated
    using (
        bucket_id = 'modpacks'
        and (storage.foldername(name))[1] = (select auth.uid())::text
    );

-- There is intentionally no anon SELECT policy on storage.objects.
-- A public download must always pass through modpack-download.


-- Public catalogue of Google Drive file links. Archives remain in their owners' Drive accounts.
create schema if not exists private;
revoke all on schema private from public, anon, authenticated;

create table if not exists public.community_modpacks (
    id uuid primary key default gen_random_uuid(),
    name varchar(64) not null check (length(trim(name)) between 3 and 64),
    creator_nickname varchar(32) not null check (length(trim(creator_nickname)) between 2 and 32),
    description varchar(1000) not null default '',
    minecraft_version varchar(32) not null check (length(trim(minecraft_version)) between 2 and 32),
    loader varchar(24) not null check (loader in ('Vanilla', 'Forge', 'Fabric', 'NeoForge', 'Quilt', 'Other')),
    drive_file_id varchar(200) not null unique check (drive_file_id ~ '^[A-Za-z0-9_-]{10,200}

create index if not exists community_modpacks_public_created_at_idx
    on public.community_modpacks (created_at desc)
    where is_public = true;

create index if not exists community_modpacks_public_name_lower_idx
    on public.community_modpacks (lower(name))
    where is_public = true;

create unique index if not exists community_modpacks_owner_token_hash_uq
    on public.community_modpacks (owner_token_hash)
    where owner_token_hash is not null;

alter table public.community_modpacks enable row level security;

drop policy if exists "Anyone can read public community modpacks" on public.community_modpacks;
create policy "Anyone can read public community modpacks"
    on public.community_modpacks for select
    to anon, authenticated
    using (is_public = true);

revoke all privileges on table public.community_modpacks from public, anon, authenticated;
grant select (
    id,
    name,
    creator_nickname,
    description,
    minecraft_version,
    loader,
    drive_url,
    mods_list,
    is_public,
    created_at
) on public.community_modpacks to anon, authenticated;

create table if not exists private.community_submission_limits (
    ip_hash varchar(64) primary key check (ip_hash ~ '^[0-9a-f]{64}$'),
    window_started_at timestamptz not null default now(),
    submission_count integer not null default 0
);

revoke all privileges on table private.community_submission_limits from public, anon, authenticated;
grant all privileges on table private.community_submission_limits to service_role;

create or replace function public.consume_community_submission_quota(p_ip_hash text)
returns boolean
language plpgsql
security definer
set search_path = ''
as $$
declare
    current_count integer;
begin
    if p_ip_hash is null or p_ip_hash !~ '^[0-9a-f]{64}$' then
        return false;
    end if;

    insert into private.community_submission_limits as limits
        (ip_hash, window_started_at, submission_count)
    values
        (p_ip_hash, now(), 1)
    on conflict (ip_hash) do update
        set window_started_at = case
                when limits.window_started_at <= now() - interval '1 hour' then now()
                else limits.window_started_at
            end,
            submission_count = case
                when limits.window_started_at <= now() - interval '1 hour' then 1
                else limits.submission_count + 1
            end
    returning submission_count into current_count;

    return current_count <= 3;
end;
$$;

revoke all on function public.consume_community_submission_quota(text) from public, anon, authenticated;
grant execute on function public.consume_community_submission_quota(text) to service_role;
),
    drive_url text not null,
    mods_list text not null default '',
    owner_token_hash varchar(64)
        check (owner_token_hash is null or owner_token_hash ~ '^[0-9a-f]{64}

create index if not exists community_modpacks_public_created_at_idx
    on public.community_modpacks (created_at desc)
    where is_public = true;

create index if not exists community_modpacks_public_name_lower_idx
    on public.community_modpacks (lower(name))
    where is_public = true;

alter table public.community_modpacks enable row level security;

drop policy if exists "Anyone can read public community modpacks" on public.community_modpacks;
create policy "Anyone can read public community modpacks"
    on public.community_modpacks for select
    to anon, authenticated
    using (is_public = true);

revoke all privileges on table public.community_modpacks from public, anon, authenticated;
grant select on public.community_modpacks to anon, authenticated;

create table if not exists private.community_submission_limits (
    ip_hash varchar(64) primary key check (ip_hash ~ '^[0-9a-f]{64}$'),
    window_started_at timestamptz not null default now(),
    submission_count integer not null default 0
);

revoke all privileges on table private.community_submission_limits from public, anon, authenticated;
grant all privileges on table private.community_submission_limits to service_role;

create or replace function public.consume_community_submission_quota(p_ip_hash text)
returns boolean
language plpgsql
security definer
set search_path = ''
as $$
declare
    current_count integer;
begin
    if p_ip_hash is null or p_ip_hash !~ '^[0-9a-f]{64}$' then
        return false;
    end if;

    insert into private.community_submission_limits as limits
        (ip_hash, window_started_at, submission_count)
    values
        (p_ip_hash, now(), 1)
    on conflict (ip_hash) do update
        set window_started_at = case
                when limits.window_started_at <= now() - interval '1 hour' then now()
                else limits.window_started_at
            end,
            submission_count = case
                when limits.window_started_at <= now() - interval '1 hour' then 1
                else limits.submission_count + 1
            end
    returning submission_count into current_count;

    return current_count <= 3;
end;
$$;

revoke all on function public.consume_community_submission_quota(text) from public, anon, authenticated;
grant execute on function public.consume_community_submission_quota(text) to service_role;
),
    is_public boolean not null default true,
    created_at timestamptz not null default now(),
    updated_at timestamptz not null default now()
);

create index if not exists community_modpacks_public_created_at_idx
    on public.community_modpacks (created_at desc)
    where is_public = true;

create index if not exists community_modpacks_public_name_lower_idx
    on public.community_modpacks (lower(name))
    where is_public = true;

alter table public.community_modpacks enable row level security;

drop policy if exists "Anyone can read public community modpacks" on public.community_modpacks;
create policy "Anyone can read public community modpacks"
    on public.community_modpacks for select
    to anon, authenticated
    using (is_public = true);

revoke all privileges on table public.community_modpacks from public, anon, authenticated;
grant select on public.community_modpacks to anon, authenticated;

create table if not exists private.community_submission_limits (
    ip_hash varchar(64) primary key check (ip_hash ~ '^[0-9a-f]{64}$'),
    window_started_at timestamptz not null default now(),
    submission_count integer not null default 0
);

revoke all privileges on table private.community_submission_limits from public, anon, authenticated;
grant all privileges on table private.community_submission_limits to service_role;

create or replace function public.consume_community_submission_quota(p_ip_hash text)
returns boolean
language plpgsql
security definer
set search_path = ''
as $$
declare
    current_count integer;
begin
    if p_ip_hash is null or p_ip_hash !~ '^[0-9a-f]{64}$' then
        return false;
    end if;

    insert into private.community_submission_limits as limits
        (ip_hash, window_started_at, submission_count)
    values
        (p_ip_hash, now(), 1)
    on conflict (ip_hash) do update
        set window_started_at = case
                when limits.window_started_at <= now() - interval '1 hour' then now()
                else limits.window_started_at
            end,
            submission_count = case
                when limits.window_started_at <= now() - interval '1 hour' then 1
                else limits.submission_count + 1
            end
    returning submission_count into current_count;

    return current_count <= 3;
end;
$$;

revoke all on function public.consume_community_submission_quota(text) from public, anon, authenticated;
grant execute on function public.consume_community_submission_quota(text) to service_role;
