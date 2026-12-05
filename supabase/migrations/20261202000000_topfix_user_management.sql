create table if not exists public.topfix_managed_users (
    user_id uuid primary key,
    email text not null default '',
    display_name text not null default '',
    discord_user_id text not null default '',
    discord_username text not null default '',
    discord_avatar_url text,
    profile_username text,
    avatar_id text,
    ip_logging_consent_at timestamptz,
    admin_approved boolean not null default false,
    first_seen_at timestamptz not null default now(),
    last_seen_at timestamptz not null default now(),
    enabled boolean not null default false,
    notice text not null default '',
    services jsonb not null default
        '{"onlineServices":true,"accountAndLogin":true,"manifestDownloads":true,"pluginUpdates":true,"appUpdates":true}'::jsonb,
    updated_at timestamptz not null default now()
);

alter table public.topfix_managed_users
    add column if not exists profile_username text,
    add column if not exists avatar_id text,
    add column if not exists ip_logging_consent_at timestamptz,
    add column if not exists admin_approved boolean not null default false;

alter table public.topfix_managed_users alter column enabled set default false;

create index if not exists topfix_managed_users_last_seen_idx
    on public.topfix_managed_users (last_seen_at desc);

create unique index if not exists topfix_managed_users_profile_username_uq
    on public.topfix_managed_users (lower(profile_username))
    where profile_username is not null;

create table if not exists public.topfix_managed_sessions (
    session_id uuid primary key,
    user_id uuid not null references public.topfix_managed_users(user_id) on delete cascade,
    ip_address text not null default '',
    last_seen_at timestamptz not null default now(),
    client_version text not null default ''
);

create index if not exists topfix_managed_sessions_last_seen_idx
    on public.topfix_managed_sessions (last_seen_at desc);

create index if not exists topfix_managed_sessions_user_idx
    on public.topfix_managed_sessions (user_id, last_seen_at desc);

alter table public.topfix_managed_users enable row level security;
alter table public.topfix_managed_sessions enable row level security;

revoke all on table public.topfix_managed_users from anon, authenticated;
grant all on table public.topfix_managed_users to service_role;
revoke all on table public.topfix_managed_sessions from anon, authenticated;
grant all on table public.topfix_managed_sessions to service_role;
