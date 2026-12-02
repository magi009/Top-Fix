create table if not exists public.topfix_managed_users (
    user_id uuid primary key,
    email text not null default '',
    display_name text not null default '',
    discord_user_id text not null default '',
    discord_username text not null default '',
    discord_avatar_url text,
    first_seen_at timestamptz not null default now(),
    last_seen_at timestamptz not null default now(),
    enabled boolean not null default true,
    notice text not null default '',
    services jsonb not null default
        '{"onlineServices":true,"accountAndLogin":true,"manifestDownloads":true,"pluginUpdates":true,"appUpdates":true}'::jsonb,
    updated_at timestamptz not null default now()
);

create index if not exists topfix_managed_users_last_seen_idx
    on public.topfix_managed_users (last_seen_at desc);

alter table public.topfix_managed_users enable row level security;

revoke all on table public.topfix_managed_users from anon, authenticated;
grant all on table public.topfix_managed_users to service_role;
